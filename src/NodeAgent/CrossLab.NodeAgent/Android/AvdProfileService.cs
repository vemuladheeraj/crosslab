using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public sealed partial class AvdProfileService(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    IOptions<AndroidOptions> options,
    TimeProvider clock,
    ILogger<AvdProfileService> logger) : IAvdProfileService, IDisposable
{
    private readonly AndroidOptions _options = options.Value;
    private readonly AndroidSdkLocator _locator = new(environment, runner, options.Value);
    private readonly SemaphoreSlim _creating = new(1, 1);

    public IReadOnlyList<AvdDeviceProfile> DeviceProfiles => AvdDeviceProfiles.All;

    public AvdInventory GetInventory(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return new AvdInventory([], [Disabled()]);
        }

        if (_locator.ResolveAvdHome() is not { } avdHome)
        {
            return new AvdInventory([], [AvdHomeNotFound()]);
        }

        try
        {
            var store = new AvdStore(avdHome, environment.IsWindows);
            var images = GetSystemImages(cancellationToken);
            var profiles = new List<AvdProfile>();
            foreach (var name in store.ListNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                profiles.Add(store.Inspect(name, images));
            }

            return new AvdInventory(profiles, []);
        }
        catch (Exception ex) when (AvdStore.IsFileError(ex))
        {
            return new AvdInventory([], [FileSystemError("The AVD home could not be read.", ex)]);
        }
    }

    public IReadOnlyList<AndroidSystemImage> GetSystemImages(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _options.Enabled && _locator.ResolveSdkRoot() is { } sdkRoot
            ? SystemImageCatalog.Find(environment, sdkRoot, cancellationToken)
            : [];
    }

    public IReadOnlyList<AvdDiagnostic> Validate(CreateAvdRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_options.Enabled)
        {
            return [Disabled()];
        }

        List<AvdDiagnostic> problems = [];
        void Add(AvdErrorCode code, string message) => problems.Add(new AvdDiagnostic(code, message));

        if (!AvdStore.IsValidManagedName(request.Name))
        {
            Add(AvdErrorCode.InvalidName,
                $"Names must start with '{AvdStore.ManagedNamePrefix}', continue with a letter or digit, use only letters, digits, '_' and '-', and have at most 63 characters.");
        }

        var profile = AvdDeviceProfiles.Find(request.DeviceProfileId);
        if (profile is null)
        {
            Add(AvdErrorCode.UnknownDeviceProfile,
                $"Unknown device profile. Supported: {string.Join(", ", AvdDeviceProfiles.All.Select(p => p.Id))}.");
        }

        if (request.ApiLevel < AvdDeviceProfiles.MinimumApiLevel)
        {
            Add(AvdErrorCode.UnsupportedApiLevel, $"The API level must be at least {AvdDeviceProfiles.MinimumApiLevel}.");
        }

        var abis = AvdDeviceProfiles.SupportedAbis(environment.Architecture);
        if (!abis.Contains(request.Abi))
        {
            Add(AvdErrorCode.UnsupportedAbi, abis.Count > 0
                ? $"This host supports these ABIs: {string.Join(", ", abis)}."
                : "This host's CPU architecture cannot run Android emulators.");
        }

        var packageIsValid = SystemImageCatalog.IsValidPackage(request.SystemImagePackage);
        if (!packageIsValid)
        {
            Add(AvdErrorCode.InvalidSystemImagePackage,
                "Use a package path such as 'system-images;android-36;google_apis;x86_64'.");
        }

        if (_locator.ResolveAvdHome() is null)
        {
            problems.Add(AvdHomeNotFound());
        }

        if (_locator.ResolveSdkRoot() is not { } sdkRoot)
        {
            Add(AvdErrorCode.SdkNotFound, "Android SDK root was not found. Set Agent:Android:SdkRoot, ANDROID_SDK_ROOT, or ANDROID_HOME.");
        }
        else if (packageIsValid)
        {
            ValidateImage(request, profile, SystemImageCatalog.Find(environment, sdkRoot, cancellationToken), Add);
        }

        return problems;
    }

    public async Task<AvdCreationResult> CreateAsync(CreateAvdRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _creating.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await CreateCoreAsync(request, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                LogCreated(request.Name, request.SystemImagePackage);
            }
            else
            {
                // The requested name may be invalid, untrusted text, so only the codes are logged.
                LogFailed(string.Join(", ", result.Diagnostics.Select(d => d.Code)));
            }

            return result;
        }
        finally
        {
            _creating.Release();
        }
    }

    public void Dispose() => _creating.Dispose();

    private static void ValidateImage(
        CreateAvdRequest request,
        AvdDeviceProfile? profile,
        IReadOnlyList<AndroidSystemImage> images,
        Action<AvdErrorCode, string> add)
    {
        var parts = request.SystemImagePackage.Split(';');
        var image = images.FirstOrDefault(i => i.Package == request.SystemImagePackage);

        var apiLevel = image?.ApiLevel ?? SystemImageCatalog.ParseApiLevel(parts[1]);
        if (apiLevel is not null && apiLevel != request.ApiLevel)
        {
            add(AvdErrorCode.SystemImageMismatch, $"The system image has API level {apiLevel}, not {request.ApiLevel}.");
        }

        if (parts[3] != request.Abi)
        {
            add(AvdErrorCode.SystemImageMismatch, $"The system image has ABI {parts[3]}, not the requested one.");
        }

        if (profile is not null && !AvdDeviceProfiles.SupportsTag(profile, parts[2]))
        {
            add(AvdErrorCode.SystemImageMismatch, $"A '{parts[2]}' system image does not fit device profile '{profile.Id}'.");
        }

        if (image is null)
        {
            add(AvdErrorCode.SystemImageNotInstalled, "The system image is not installed. Install it with sdkmanager.");
        }
        else if (!image.IsComplete)
        {
            add(AvdErrorCode.SystemImageIncomplete, "The system image installation is incomplete. Reinstall it with sdkmanager.");
        }
    }

    private async Task<AvdCreationResult> CreateCoreAsync(CreateAvdRequest request, CancellationToken cancellationToken)
    {
        var problems = Validate(request, cancellationToken);
        if (problems.Count > 0)
        {
            return new AvdCreationResult(null, problems);
        }

        // Validation found both, but either may have vanished since.
        if (_locator.ResolveSdkRoot() is not { } sdkRoot || _locator.ResolveAvdHome() is not { } avdHome)
        {
            return Failed(AvdErrorCode.SdkNotFound, "The Android SDK is no longer available.");
        }

        if (_locator.ResolveCommandLineTools(sdkRoot) is not { } tools)
        {
            return Failed(AvdErrorCode.CommandLineToolsNotFound,
                "Android SDK command-line tools were not found. Install the 'cmdline-tools;latest' package.");
        }

        var probeTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.ProbeTimeoutSeconds, 1, 60));
        if (await _locator.ResolveJavaAsync(probeTimeout, cancellationToken).ConfigureAwait(false) is not { } java)
        {
            return Failed(AvdErrorCode.JavaNotFound, "Java was not found. Install a JDK and set JAVA_HOME.");
        }

        AvdStore store;
        try
        {
            store = new AvdStore(avdHome, environment.IsWindows);
            Directory.CreateDirectory(store.AvdHome);
            if (store.Exists(request.Name))
            {
                return Failed(AvdErrorCode.AlreadyExists, "An AVD with this name already exists.");
            }
        }
        catch (Exception ex) when (AvdStore.IsFileError(ex))
        {
            return new AvdCreationResult(null, [FileSystemError("The AVD home is not usable.", ex)]);
        }

        // From here on, anything under this name was produced by this call, unless avdmanager reports otherwise.
        var cli = new AvdManagerCli(runner, java, tools, store.AvdHome);
        AvdDiagnostic failure;
        try
        {
            var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.AvdCreateTimeoutSeconds, 10, 600));
            var result = await cli.CreateAsync(request, timeout, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                var profile = store.Inspect(request.Name, GetSystemImages(CancellationToken.None));
                if (profile.State == AvdProfileState.Ready
                    && profile.SystemImagePackage == request.SystemImagePackage
                    && profile.Abi == request.Abi)
                {
                    store.MarkManaged(AvdStore.NewMarker(request, clock.GetUtcNow()));
                    return new AvdCreationResult(profile with { Ownership = AvdOwnership.CrossLab }, []);
                }

                failure = new AvdDiagnostic(AvdErrorCode.VerificationFailed,
                    "avdmanager reported success, but the new AVD does not match the request.", profile.Problem);
            }
            else
            {
                var (code, message) = AvdManagerCli.Classify(result);
                failure = new AvdDiagnostic(code, message, Detail(result));
                if (code == AvdErrorCode.AlreadyExists)
                {
                    // Someone else created it in the meantime: it is not ours to clean up.
                    return new AvdCreationResult(null, [failure]);
                }
            }
        }
        catch (OperationCanceledException)
        {
            CleanUp(store, request.Name);
            throw;
        }
        catch (Exception ex) when (AvdStore.IsFileError(ex) || ex is InvalidOperationException)
        {
            failure = FileSystemError("The AVD could not be created.", ex);
        }

        return CleanUp(store, request.Name) is { } cleanup
            ? new AvdCreationResult(null, [failure, cleanup])
            : new AvdCreationResult(null, [failure]);
    }

    private AvdDiagnostic? CleanUp(AvdStore store, string name)
    {
        try
        {
            store.RemoveFailedCreation(name);
            return null;
        }
        catch (Exception ex) when (AvdStore.IsFileError(ex))
        {
            LogCleanupFailed(ex, name);
            return new AvdDiagnostic(AvdErrorCode.CleanupIncomplete,
                $"Files of the failed AVD '{name}' could not be removed. Delete them by hand.", Redact(ex.Message));
        }
    }

    private static AvdCreationResult Failed(AvdErrorCode code, string message) => new(null, [new AvdDiagnostic(code, message)]);

    private static AvdDiagnostic Disabled() => new(AvdErrorCode.Disabled, "Android support is disabled (Agent:Android:Enabled).");

    private static AvdDiagnostic AvdHomeNotFound() =>
        new(AvdErrorCode.AvdHomeNotFound, "The AVD home could not be determined. Set ANDROID_AVD_HOME.");

    private AvdDiagnostic FileSystemError(string message, Exception ex) =>
        new(AvdErrorCode.FileSystemError, message, Redact(ex.Message));

    private string? Detail(CommandResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        var error = text.IndexOf("Error:", StringComparison.Ordinal);
        return Redact(error > 0 ? text[error..] : text);
    }

    /// <summary>Replaces machine-specific folders, which usually contain the user name, before text leaves this service.</summary>
    private string? Redact(string text)
    {
        (string? Path, string Placeholder)[] folders =
        [
            (_locator.ResolveAvdHome(), "<avd-home>"),
            (_locator.ResolveSdkRoot(), "<sdk>"),
            (environment.GetEnvironmentVariable(environment.IsWindows ? "USERPROFILE" : "HOME"), "<home>"),
        ];
        foreach (var (path, placeholder) in folders)
        {
            // A bare root such as "/" would replace every separator.
            if (path?.Length > 3)
            {
                text = text.Replace(path, placeholder, StringComparison.OrdinalIgnoreCase);
                var forwardSlash = path.Replace('\\', '/');
                if (!string.Equals(forwardSlash, path, StringComparison.Ordinal))
                {
                    text = text.Replace(forwardSlash, placeholder, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return AndroidHostDiscoveryService.Clip(text);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created managed AVD {Name} from {Package}")]
    private partial void LogCreated(string name, string package);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AVD creation failed: {Codes}")]
    private partial void LogFailed(string codes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove the files of failed AVD {Name}")]
    private partial void LogCleanupFailed(Exception exception, string name);
}
