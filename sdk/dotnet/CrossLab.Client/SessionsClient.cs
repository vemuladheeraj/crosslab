using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Client;

/// <summary>Browser and Android sessions. Use <c>android</c> as the environment and give an AVD name for Android.</summary>
public sealed class SessionsClient
{
    private const int PageSize = 200;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private readonly Transport _transport;
    private readonly TimeProvider _clock;

    internal SessionsClient(Transport transport, TimeProvider clock) => (_transport, _clock) = (transport, clock);

    /// <summary>The newest sessions, at most <see cref="SessionQuery.Limit"/>.</summary>
    public Task<IReadOnlyList<SessionDto>> ListAsync(SessionQuery? query = null, CancellationToken cancellationToken = default)
    {
        var q = query ?? new SessionQuery();
        return _transport.GetAsync<IReadOnlyList<SessionDto>>(
            Query.With(ApiRoutes.Sessions, ("state", q.State), ("browser", q.Browser), ("engine", q.Engine), ("testRunId", q.TestRunId),
                ("projectId", q.ProjectId), ("before", q.Before), ("limit", q.Limit)),
            cancellationToken);
    }

    /// <summary>All sessions that match, newest first, fetched page by page as you read.</summary>
    public async IAsyncEnumerable<SessionDto> ListAllAsync(
        SessionQuery? query = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var next = (query ?? new SessionQuery()) with { Limit = PageSize };
        while (true)
        {
            var page = await ListAsync(next, cancellationToken).ConfigureAwait(false);
            foreach (var session in page)
            {
                yield return session;
            }

            if (page.Count < PageSize)
            {
                yield break;
            }

            next = next with { Before = page[^1].CreatedAt };
        }
    }

    public Task<SessionDto> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}", cancellationToken);

    /// <summary>
    /// Asks for a session and returns at once, before it can be used. The addresses in the result contain the
    /// session's credential and are not shown again.
    /// </summary>
    public Task<CreateSessionResponse> CreateAsync(CreateSessionRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<CreateSessionResponse>(HttpMethod.Post, ApiRoutes.Sessions, request, cancellationToken);

    /// <summary>
    /// Starts a session, waits until it can be used, and stops it when the result is disposed. If waiting fails or is
    /// cancelled, the session is stopped before the exception reaches you.
    /// </summary>
    /// <param name="request">What to start.</param>
    /// <param name="readyTimeout">Longest wait, five minutes by default: a node may first have to download an image or boot an emulator.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public async Task<RunningSession> StartAsync(
        CreateSessionRequest request, TimeSpan? readyTimeout = null, CancellationToken cancellationToken = default)
    {
        var created = await CreateAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            var ready = await WaitUntilReadyAsync(created.Session.Id, readyTimeout, cancellationToken).ConfigureAwait(false);
            return new RunningSession(this, created with { Session = ready });
        }
        catch
        {
            await StopQuietlyAsync(created.Session.Id).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Waits until the session is ready or already in use.</summary>
    /// <exception cref="CrossLabSessionException">It ended first, or was not ready in time.</exception>
    public async Task<SessionDto> WaitUntilReadyAsync(Guid id, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? TimeSpan.FromMinutes(5);
        var started = _clock.GetTimestamp();
        while (true)
        {
            var session = await GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (session.EndedAt is not null)
            {
                throw new CrossLabSessionException(
                    $"Session {id} ended before it was ready ({session.State}): {session.FailureReason ?? "no reason given"}", session);
            }

            if (session.State is "Ready" or "Running")
            {
                return session;
            }

            if (_clock.GetElapsedTime(started) >= limit)
            {
                throw new CrossLabSessionException($"Session {id} was not ready after {limit.TotalSeconds:0} seconds; it is {session.State}.", session);
            }

            await Task.Delay(PollInterval, _clock, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until the session has ended and its evidence is stored.</summary>
    public async Task<SessionDto> WaitUntilEndedAsync(Guid id, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? TimeSpan.FromMinutes(5);
        var started = _clock.GetTimestamp();
        while (true)
        {
            var session = await GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (session.EndedAt is not null && session.CleanupState != "Pending")
            {
                return session;
            }

            if (_clock.GetElapsedTime(started) >= limit)
            {
                throw new CrossLabSessionException($"Session {id} had not ended after {limit.TotalSeconds:0} seconds; it is {session.State}.", session);
            }

            await Task.Delay(PollInterval, _clock, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Stops the session. CrossLab then stores its evidence and removes the browser or emulator.</summary>
    public Task<SessionDto> StopAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<SessionDto>(HttpMethod.Post, $"{ApiRoutes.Sessions}/{id}/stop", null, cancellationToken);

    /// <summary>What happened to the session, oldest first.</summary>
    public Task<IReadOnlyList<SessionEventDto>> ListEventsAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<SessionEventDto>>($"{ApiRoutes.Sessions}/{id}/events", cancellationToken);

    /// <summary>Slows down or cuts the connection of a running Chromium session. Null restores it.</summary>
    public Task<SessionDto> SetNetworkProfileAsync(Guid id, string? profile, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<SessionDto>(HttpMethod.Put, $"{ApiRoutes.Sessions}/{id}/network", new SetNetworkProfileRequest(profile), cancellationToken);

    /// <summary>Takes a screenshot and stores it with the session.</summary>
    public Task<ArtifactDto> CaptureScreenshotAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ArtifactDto>(HttpMethod.Post, $"{ApiRoutes.Sessions}/{id}/screenshots", null, cancellationToken);

    internal async Task StopQuietlyAsync(Guid id)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await StopAsync(id, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CrossLabException or OperationCanceledException)
        {
            // It ended by itself, or CrossLab is unreachable and will end it when its time is up.
        }
    }
}

/// <summary>A session that can be used. Disposing it stops the session.</summary>
public sealed class RunningSession : IAsyncDisposable
{
    private readonly SessionsClient _sessions;
    private readonly CreateSessionResponse _created;

    internal RunningSession(SessionsClient sessions, CreateSessionResponse created) => (_sessions, _created) = (sessions, created);

    public Guid Id => _created.Session.Id;

    /// <summary>The session when it became ready.</summary>
    public SessionDto Session => _created.Session;

    /// <summary>For Selenium's RemoteWebDriver and Appium clients. Contains the session's credential: do not log it.</summary>
    public string WebDriverUrl => _created.WebDriverUrl;

    /// <summary>For Playwright's ConnectAsync, together with <see cref="PlaywrightHeaders"/>. Null for other engines.</summary>
    public string? PlaywrightUrl => _created.PlaywrightUrl;

    /// <summary>The headers that ConnectAsync must send. They contain the session's credential: do not log them.</summary>
    public IReadOnlyDictionary<string, string> PlaywrightHeaders =>
        new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = $"Bearer {_created.AccessToken}" };

    /// <summary>The line that connects a test to this session in an imported report. Write it to the test's output.</summary>
    public string ReportLine => $"crosslab-session: {Id}";

    /// <summary>Stops the session. A failure to stop is ignored, so that it does not hide a test's own failure.</summary>
    public async ValueTask DisposeAsync() => await _sessions.StopQuietlyAsync(Id).ConfigureAwait(false);

    /// <summary>Without the addresses, which are secret.</summary>
    public override string ToString() => $"Session {Id} ({_created.Session.EnvironmentId})";
}

/// <summary>The device behind an Android session.</summary>
public sealed class AndroidClient
{
    private readonly Transport _transport;

    internal AndroidClient(Transport transport) => _transport = transport;

    private static string Path(Guid sessionId, string rest) => $"{ApiRoutes.Sessions}/{sessionId}/android/{rest}";

    /// <summary>Installs an APK.</summary>
    public async Task<AndroidAppInstallResultDto> InstallAppAsync(
        Guid sessionId, Stream apk, string fileName = "app.apk", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apk);
        using var file = new StreamContent(apk);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.android.package-archive");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        return await _transport.UploadAsync<AndroidAppInstallResultDto>(Path(sessionId, "apps"), form, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="sessionId">The session.</param>
    /// <param name="packageName">For example <c>com.example.app</c>.</param>
    /// <param name="activity">Null starts the app's main activity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<AndroidAppActionResultDto> LaunchAppAsync(
        Guid sessionId, string packageName, string? activity = null, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<AndroidAppActionResultDto>(
            HttpMethod.Post, Path(sessionId, "apps/launch"), new AndroidAppActionRequest(packageName, activity), cancellationToken);

    public Task<AndroidAppActionResultDto> TerminateAppAsync(Guid sessionId, string packageName, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<AndroidAppActionResultDto>(
            HttpMethod.Post, Path(sessionId, "apps/terminate"), new AndroidAppActionRequest(packageName), cancellationToken);

    public Task<AndroidAppInfoDto> GetAppAsync(Guid sessionId, string packageName, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<AndroidAppInfoDto>(Path(sessionId, $"apps/{Uri.EscapeDataString(packageName)}"), cancellationToken);

    public Task<AndroidAppActionResultDto> UninstallAppAsync(Guid sessionId, string packageName, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<AndroidAppActionResultDto>(
            HttpMethod.Delete, Path(sessionId, $"apps/{Uri.EscapeDataString(packageName)}"), null, cancellationToken);

    public Task<AndroidDeviceInfoDto> GetDeviceAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<AndroidDeviceInfoDto>(Path(sessionId, "device"), cancellationToken);

    /// <summary>Changes rotation, network, location, time zone or an app's language.</summary>
    public Task<AndroidDeviceSettingsResultDto> ChangeDeviceAsync(
        Guid sessionId, AndroidDeviceSettingsRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<AndroidDeviceSettingsResultDto>(HttpMethod.Put, Path(sessionId, "device"), request, cancellationToken);

    /// <summary>Stores the device's log as evidence.</summary>
    public Task<ArtifactDto> CaptureLogcatAsync(Guid sessionId, int? lines = null, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ArtifactDto>(HttpMethod.Post, Query.With(Path(sessionId, "logcat"), ("lines", lines)), null, cancellationToken);

    public Task<AndroidRecordingStatusDto> StartRecordingAsync(
        Guid sessionId, int? maxDurationSeconds = null, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<AndroidRecordingStatusDto>(
            HttpMethod.Post, Path(sessionId, "recording/start"), new AndroidRecordingStartRequest(maxDurationSeconds), cancellationToken);

    /// <summary>Stops recording and stores the video as evidence.</summary>
    public Task<ArtifactDto> StopRecordingAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ArtifactDto>(HttpMethod.Post, Path(sessionId, "recording/stop"), null, cancellationToken);
}
