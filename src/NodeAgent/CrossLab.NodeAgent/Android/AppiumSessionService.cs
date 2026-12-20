using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public enum AppiumManagedSessionState
{
    Creating,
    Ready,
    Stopping,
    Deleted,
    Failed,
}

public sealed record AppiumManagedSession(
    Guid CrossLabSessionId,
    Guid EmulatorInstanceId,
    string AvdName,
    string AdbSerial,
    string AppiumSessionId,
    int SystemPort,
    string RuntimeSecret,
    AppiumManagedSessionState State,
    bool AcceptingCommands);

public sealed record AppiumSessionCreateResult(
    AppiumManagedSession? Session,
    AppiumDiagnostic? Error)
{
    public bool Succeeded => Session is { State: AppiumManagedSessionState.Ready } && Error is null;
}

public sealed record AppiumHttpResponse(
    bool Reachable,
    int StatusCode,
    string Body,
    string? Error = null)
{
    public bool IsSuccess => Reachable && StatusCode is >= 200 and <= 299;
}

public interface IAppiumSessionClient
{
    Task<AppiumHttpResponse> CreateSessionAsync(string host, int port, string capabilitiesJson, TimeSpan timeout, CancellationToken cancellationToken);

    Task<AppiumHttpResponse> DeleteSessionAsync(string host, int port, string appiumSessionId, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>Loopback HTTP client for Appium session creation and deletion. Never follows redirects.</summary>
public sealed class AppiumSessionClient(HttpClient http) : IAppiumSessionClient
{
    public async Task<AppiumHttpResponse> CreateSessionAsync(
        string host, int port, string capabilitiesJson, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var uri = BuildUri(host, port, "session");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            using var content = new StringContent(capabilitiesJson, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(uri, content, linked.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            return new AppiumHttpResponse(true, (int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return new AppiumHttpResponse(false, 0, string.Empty, AndroidLogRedactor.Redact(ex.Message));
        }
    }

    public async Task<AppiumHttpResponse> DeleteSessionAsync(
        string host, int port, string appiumSessionId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var uri = BuildUri(host, port, $"session/{Uri.EscapeDataString(appiumSessionId)}");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            using var response = await http.DeleteAsync(uri, linked.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            return new AppiumHttpResponse(true, (int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return new AppiumHttpResponse(false, 0, string.Empty, AndroidLogRedactor.Redact(ex.Message));
        }
    }

    private static Uri BuildUri(string host, int port, string relative)
    {
        var uriHost = host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('[') ? $"[{host}]" : host;
        return new Uri($"http://{uriHost}:{port.ToString(CultureInfo.InvariantCulture)}/{relative}");
    }
}

public interface IAppiumSessionService
{
    Uri ServerUri { get; }

    AppiumManagedSession? FindLive(Guid crossLabSessionId);

    void StopAcceptingCommands(Guid crossLabSessionId);

    Task<AppiumSessionCreateResult> CreateAsync(
        Guid crossLabSessionId,
        Guid emulatorInstanceId,
        string avdName,
        string adbSerial,
        int? apiLevel,
        string runtimeSecret,
        CancellationToken cancellationToken);

    Task DeleteAsync(Guid crossLabSessionId, CancellationToken cancellationToken);
}

/// <summary>
/// Manages UiAutomator2 sessions against the single loopback-bound Appium server on this node.
/// Guarantees unique system port allocation, strict W3C capability construction, and safe partial cleanup.
/// </summary>
public sealed partial class AppiumSessionService(
    IAppiumServerService server,
    IAppiumSessionClient client,
    UiAutomator2SystemPortAllocator ports,
    IOptions<AndroidOptions> androidOptions,
    ILogger<AppiumSessionService> logger) : IAppiumSessionService
{
    private readonly AppiumOptions _options = androidOptions.Value.Appium;
    private readonly ConcurrentDictionary<Guid, AppiumManagedSession> _sessions = new();

    public Uri ServerUri
    {
        get
        {
            var host = _options.AppiumHost.Contains(':', StringComparison.Ordinal) && !_options.AppiumHost.StartsWith('[')
                ? $"[{_options.AppiumHost}]"
                : _options.AppiumHost;
            return new Uri($"http://{host}:{_options.AppiumPort.ToString(CultureInfo.InvariantCulture)}/");
        }
    }

    public AppiumManagedSession? FindLive(Guid crossLabSessionId) =>
        _sessions.TryGetValue(crossLabSessionId, out var session)
        && session.AcceptingCommands
        && session.State == AppiumManagedSessionState.Ready
            ? session
            : null;

    public void StopAcceptingCommands(Guid crossLabSessionId)
    {
        _sessions.AddOrUpdate(
            crossLabSessionId,
            _ => throw new InvalidOperationException(),
            (_, existing) => existing with { AcceptingCommands = false, State = AppiumManagedSessionState.Stopping });
    }

    public async Task<AppiumSessionCreateResult> CreateAsync(
        Guid crossLabSessionId,
        Guid emulatorInstanceId,
        string avdName,
        string adbSerial,
        int? apiLevel,
        string runtimeSecret,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(avdName);
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeSecret);

        if (_sessions.TryGetValue(crossLabSessionId, out var existing)
            && existing.State == AppiumManagedSessionState.Ready)
        {
            return existing.AdbSerial == adbSerial && existing.EmulatorInstanceId == emulatorInstanceId
                ? new AppiumSessionCreateResult(existing, null)
                : new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                    AppiumErrorCode.InvalidConfiguration, "CrossLab session is already bound to a different emulator."));
        }

        if (!server.IsRunning)
        {
            return new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                AppiumErrorCode.StatusUnreachable, "Appium server is not ready on this node."));
        }

        var systemPort = await ports.TryAllocateAsync(crossLabSessionId, cancellationToken).ConfigureAwait(false);
        if (systemPort is not { } port)
        {
            return new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                AppiumErrorCode.PortInUse, "No free UiAutomator2 system port is available on this node."));
        }

        var payload = BuildCapabilitiesJson(avdName, adbSerial, port, apiLevel, _options.SessionTimeoutSeconds);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.SessionCommandTimeoutSeconds, 10, 300));
        string? createdAppiumId = null;

        try
        {
            var probeHost = string.Equals(_options.AppiumHost, "localhost", StringComparison.OrdinalIgnoreCase)
                ? "127.0.0.1"
                : _options.AppiumHost;
            var response = await client.CreateSessionAsync(probeHost, _options.AppiumPort, payload, timeout, cancellationToken)
                .ConfigureAwait(false);

            if (!response.Reachable)
            {
                await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
                return new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                    AppiumErrorCode.StatusUnreachable, "Could not reach Appium server to create UiAutomator2 session.", response.Error));
            }

            if (!response.IsSuccess)
            {
                await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
                var message = ExtractErrorMessage(response.Body) ?? $"Appium returned HTTP {response.StatusCode}.";
                return new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                    AppiumErrorCode.ProcessStartFailed, "Appium failed to create UiAutomator2 session.", AndroidLogRedactor.Redact(message)));
            }

            createdAppiumId = ExtractSessionId(response.Body);
            if (!AppiumCapabilityValidator.IsSafeAppiumSessionId(createdAppiumId))
            {
                await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
                return new AppiumSessionCreateResult(null, new AppiumDiagnostic(
                    AppiumErrorCode.StatusUnreachable, "Appium returned a malformed session response."));
            }

            cancellationToken.ThrowIfCancellationRequested();

            var managed = new AppiumManagedSession(
                crossLabSessionId,
                emulatorInstanceId,
                avdName,
                adbSerial,
                createdAppiumId!,
                port,
                runtimeSecret,
                AppiumManagedSessionState.Ready,
                AcceptingCommands: true);
            _sessions[crossLabSessionId] = managed;
            LogCreated(crossLabSessionId, createdAppiumId!, adbSerial, port);
            return new AppiumSessionCreateResult(managed, null);
        }
        catch (OperationCanceledException)
        {
            if (createdAppiumId is not null)
            {
                await DeleteRemoteBestEffortAsync(createdAppiumId).ConfigureAwait(false);
            }

            await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
            throw;
        }
    }

    public async Task DeleteAsync(Guid crossLabSessionId, CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(crossLabSessionId, out var session))
        {
            // Ensure any port reservation left by a partial failure is still released.
            await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
            return;
        }

        // 1. Stop accepting new commands immediately.
        _sessions[crossLabSessionId] = session with { AcceptingCommands = false, State = AppiumManagedSessionState.Stopping };

        // 2. Delete remote Appium session (best effort; 404 or unreachable server must not leak the port).
        if (!string.IsNullOrEmpty(session.AppiumSessionId))
        {
            await DeleteRemoteBestEffortAsync(session.AppiumSessionId).ConfigureAwait(false);
        }

        // 3. Always release the UiAutomator2 system port.
        await ports.ReleaseAsync(crossLabSessionId).ConfigureAwait(false);
        _sessions.TryRemove(crossLabSessionId, out _);
        LogDeleted(crossLabSessionId, session.AppiumSessionId, session.SystemPort);
    }

    internal static string BuildCapabilitiesJson(
        string avdName, string adbSerial, int systemPort, int? apiLevel, int newCommandTimeoutSeconds)
    {
        var alwaysMatch = new JsonObject
        {
            ["platformName"] = "Android",
            ["appium:automationName"] = "UiAutomator2",
            ["appium:udid"] = adbSerial,
            ["appium:deviceName"] = avdName,
            ["appium:systemPort"] = systemPort,
            ["appium:newCommandTimeout"] = newCommandTimeoutSeconds,
            ["appium:noReset"] = true,
            ["appium:fullReset"] = false,
        };

        if (apiLevel is > 0)
        {
            alwaysMatch["appium:platformVersion"] = MapPlatformVersion(apiLevel.Value);
        }

        return new JsonObject { ["capabilities"] = new JsonObject { ["alwaysMatch"] = alwaysMatch } }.ToJsonString();
    }

    private static string MapPlatformVersion(int apiLevel) => apiLevel switch
    {
        >= 33 => (apiLevel - 20).ToString(CultureInfo.InvariantCulture),
        32 or 31 => "12",
        30 => "11",
        29 => "10",
        28 => "9",
        27 => "8.1",
        26 => "8.0",
        _ => apiLevel.ToString(CultureInfo.InvariantCulture),
    };

    private async Task DeleteRemoteBestEffortAsync(string appiumSessionId)
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.SessionCommandTimeoutSeconds, 10, 120));
        var probeHost = string.Equals(_options.AppiumHost, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "127.0.0.1"
            : _options.AppiumHost;
        var res = await client.DeleteSessionAsync(probeHost, _options.AppiumPort, appiumSessionId, timeout, CancellationToken.None)
            .ConfigureAwait(false);
        if (!res.IsSuccess && res.StatusCode != (int)HttpStatusCode.NotFound)
        {
            LogDeleteWarning(appiumSessionId, res.StatusCode, res.Error ?? "unknown");
        }
    }

    private static string? ExtractSessionId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("value", out var value)
                && value.ValueKind == JsonValueKind.Object
                && value.TryGetProperty("sessionId", out var sid)
                && sid.ValueKind == JsonValueKind.String)
            {
                return sid.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? ExtractErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("value", out var value)
                && value.ValueKind == JsonValueKind.Object
                && value.TryGetProperty("message", out var msg)
                && msg.ValueKind == JsonValueKind.String)
            {
                return msg.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created UiAutomator2 session {AppiumSessionId} for CrossLab session {SessionId} on {AdbSerial} (systemPort={SystemPort})")]
    private partial void LogCreated(Guid sessionId, string appiumSessionId, string adbSerial, int systemPort);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted UiAutomator2 session {AppiumSessionId} for CrossLab session {SessionId} (released systemPort={SystemPort})")]
    private partial void LogDeleted(Guid sessionId, string appiumSessionId, int systemPort);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort DELETE of Appium session {AppiumSessionId} returned status={StatusCode}: {Error}")]
    private partial void LogDeleteWarning(string appiumSessionId, int statusCode, string error);
}
