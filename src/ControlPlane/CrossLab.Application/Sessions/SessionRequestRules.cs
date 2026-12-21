using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

/// <summary>
/// The checks a session request and a template share: everything that does not depend on which nodes are online
/// or who is asking. Errors are added under the request's property names.
/// </summary>
public static class SessionRequestRules
{
    public const double MinCpu = 0.5;
    public const double MaxCpu = 8;
    public const int MinMemoryMb = 1024;
    public const int MaxMemoryMb = 16 * 1024;

    public static bool IsAndroid(string? environmentId) =>
        string.Equals(environmentId, BrowserSession.AndroidEnvironmentId, StringComparison.OrdinalIgnoreCase);

    public static bool IsValidAvdName(string? name) =>
        name is { Length: > 0 and <= BrowserSession.MaxAvdNameLength }
        && char.IsAsciiLetterOrDigit(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    public static void Check(CreateSessionRequest request, SessionOptions options, Dictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(errors);
        var isAndroid = IsAndroid(request.EnvironmentId);
        BrowserEnvironment? env = null;
        if (!isAndroid && !options.Environments.TryGetValue(request.EnvironmentId ?? string.Empty, out env))
        {
            errors[nameof(request.EnvironmentId)] = ["Unknown environment."];
        }

        if (!Enum.TryParse<SessionMode>(request.Mode, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            errors[nameof(request.Mode)] = ["Mode must be Manual or Automated."];
        }
        else if (isAndroid && mode != SessionMode.Automated)
        {
            errors[nameof(request.Mode)] = ["Android sessions support Automated mode only."];
        }
        else if (env is not null && SessionService.ParseEngine(env.Engine) == SessionEngine.Playwright && mode == SessionMode.Manual)
        {
            errors[nameof(request.Mode)] = ["Playwright environments support Automated mode only."];
        }

        if (request.TimeoutMinutes is { } timeout && (timeout < 1 || timeout > options.MaxTimeoutMinutes))
        {
            errors[nameof(request.TimeoutMinutes)] = [$"Timeout must be between 1 and {options.MaxTimeoutMinutes} minutes."];
        }

        if (request.Cpu is { } cpu && !(cpu >= MinCpu && cpu <= MaxCpu))
        {
            errors[nameof(request.Cpu)] = [$"CPU must be between {MinCpu} and {MaxCpu}."];
        }
        else if (isAndroid && (request.Cpu ?? options.AndroidCpu) is var cores && cores != Math.Floor(cores))
        {
            errors[nameof(request.Cpu)] = ["An emulator needs a whole number of CPU cores."];
        }

        if (request.MemoryMb is < MinMemoryMb or > MaxMemoryMb)
        {
            errors[nameof(request.MemoryMb)] = [$"Memory must be between {MinMemoryMb} and {MaxMemoryMb} MB."];
        }

        if (isAndroid && !IsValidAvdName(request.AvdName))
        {
            errors[nameof(request.AvdName)] = ["Give the name of an AVD: letters, digits, '.', '_' or '-', at most 63 characters."];
        }

        CheckNetwork(request, env, isAndroid, errors);
        CheckSettings(request.Settings, env, isAndroid, errors);
    }

    public static bool SupportsNetworkTools(BrowserEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return SessionService.ParseEngine(env.Engine) == SessionEngine.Selenium && env.Browser is "chrome" or "edge";
    }

    private static void CheckNetwork(
        CreateSessionRequest request, BrowserEnvironment? env, bool isAndroid, Dictionary<string, string[]> errors)
    {
        var profile = NetworkProfiles.Find(request.NetworkProfile);
        if (!string.IsNullOrWhiteSpace(request.NetworkProfile) && profile is null)
        {
            errors[nameof(request.NetworkProfile)] = [$"Choose from: {string.Join(", ", NetworkProfiles.All.Select(p => p.Name))}."];
        }
        else if ((profile is not null || request.CaptureNetwork) && env is not null && !SupportsNetworkTools(env))
        {
            errors[nameof(request.NetworkProfile)] =
                ["Network profiles and request logs need Chrome or Edge with WebDriver. Playwright clients can use their own routing and HAR recording."];
        }
        else if (request.CaptureNetwork && isAndroid)
        {
            errors[nameof(request.CaptureNetwork)] = ["Request logs are available for Chrome and Edge only."];
        }
    }

    private static void CheckSettings(
        SessionSettings? settings, BrowserEnvironment? env, bool isAndroid, Dictionary<string, string[]> errors)
    {
        if (settings is null || settings.IsEmpty())
        {
            return;
        }

        var problems = SessionSettingsRules.Validate(settings).Values.ToList();
        if (isAndroid)
        {
            problems = ["Screen, locale, time zone and variables come from the emulator image. Android templates can set the device, resources and network."];
        }
        else if (env is not null)
        {
            var selenium = SessionService.ParseEngine(env.Engine) == SessionEngine.Selenium;
            if (!selenium && (settings.ScreenWidth is not null || settings.Locale is not null || settings.Variables is { Count: > 0 }))
            {
                problems.Add("With Playwright, set viewport and locale in the test's browser context. Only the time zone can be set here.");
            }
            else if (settings.Locale is not null && env.Browser is not ("chrome" or "edge"))
            {
                problems.Add("The locale can be set for Chrome and Edge only. For Firefox use the intl.accept_languages preference in the test.");
            }
        }

        if (problems.Count > 0)
        {
            errors[nameof(CreateSessionRequest.Settings)] = [.. problems];
        }
    }

    /// <summary>Fills what the request leaves open from the template. A value in the request always wins.</summary>
    public static CreateSessionRequest Apply(SaveTemplateRequest template, CreateSessionRequest request)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(request);
        var asked = request.Settings;
        var settings = new SessionSettings(
            asked?.ScreenWidth ?? template.Settings?.ScreenWidth,
            asked?.ScreenHeight ?? template.Settings?.ScreenHeight,
            asked?.Locale ?? template.Settings?.Locale,
            asked?.TimeZone ?? template.Settings?.TimeZone,
            Merge(template.Settings?.Variables, asked?.Variables));
        return request with
        {
            EnvironmentId = Given(request.EnvironmentId) ?? template.EnvironmentId,
            AvdName = Given(request.AvdName) ?? template.AvdName,
            Mode = Given(request.Mode) ?? template.Mode ?? nameof(SessionMode.Automated),
            TimeoutMinutes = request.TimeoutMinutes ?? template.TimeoutMinutes,
            Cpu = request.Cpu ?? template.Cpu,
            MemoryMb = request.MemoryMb ?? template.MemoryMb,
            RecordVideo = request.RecordVideo || template.RecordVideo,
            CaptureNetwork = request.CaptureNetwork || template.CaptureNetwork,
            NetworkProfile = Given(request.NetworkProfile) ?? template.NetworkProfile,
            Settings = settings.IsEmpty() ? null : settings,
        };
    }

    private static string? Given(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Dictionary<string, string>? Merge(
        IReadOnlyDictionary<string, string>? first, IReadOnlyDictionary<string, string>? second)
    {
        if (first is null && second is null)
        {
            return null;
        }

        var merged = new Dictionary<string, string>(first ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        foreach (var (name, value) in second ?? new Dictionary<string, string>())
        {
            merged[name] = value;
        }

        return merged;
    }
}
