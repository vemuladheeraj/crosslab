using System.Text.Json;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

/// <summary>Uses real temporary folders as SDK and AVD home, and a fake avdmanager. No Android tools are needed.</summary>
public sealed class AvdProfileServiceTests : IDisposable
{
    private const string Package = "system-images;android-36;google_apis;x86_64";
    private const string AvdName = "crosslab_pixel8";

    private static readonly CreateAvdRequest Request = new(AvdName, "pixel_8", 36, "x86_64", Package);
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("crosslab-avd-").FullName;
    private readonly string _sdk;
    private readonly string _avdHome;
    private readonly TestHost _host;
    private readonly FakeRunner _runner = new();

    public AvdProfileServiceTests()
    {
        _sdk = Path.Combine(_root, "sdk");
        _avdHome = Path.Combine(_root, "android", "avd");
        _host = new TestHost
        {
            Variables =
            {
                ["ANDROID_HOME"] = _sdk,
                ["ANDROID_AVD_HOME"] = _avdHome,
                ["JAVA_HOME"] = Path.Combine(_root, "jdk"),
            },
        };
        Touch(Path.Combine(_root, "jdk", "bin", _host.IsWindows ? "java.exe" : "java"));
        Touch(Path.Combine(_sdk, "cmdline-tools", "latest", "lib", "avdmanager-classpath.jar"));
        InstallImage("android-36", "google_apis", "x86_64");
        _runner.Handler = _ => Created();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---- Discovery ----

    [Fact]
    public void Existing_avds_are_listed_with_their_configuration_and_owned_by_the_user()
    {
        WriteAvd("Pixel_8_API_36");
        WriteAvd("Old_Phone", package: "system-images;android-30;google_apis;x86");

        var inventory = CreateService().GetInventory(CancellationToken.None);

        Assert.Empty(inventory.Diagnostics);
        Assert.Equal(["Old_Phone", "Pixel_8_API_36"], inventory.Profiles.Select(p => p.Name));
        Assert.All(inventory.Profiles, p => Assert.Equal(AvdOwnership.User, p.Ownership));

        var old = inventory.Profiles[0];
        Assert.Equal(AvdProfileState.SystemImageMissing, old.State);
        Assert.Equal(30, old.ApiLevel);

        var pixel = inventory.Profiles[1];
        Assert.Equal(AvdProfileState.Ready, pixel.State);
        Assert.Equal(
            (36, "x86_64", "google_apis", Package, "pixel_8", 1080, 2400, 420, "2048", 4),
            (pixel.ApiLevel, pixel.Abi, pixel.Tag, pixel.SystemImagePackage, pixel.Device,
                pixel.ScreenWidth, pixel.ScreenHeight, pixel.ScreenDensity, pixel.RamSize, pixel.CpuCores));
        Assert.Empty(_runner.Calls);
    }

    [Fact]
    public void Missing_avd_home_is_an_empty_inventory()
    {
        var inventory = CreateService().GetInventory(CancellationToken.None);

        Assert.Empty(inventory.Profiles);
        Assert.Empty(inventory.Diagnostics);
        Assert.False(Directory.Exists(_avdHome));
    }

    [Fact]
    public void Broken_avds_are_reported_as_invalid_without_hiding_the_others()
    {
        WriteAvd("Good");
        WriteAvd("NoConfig");
        File.Delete(Path.Combine(_avdHome, "NoConfig.avd", "config.ini"));
        WriteAvd("NoContent");
        Directory.Delete(Path.Combine(_avdHome, "NoContent.avd"), recursive: true);
        WriteAvd("Huge");
        File.WriteAllText(Path.Combine(_avdHome, "Huge.avd", "config.ini"), new string('x', 300 * 1024));

        var states = CreateService().GetInventory(CancellationToken.None).Profiles.ToDictionary(p => p.Name, p => p.State);

        Assert.Equal(AvdProfileState.Ready, states["Good"]);
        Assert.Equal(AvdProfileState.Invalid, states["NoConfig"]);
        Assert.Equal(AvdProfileState.Invalid, states["NoContent"]);
        Assert.Equal(AvdProfileState.Invalid, states["Huge"]);
    }

    [Fact]
    public void Relative_path_is_used_for_a_moved_avd_home_but_cannot_leave_it()
    {
        WriteAvd("Moved");
        File.WriteAllText(Path.Combine(_avdHome, "Moved.ini"), "path=/does/not/exist\npath.rel=avd\\Moved.avd\n");
        var outside = Path.Combine(_root, "outside.avd");
        Directory.CreateDirectory(outside);
        File.Copy(Path.Combine(_avdHome, "Moved.avd", "config.ini"), Path.Combine(outside, "config.ini"));
        File.WriteAllText(Path.Combine(_avdHome, "Escaping.ini"), "path.rel=../outside.avd\n");

        var states = CreateService().GetInventory(CancellationToken.None).Profiles.ToDictionary(p => p.Name, p => p.State);

        Assert.Equal(AvdProfileState.Ready, states["Moved"]);
        Assert.Equal(AvdProfileState.Invalid, states["Escaping"]);
    }

    [Fact]
    public void System_images_are_read_from_the_sdk_and_incomplete_ones_are_marked()
    {
        InstallImage("android-35-ext14", "google_apis_playstore", "x86_64", apiLevel: "35");
        Directory.CreateDirectory(Path.Combine(_sdk, "system-images", "android-34", "default", "x86_64"));

        var images = CreateService().GetSystemImages(CancellationToken.None);

        Assert.Equal(
            [
                new AndroidSystemImage("system-images;android-34;default;x86_64", 34, "default", "x86_64", null, false),
                new AndroidSystemImage("system-images;android-35-ext14;google_apis_playstore;x86_64", 35, "google_apis_playstore", "x86_64", "4", true),
                new AndroidSystemImage(Package, 36, "google_apis", "x86_64", "4", true),
            ],
            images);
    }

    // ---- Validation ----

    [Fact]
    public void Valid_request_has_no_problems() => Assert.Empty(CreateService().Validate(Request, CancellationToken.None));

    [Theory]
    [InlineData("")]
    [InlineData("my_phone")]
    [InlineData("crosslab_")]
    [InlineData("crosslab_../../evil")]
    [InlineData("crosslab_a b")]
    [InlineData("crosslab_a\n")]
    [InlineData("crosslab_a&calc")]
    [InlineData("--force")]
    public async Task Unsafe_or_unprefixed_names_are_rejected_before_any_process_runs(string name) =>
        await AssertRejectedAsync(Request with { Name = name }, AvdErrorCode.InvalidName);

    [Fact]
    public async Task Invalid_profile_requests_are_rejected_before_any_process_runs()
    {
        await AssertRejectedAsync(Request with { DeviceProfileId = "toaster" }, AvdErrorCode.UnknownDeviceProfile);
        await AssertRejectedAsync(Request with { SystemImagePackage = "platforms;android-36" }, AvdErrorCode.InvalidSystemImagePackage);
        await AssertRejectedAsync(Request with { SystemImagePackage = Package + ";--force" }, AvdErrorCode.InvalidSystemImagePackage);
        await AssertRejectedAsync(Request with { ApiLevel = 35 }, AvdErrorCode.SystemImageMismatch);
        await AssertRejectedAsync(Request with { Abi = "x86" }, AvdErrorCode.SystemImageMismatch);
        await AssertRejectedAsync(Request with { DeviceProfileId = "tv_1080p" }, AvdErrorCode.SystemImageMismatch);
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var problems = CreateService().Validate(new("x", "toaster", 5, "mips", "nope"), CancellationToken.None);

        Assert.Equal(
            [
                AvdErrorCode.InvalidName,
                AvdErrorCode.UnknownDeviceProfile,
                AvdErrorCode.UnsupportedApiLevel,
                AvdErrorCode.UnsupportedAbi,
                AvdErrorCode.InvalidSystemImagePackage,
            ],
            problems.Select(p => p.Code));
    }

    [Fact]
    public async Task Abi_must_match_the_host_cpu()
    {
        _host.Architecture = "Arm64";
        await AssertRejectedAsync(Request, AvdErrorCode.UnsupportedAbi);
    }

    [Fact]
    public async Task Missing_and_incomplete_system_images_are_rejected()
    {
        await AssertRejectedAsync(
            Request with { ApiLevel = 35, SystemImagePackage = "system-images;android-35;google_apis;x86_64" },
            AvdErrorCode.SystemImageNotInstalled);

        File.Delete(Path.Combine(_sdk, "system-images", "android-36", "google_apis", "x86_64", "system.img"));
        await AssertRejectedAsync(Request, AvdErrorCode.SystemImageIncomplete);
    }

    [Fact]
    public async Task Missing_tools_are_reported_individually()
    {
        _host.Variables["JAVA_HOME"] = null;
        _runner.Handler = _ => new CommandResult(1, string.Empty, "not found");
        Assert.Equal(AvdErrorCode.JavaNotFound, await CreateAndGetErrorAsync());

        Directory.Delete(Path.Combine(_sdk, "cmdline-tools"), recursive: true);
        Assert.Equal(AvdErrorCode.CommandLineToolsNotFound, await CreateAndGetErrorAsync());

        Directory.Delete(_sdk, recursive: true);
        Assert.Equal(AvdErrorCode.SdkNotFound, await CreateAndGetErrorAsync());
    }

    [Fact]
    public async Task Disabled_android_support_does_nothing()
    {
        WriteAvd("Phone");
        using var service = CreateService(new AndroidOptions { Enabled = false });

        Assert.Equal(AvdErrorCode.Disabled, Assert.Single(service.GetInventory(CancellationToken.None).Diagnostics).Code);
        Assert.Empty(service.GetSystemImages(CancellationToken.None));
        Assert.Equal(AvdErrorCode.Disabled, Assert.Single((await service.CreateAsync(Request, CancellationToken.None)).Diagnostics).Code);
        Assert.Empty(_runner.Calls);
    }

    // ---- Creation ----

    [Fact]
    public async Task Creation_runs_java_directly_with_an_argument_list_and_returns_a_managed_profile()
    {
        using var service = CreateService(new AndroidOptions { AvdCreateTimeoutSeconds = 77 });
        var result = await service.CreateAsync(Request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(AvdOwnership.CrossLab, result.Profile!.Ownership);
        Assert.Equal(AvdProfileState.Ready, result.Profile.State);

        var tools = Path.Combine(_sdk, "cmdline-tools", "latest");
        var call = Assert.Single(_runner.Calls);
        Assert.Equal(Path.Combine(_root, "jdk", "bin", _host.IsWindows ? "java.exe" : "java"), call.FileName);
        Assert.Equal(
            [
                $"-Dcom.android.sdkmanager.toolsdir={tools}",
                "-classpath", Path.Combine(tools, "lib", "avdmanager-classpath.jar"),
                "com.android.sdklib.tool.AvdManagerCli",
                "--silent", "create", "avd",
                "--name", AvdName,
                "--package", Package,
                "--device", "pixel_8",
            ],
            call.Arguments);
        Assert.Equal(_avdHome, call.Environment!["ANDROID_AVD_HOME"]);
        Assert.Equal(TimeSpan.FromSeconds(77), call.Timeout);
    }

    [Theory]
    [InlineData("Error: Package path is not valid. Valid system image paths are:\nnull", AvdErrorCode.SystemImageNotInstalled)]
    [InlineData("Error: No device found matching --device pixel_8.\nnull", AvdErrorCode.DeviceDefinitionNotFound)]
    [InlineData("java.lang.UnsupportedClassVersionError: AvdManagerCli", AvdErrorCode.JavaNotFound)]
    [InlineData("Error: disk full", AvdErrorCode.ToolFailed)]
    public async Task Failed_creation_is_classified_and_leaves_nothing_behind(string error, AvdErrorCode expected)
    {
        _runner.Handler = _ =>
        {
            WriteAvd(AvdName);
            return new CommandResult(1, string.Empty, error);
        };

        Assert.Equal(expected, await CreateAndGetErrorAsync());
        AssertNoAvdFiles();
    }

    [Fact]
    public async Task Tool_that_cannot_start_is_reported()
    {
        _runner.Handler = _ => new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, "Access denied");
        Assert.Equal(AvdErrorCode.ToolStartFailed, await CreateAndGetErrorAsync());
    }

    [Fact]
    public async Task Success_without_a_matching_avd_is_a_failure()
    {
        _runner.Handler = _ =>
        {
            WriteAvd(AvdName, abi: "x86");
            return new CommandResult(0, string.Empty, string.Empty);
        };
        Assert.Equal(AvdErrorCode.VerificationFailed, await CreateAndGetErrorAsync());
        AssertNoAvdFiles();

        _runner.Handler = _ => new CommandResult(0, string.Empty, string.Empty);
        Assert.Equal(AvdErrorCode.VerificationFailed, await CreateAndGetErrorAsync());
    }

    [Fact]
    public async Task Timeout_is_reported_and_partial_files_are_removed()
    {
        _runner.Handler = _ =>
        {
            Touch(Path.Combine(_avdHome, $"{AvdName}.avd", "userdata.img"));
            return new CommandResult(IProcessRunner.TimedOutExitCode, string.Empty, "Process timed out after 120s.");
        };

        Assert.Equal(AvdErrorCode.TimedOut, await CreateAndGetErrorAsync());
        AssertNoAvdFiles();
    }

    [Fact]
    public async Task Cancellation_propagates_removes_partial_files_and_allows_a_retry()
    {
        using var cancellation = new CancellationTokenSource();
        using var service = CreateService();
        _runner.Handler = _ =>
        {
            WriteAvd(AvdName);
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(Request, cancellation.Token));
        AssertNoAvdFiles();

        _runner.Handler = _ => Created();
        Assert.True((await service.CreateAsync(Request, CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task Existing_avds_are_never_overwritten()
    {
        WriteAvd(AvdName);
        Assert.Equal(AvdErrorCode.AlreadyExists, await CreateAndGetErrorAsync());
        Assert.Empty(_runner.Calls);
        Assert.True(File.Exists(Path.Combine(_avdHome, $"{AvdName}.avd", "config.ini")));

        // Content without its .ini also blocks the name.
        File.Delete(Path.Combine(_avdHome, $"{AvdName}.ini"));
        Assert.Equal(AvdErrorCode.AlreadyExists, await CreateAndGetErrorAsync());
    }

    [Fact]
    public async Task Avd_created_by_someone_else_meanwhile_is_not_cleaned_up()
    {
        _runner.Handler = _ =>
        {
            WriteAvd(AvdName);
            return new CommandResult(1, string.Empty, $"Error: Android Virtual Device '{AvdName}' already exists.");
        };

        Assert.Equal(AvdErrorCode.AlreadyExists, await CreateAndGetErrorAsync());
        Assert.Equal(AvdOwnership.User, Assert.Single(CreateService().GetInventory(CancellationToken.None).Profiles).Ownership);
    }

    [Fact]
    public async Task Diagnostics_do_not_contain_local_paths()
    {
        _runner.Handler = _ => new CommandResult(1, string.Empty, $"noise\rError: cannot write {_avdHome} using {_sdk}");
        using var service = CreateService();

        var detail = Assert.Single((await service.CreateAsync(Request, CancellationToken.None)).Diagnostics).Detail;

        Assert.Equal("Error: cannot write <avd-home> using <sdk>", detail);
    }

    // ---- Ownership ----

    [Fact]
    public async Task Ownership_survives_a_restart_and_is_recorded_in_the_avd()
    {
        using (var service = CreateService())
        {
            await service.CreateAsync(Request, CancellationToken.None);
        }

        WriteAvd("My_Phone");
        var owners = CreateService().GetInventory(CancellationToken.None).Profiles.ToDictionary(p => p.Name, p => p.Ownership);

        Assert.Equal(AvdOwnership.CrossLab, owners[AvdName]);
        Assert.Equal(AvdOwnership.User, owners["My_Phone"]);
        var marker = ReadMarker();
        Assert.Equal((AvdName, "pixel_8", Package, Now), (marker.Name, marker.DeviceProfileId, marker.SystemImagePackage, marker.CreatedAt));
        Assert.NotEqual(Guid.Empty, marker.ManagedId);
    }

    [Fact]
    public async Task Copied_recreated_or_tampered_avds_belong_to_the_user()
    {
        using var service = CreateService();
        await service.CreateAsync(Request, CancellationToken.None);
        var marker = Path.Combine(_avdHome, $"{AvdName}.avd", AvdStore.MarkerFileName);

        // Copies keep the marker file, but under another name.
        foreach (var copy in new[] { "My_Copy", "crosslab_copy" })
        {
            WriteAvd(copy);
            File.Copy(marker, Path.Combine(_avdHome, $"{copy}.avd", AvdStore.MarkerFileName));
        }

        // An .ini with a managed name that points to the user's own folder.
        var elsewhere = Path.Combine(_root, "elsewhere.avd");
        Directory.CreateDirectory(elsewhere);
        File.Copy(Path.Combine(_avdHome, $"{AvdName}.avd", "config.ini"), Path.Combine(elsewhere, "config.ini"));
        File.WriteAllText(Path.Combine(_avdHome, "crosslab_elsewhere.ini"), $"path={elsewhere}\n");
        File.WriteAllText(
            Path.Combine(elsewhere, AvdStore.MarkerFileName),
            JsonSerializer.Serialize(ReadMarker() with { Name = "crosslab_elsewhere" }, JsonSerializerOptions.Web));

        var owners = service.GetInventory(CancellationToken.None).Profiles.ToDictionary(p => p.Name, p => p.Ownership);
        Assert.Equal(AvdOwnership.CrossLab, owners[AvdName]);
        Assert.Equal(AvdOwnership.User, owners["My_Copy"]);
        Assert.Equal(AvdOwnership.User, owners["crosslab_copy"]);
        Assert.Equal(AvdOwnership.User, owners["crosslab_elsewhere"]);

        File.WriteAllText(marker, "{ not json");
        Assert.Equal(AvdOwnership.User, OwnerOf(service, AvdName));

        File.Delete(marker);
        Assert.Equal(AvdOwnership.User, OwnerOf(service, AvdName));
    }

    [Fact]
    public void Cleanup_refuses_names_crosslab_does_not_create()
    {
        WriteAvd("My_Phone");

        Assert.Throws<ArgumentException>(() => new AvdStore(_avdHome, _host.IsWindows).RemoveFailedCreation("My_Phone"));
        Assert.True(File.Exists(Path.Combine(_avdHome, "My_Phone.ini")));
    }

    // ---- Windows and Linux ----

    [Theory]
    [InlineData(@"C:\Users\a\.android\avd\x.avd", true, true)]
    [InlineData("C:/Users/a/x.avd", true, true)]
    [InlineData(@"\\server\share\x.avd", true, false)]
    [InlineData("//server/share/x.avd", true, false)]
    [InlineData(@"\\?\C:\x.avd", true, false)]
    [InlineData(@"C:x.avd", true, false)]
    [InlineData("/home/a/x.avd", true, false)]
    [InlineData("/home/a/.android/avd/x.avd", false, true)]
    [InlineData("//server/x.avd", false, false)]
    [InlineData("x.avd", false, false)]
    [InlineData("", true, false)]
    [InlineData("", false, false)]
    public void Only_local_absolute_content_paths_are_followed(string path, bool isWindows, bool expected) =>
        Assert.Equal(expected, AvdStore.IsLocalAbsolutePath(path, isWindows));

    [Theory]
    [InlineData(@"system-images\android-36\google_apis\x86_64\", Package)]
    [InlineData("system-images/android-36/google_apis/x86_64/", Package)]
    [InlineData("system-images/../../secret/x86_64/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void System_image_folder_is_understood_with_either_separator(string? directory, string? expected) =>
        Assert.Equal(expected, SystemImageCatalog.PackageFromRelativeDirectory(directory));

    [Theory]
    [InlineData("android-36", 36)]
    [InlineData("android-36.1", 36)]
    [InlineData("android-35-ext14", 35)]
    [InlineData("android-Baklava", null)]
    [InlineData("android-36x", null)]
    [InlineData(null, null)]
    public void Api_level_is_parsed_from_platform_ids(string? platform, int? expected) =>
        Assert.Equal(expected, SystemImageCatalog.ParseApiLevel(platform));

    [Theory]
    [InlineData(true, "USERPROFILE")]
    [InlineData(false, "HOME")]
    public void Avd_home_follows_the_android_tools_precedence(bool isWindows, string homeVariable)
    {
        var host = new TestHost { IsWindows = isWindows, Variables = { [homeVariable] = "home" } };
        var locator = new AndroidSdkLocator(host, _runner, new AndroidOptions());

        Assert.Equal(Path.Combine("home", ".android", "avd"), locator.ResolveAvdHome());
        host.Variables["ANDROID_USER_HOME"] = "user";
        Assert.Equal(Path.Combine("user", "avd"), locator.ResolveAvdHome());
        host.Variables["ANDROID_AVD_HOME"] = "avds";
        Assert.Equal("avds", locator.ResolveAvdHome());
    }

    [Theory]
    [InlineData(true, "java.exe", "where")]
    [InlineData(false, "java", "which")]
    public async Task Java_comes_from_java_home_then_path(bool isWindows, string fileName, string lookupTool)
    {
        var home = Path.Combine(_root, "other-jdk");
        var java = Path.Combine(home, "bin", fileName);
        Touch(java);
        var host = new TestHost { IsWindows = isWindows, Variables = { ["JAVA_HOME"] = home } };
        var locator = new AndroidSdkLocator(host, _runner, new AndroidOptions());
        _runner.Handler = _ => new CommandResult(0, "path-java\r\nsecond\r\n", string.Empty);

        Assert.Equal(java, await locator.ResolveJavaAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
        Assert.Empty(_runner.Calls);

        File.Delete(java);
        Assert.Equal("path-java", await locator.ResolveJavaAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
        Assert.Equal(lookupTool, Assert.Single(_runner.Calls).FileName);
    }

    [Fact]
    public void Newest_command_line_tools_are_used_when_there_is_no_latest()
    {
        Directory.Delete(Path.Combine(_sdk, "cmdline-tools"), recursive: true);
        foreach (var version in new[] { "9.0", "16.0", "13.0" })
        {
            Touch(Path.Combine(_sdk, "cmdline-tools", version, "lib", "avdmanager-classpath.jar"));
        }

        Directory.CreateDirectory(Path.Combine(_sdk, "cmdline-tools", "latest"));
        var locator = new AndroidSdkLocator(_host, _runner, new AndroidOptions());

        Assert.Equal(Path.Combine(_sdk, "cmdline-tools", "16.0"), locator.ResolveCommandLineTools(_sdk));
    }

    // ---- Helpers ----

    private AvdProfileService CreateService(AndroidOptions? options = null) =>
        new(_host, _runner, Options.Create(options ?? new AndroidOptions()), new ManualTimeProvider(Now), NullLogger<AvdProfileService>.Instance);

    private async Task<AvdErrorCode> CreateAndGetErrorAsync()
    {
        using var service = CreateService();
        var result = await service.CreateAsync(Request, CancellationToken.None);
        Assert.False(result.Succeeded);
        return Assert.Single(result.Diagnostics).Code;
    }

    private async Task AssertRejectedAsync(CreateAvdRequest request, AvdErrorCode expected)
    {
        using var service = CreateService();
        var result = await service.CreateAsync(request, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == expected);
        Assert.Empty(_runner.Calls);
        Assert.False(Directory.Exists(_avdHome));
    }

    private static AvdOwnership OwnerOf(AvdProfileService service, string name) =>
        service.GetInventory(CancellationToken.None).Profiles.Single(p => p.Name == name).Ownership;

    private AvdOwnershipMarker ReadMarker() =>
        JsonSerializer.Deserialize<AvdOwnershipMarker>(
            File.ReadAllText(Path.Combine(_avdHome, $"{AvdName}.avd", AvdStore.MarkerFileName)), JsonSerializerOptions.Web)!;

    private void AssertNoAvdFiles() => Assert.Empty(Directory.GetFileSystemEntries(_avdHome));

    private CommandResult Created()
    {
        WriteAvd(AvdName);
        return new CommandResult(0, string.Empty, string.Empty);
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
    }

    private void InstallImage(string platform, string tag, string abi, string apiLevel = "36")
    {
        var directory = Path.Combine(_sdk, "system-images", platform, tag, abi);
        Touch(Path.Combine(directory, "system.img"));
        File.WriteAllText(
            Path.Combine(directory, "source.properties"), $"Pkg.Revision=4\nAndroidVersion.ApiLevel={apiLevel}\n");
    }

    /// <summary>Writes the same files as avdmanager 24.0, reduced to the settings CrossLab reads.</summary>
    private void WriteAvd(string name, string package = Package, string? abi = null)
    {
        var content = Path.Combine(_avdHome, $"{name}.avd");
        Directory.CreateDirectory(content);
        var parts = package.Split(';');
        File.WriteAllText(
            Path.Combine(_avdHome, $"{name}.ini"), $"avd.ini.encoding=UTF-8\npath={content}\ntarget={parts[1]}\n");
        File.WriteAllText(
            Path.Combine(content, "config.ini"),
            $"""
            abi.type={abi ?? parts[3]}
            hw.cpu.ncore=4
            hw.device.name=pixel_8
            hw.lcd.density=420
            hw.lcd.height=2400
            hw.lcd.width=1080
            hw.ramSize=2048
            image.sysdir.1={string.Join(Path.DirectorySeparatorChar, parts)}{Path.DirectorySeparatorChar}
            tag.id={parts[2]}
            """);
    }

    private sealed record Call(
        string FileName, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string>? Environment, TimeSpan Timeout);

    private sealed class FakeRunner : IProcessRunner
    {
        public List<Call> Calls { get; } = [];

        public Func<Call, CommandResult> Handler { get; set; } = _ => new CommandResult(1, string.Empty, string.Empty);

        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var call = new Call(fileName, arguments, environment, timeout);
            Calls.Add(call);
            return Task.FromResult(Handler(call));
        }
    }

    /// <summary>Real file system, but controlled environment variables, OS flags and architecture.</summary>
    private sealed class TestHost : IAndroidHostEnvironment
    {
        private readonly AndroidHostEnvironment _real = new();

        public Dictionary<string, string?> Variables { get; } = [];
        public bool IsWindows { get; set; } = System.OperatingSystem.IsWindows();
        public bool IsLinux => !IsWindows;
        public bool IsMacOS => false;
        public string OperatingSystem => "Test";
        public string Architecture { get; set; } = "X64";
        public int CpuCount => 4;
        public long TotalMemoryMb => 8192;

        public long? GetAvailableDiskMb(string? path) => null;
        public string? GetEnvironmentVariable(string name) => Variables.GetValueOrDefault(name);
        public bool FileExists(string path) => _real.FileExists(path);
        public bool DirectoryExists(string path) => _real.DirectoryExists(path);
        public bool CanOpenReadWrite(string path) => _real.CanOpenReadWrite(path);
        public IReadOnlyList<string> GetDirectories(string path) => _real.GetDirectories(path);
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => _real.GetFiles(path, searchPattern);
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
