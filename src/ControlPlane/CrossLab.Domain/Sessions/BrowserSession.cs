namespace CrossLab.Domain.Sessions;

/// <summary>
/// One isolated runtime requested by a user: a browser, or an Android emulator. Both share this lifecycle;
/// the name predates Android and is kept so that the stored model does not change.
/// </summary>
public sealed class BrowserSession
{
    public const int MaxFailureLength = 1024;
    public const int MaxTestNameLength = 256;
    public const int MaxAvdNameLength = 63;
    public const int MaxAdbSerialLength = 32;
    public const int MaxAppiumSessionIdLength = 128;
    public const int MaxAppiumStateLength = 32;

    /// <summary>Environment id and browser name of Android sessions.</summary>
    public const string AndroidEnvironmentId = "android";

    /// <summary>How often a session that never became ready is moved to another node after losing its node.</summary>
    public const int MaxStartAttempts = 3;

    private static readonly Dictionary<SessionState, SessionState[]> Transitions = new()
    {
        [SessionState.Requested] = [SessionState.Queued, SessionState.Cancelled],
        [SessionState.Queued] = [SessionState.Allocating, SessionState.AllocationFailed, SessionState.Cancelled, SessionState.TimedOut],
        [SessionState.Allocating] = [SessionState.Starting, SessionState.Queued, SessionState.AllocationFailed, SessionState.StartupFailed, SessionState.Cancelled, SessionState.TimedOut],
        [SessionState.Starting] = [SessionState.Ready, SessionState.Queued, SessionState.StartupFailed, SessionState.Cancelled, SessionState.TimedOut],
        [SessionState.Ready] = [SessionState.Running, SessionState.Stopping, SessionState.ExecutionFailed, SessionState.TimedOut],
        [SessionState.Running] = [SessionState.Stopping, SessionState.ExecutionFailed, SessionState.TimedOut],
        [SessionState.Stopping] = [SessionState.CollectingEvidence, SessionState.ExecutionFailed],
        [SessionState.CollectingEvidence] = [SessionState.Completed, SessionState.ExecutionFailed],
    };

    private BrowserSession()
    {
        // Required by EF Core.
        EnvironmentId = string.Empty;
        Browser = string.Empty;
        BrowserVersion = string.Empty;
        Image = string.Empty;
        AccessTokenHash = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; } = Identity.Organization.DefaultId;

    /// <summary>Null only while a warm session waits to be claimed.</summary>
    public Guid? ProjectId { get; private set; } = Identity.Project.DefaultId;

    /// <summary>The member who started the session, directly or through an API key. Null for sessions from before accounts existed.</summary>
    public Guid? OwnerUserId { get; private set; }

    public Guid? ApiKeyId { get; private set; }

    /// <summary>Started in advance and not yet used by anybody.</summary>
    public bool IsWarm { get; private set; }

    public string EnvironmentId { get; private set; }

    public string Browser { get; private set; }

    public string BrowserVersion { get; private set; }

    public string Image { get; private set; }

    public SessionMode Mode { get; private set; }

    public SessionEngine Engine { get; private set; }

    public bool RecordVideo { get; private set; }

    /// <summary>Keep metadata of the browser's network requests as evidence.</summary>
    public bool CaptureNetwork { get; private set; }

    /// <summary>Simulated connection, e.g. "slow-3g"; null for the real one.</summary>
    public string? NetworkProfile { get; private set; }

    /// <summary>Screen, locale, time zone and variables; null for the image's own.</summary>
    public RuntimeSettings? Settings { get; private set; }

    /// <summary>The template it was started from, e.g. "checkout@3".</summary>
    public string? Template { get; private set; }

    /// <summary>The agent that last started it, kept because the node may be updated or removed later.</summary>
    public string? AgentVersion { get; private set; }

    public string? NodeSystem { get; private set; }

    public Guid? TestRunId { get; private set; }

    public string? TestName { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public SessionState State { get; private set; }

    public CleanupState Cleanup { get; private set; }

    public Guid? NodeId { get; private set; }

    public DateTimeOffset? AllocatedAt { get; private set; }

    public int StartAttempts { get; private set; }

    public double CpuLimit { get; private set; }

    public int MemoryMb { get; private set; }

    public int TimeoutMinutes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset StateChangedAt { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public string? FailureReason { get; private set; }

    /// <summary>Hash of the token the session owner uses for WebDriver access.</summary>
    public string AccessTokenHash { get; private set; }

    /// <summary>
    /// Short-lived secret shared with the assigned node to authenticate gateway traffic and protect the
    /// browser container. Cleared when the session ends.
    /// </summary>
    public string? RuntimeSecret { get; private set; }

    public string? WebDriverSessionId { get; private set; }

    /// <summary>The requested AVD; null for browser sessions.</summary>
    public string? AvdName { get; private set; }

    /// <summary>The node's id of the emulator that served this session.</summary>
    public Guid? EmulatorInstanceId { get; private set; }

    public string? AdbSerial { get; private set; }

    /// <summary>The Appium UiAutomator2 session bound to this CrossLab Android session.</summary>
    public string? AppiumSessionId { get; private set; }

    /// <summary>Internal UiAutomator2 host-side system port. Never exposed in public DTOs.</summary>
    public int? SystemPort { get; private set; }

    public string? AppiumState { get; private set; }

    /// <summary>Optimistic concurrency token.</summary>
    public int Version { get; private set; }

    public bool IsTerminal => !Transitions.ContainsKey(State);

    public bool HoldsNodeResources => NodeId is not null && (!IsTerminal || Cleanup == CleanupState.Pending);

    public static BrowserSession Create(
        string environmentId,
        string browser,
        string browserVersion,
        string image,
        SessionMode mode,
        double cpuLimit,
        int memoryMb,
        int timeoutMinutes,
        string accessTokenHash,
        string runtimeSecret,
        DateTimeOffset now,
        SessionEngine engine = SessionEngine.Selenium,
        bool recordVideo = false,
        Guid? testRunId = null,
        string? testName = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessTokenHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeSecret);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(memoryMb);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMinutes);

        return new BrowserSession
        {
            // Version 4: fully random, so ids cannot be guessed from creation time.
            Id = Guid.NewGuid(),
            EnvironmentId = environmentId,
            Browser = browser,
            BrowserVersion = browserVersion,
            Image = image,
            Mode = mode,
            Engine = engine,
            RecordVideo = recordVideo,
            TestRunId = testRunId,
            TestName = ClipTestName(testName),
            Tags = TestRun.NormalizeTags(tags),
            State = SessionState.Requested,
            CpuLimit = cpuLimit,
            MemoryMb = memoryMb,
            TimeoutMinutes = timeoutMinutes,
            AccessTokenHash = accessTokenHash,
            RuntimeSecret = runtimeSecret,
            CreatedAt = now,
            StateChangedAt = now,
            ExpiresAt = now.AddMinutes(timeoutMinutes),
        };
    }

    public static BrowserSession CreateAndroid(
        string avdName,
        double cpuLimit,
        int memoryMb,
        int timeoutMinutes,
        string accessTokenHash,
        string runtimeSecret,
        DateTimeOffset now,
        Guid? testRunId = null,
        string? testName = null,
        IEnumerable<string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(avdName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(avdName.Length, MaxAvdNameLength);

        // An emulator has no container image or browser version.
        var session = Create(
            AndroidEnvironmentId, AndroidEnvironmentId, string.Empty, "-", SessionMode.Automated,
            cpuLimit, memoryMb, timeoutMinutes, accessTokenHash, runtimeSecret, now,
            SessionEngine.Android, recordVideo: false, testRunId, testName, tags);
        session.Image = string.Empty;
        session.AvdName = avdName;
        return session;
    }

    public BrowserSession OwnedBy(Guid organizationId, Guid? projectId, Guid? ownerUserId, Guid? apiKeyId)
    {
        OrganizationId = organizationId;
        ProjectId = projectId;
        OwnerUserId = ownerUserId;
        ApiKeyId = apiKeyId;
        return this;
    }

    public BrowserSession WithDiagnostics(bool captureNetwork, string? networkProfile)
    {
        CaptureNetwork = captureNetwork;
        NetworkProfile = networkProfile;
        return this;
    }

    public BrowserSession WithSettings(RuntimeSettings? settings, string? template)
    {
        Settings = settings;
        Template = template;
        return this;
    }

    /// <summary>Notes what will run it, for comparing sessions later.</summary>
    public void RecordNode(string agentVersion, string nodeSystem)
    {
        AgentVersion = Clip(agentVersion, 64);
        NodeSystem = Clip(nodeSystem, 160);
    }

    private static string Clip(string value, int length) => value.Length <= length ? value : value[..length];

    /// <summary>Marks a session that is started ahead of demand and belongs to no project yet.</summary>
    public BrowserSession AsWarm(Guid organizationId)
    {
        IsWarm = true;
        return OwnedBy(organizationId, null, null, null);
    }

    /// <summary>
    /// Hands a ready warm session to its first and only user. The runtime was never used before, and the
    /// new access token replaces one that was never given out.
    /// </summary>
    public void Claim(
        Guid projectId, Guid? ownerUserId, Guid? apiKeyId, string accessTokenHash, int timeoutMinutes,
        Guid? testRunId, string? testName, IEnumerable<string>? tags, DateTimeOffset now)
    {
        if (!IsWarm || State != SessionState.Ready)
        {
            throw new InvalidOperationException("Only a ready warm session can be claimed.");
        }

        IsWarm = false;
        OwnedBy(OrganizationId, projectId, ownerUserId, apiKeyId);
        AccessTokenHash = accessTokenHash;
        TimeoutMinutes = timeoutMinutes;
        TestRunId = testRunId;
        TestName = ClipTestName(testName);
        Tags = TestRun.NormalizeTags(tags);
        CreatedAt = now;
        ExpiresAt = now.AddMinutes(timeoutMinutes);
        ReadyAt = now;
        Version++;
    }

    /// <summary>
    /// The node was lost before anybody could use the session, so it goes back to the queue. The old node
    /// removes its leftovers when it returns, because the session is no longer assigned to it. The runtime
    /// secret stays the same: if that node gets the session again it may still hold a container using it.
    /// </summary>
    /// <returns><c>false</c> if it was already tried too often.</returns>
    public bool TryRequeue(DateTimeOffset now)
    {
        if (State is not (SessionState.Allocating or SessionState.Starting) || StartAttempts >= MaxStartAttempts)
        {
            return false;
        }

        MoveTo(SessionState.Queued, now);
        NodeId = null;
        AllocatedAt = null;
        Cleanup = CleanupState.NotRequired;
        EmulatorInstanceId = null;
        AdbSerial = null;
        AppiumSessionId = null;
        AppiumState = null;
        SystemPort = null;
        return true;
    }

    /// <summary>Records which emulator the node assigned. Only meaningful for a running Android session.</summary>
    public void AttachEmulator(Guid instanceId, string adbSerial)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(adbSerial.Length, MaxAdbSerialLength);
        if (Engine != SessionEngine.Android || IsTerminal
            || (EmulatorInstanceId == instanceId && AdbSerial == adbSerial))
        {
            return;
        }

        EmulatorInstanceId = instanceId;
        AdbSerial = adbSerial;
        Version++;
    }

    /// <summary>Records the Appium UiAutomator2 session association and internal system port.</summary>
    public void AttachAppium(string? appiumSessionId, string? appiumState, int? systemPort)
    {
        if (Engine != SessionEngine.Android)
        {
            return;
        }

        var changed = false;
        if (appiumSessionId is not null && !IsTerminal && AppiumSessionId != appiumSessionId)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(appiumSessionId.Length, MaxAppiumSessionIdLength);
            AppiumSessionId = appiumSessionId;
            changed = true;
        }

        if (appiumState is not null && AppiumState != appiumState)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(appiumState.Length, MaxAppiumStateLength);
            AppiumState = appiumState;
            changed = true;
        }

        if (systemPort is not null && SystemPort != systemPort)
        {
            SystemPort = systemPort;
            changed = true;
        }

        if (changed)
        {
            Version++;
        }
    }

    public bool CanTransitionTo(SessionState next) =>
        Transitions.TryGetValue(State, out var allowed) && allowed.Contains(next);

    public void Enqueue(DateTimeOffset now) => MoveTo(SessionState.Queued, now);

    public void Allocate(Guid nodeId, DateTimeOffset now)
    {
        MoveTo(SessionState.Allocating, now);
        NodeId = nodeId;
        AllocatedAt = now;
        StartAttempts++;
        Cleanup = CleanupState.Pending;
    }

    public void MarkStarting(DateTimeOffset now) => MoveTo(SessionState.Starting, now);

    public void MarkReady(string? webDriverSessionId, DateTimeOffset now)
    {
        MoveTo(SessionState.Ready, now);
        ReadyAt = now;
        WebDriverSessionId = webDriverSessionId;
    }

    public void MarkRunning(DateTimeOffset now) => MoveTo(SessionState.Running, now);

    public void AttachWebDriverSession(string webDriverSessionId)
    {
        WebDriverSessionId = webDriverSessionId;
        Version++;
    }

    /// <summary>Safe to call repeatedly. Sessions that never became ready are cancelled.</summary>
    /// <returns><c>true</c> if the state changed.</returns>
    public bool RequestStop(DateTimeOffset now)
    {
        if (IsTerminal || State is SessionState.Stopping or SessionState.CollectingEvidence)
        {
            return false;
        }

        MoveTo(State is SessionState.Ready or SessionState.Running ? SessionState.Stopping : SessionState.Cancelled, now);
        return true;
    }

    public void MarkCollectingEvidence(DateTimeOffset now) => MoveTo(SessionState.CollectingEvidence, now);

    public void Complete(DateTimeOffset now) => MoveTo(SessionState.Completed, now);

    /// <summary>Moves to the failure state that fits the current stage.</summary>
    public void Fail(string reason, DateTimeOffset now)
    {
        var target = State switch
        {
            SessionState.Requested => SessionState.Cancelled,
            SessionState.Queued => SessionState.AllocationFailed,
            SessionState.Allocating or SessionState.Starting => SessionState.StartupFailed,
            _ => SessionState.ExecutionFailed,
        };
        MoveTo(target, now);
        FailureReason = Clip(reason);
    }

    public void TimeOut(DateTimeOffset now)
    {
        MoveTo(SessionState.TimedOut, now);
        FailureReason = $"Session exceeded its {TimeoutMinutes} minute limit.";
    }

    /// <summary>The node confirmed that nothing is left running for this session.</summary>
    public void ConfirmCleanup()
    {
        if (Cleanup == CleanupState.Pending && IsTerminal)
        {
            Cleanup = CleanupState.Done;
            Version++;
        }
    }

    private static string? ClipTestName(string? name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        return trimmed is { Length: > MaxTestNameLength } ? trimmed[..MaxTestNameLength] : trimmed;
    }

    private void MoveTo(SessionState next, DateTimeOffset now)
    {
        if (!CanTransitionTo(next))
        {
            throw new InvalidSessionTransitionException(State, next);
        }

        State = next;
        StateChangedAt = now;
        Version++;
        if (IsTerminal)
        {
            EndedAt = now;
            RuntimeSecret = null;
        }
    }

    private static string Clip(string value) => value.Length <= MaxFailureLength ? value : value[..MaxFailureLength];
}

public sealed class InvalidSessionTransitionException : InvalidOperationException
{
    public InvalidSessionTransitionException()
    {
    }

    public InvalidSessionTransitionException(string message)
        : base(message)
    {
    }

    public InvalidSessionTransitionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public InvalidSessionTransitionException(SessionState from, SessionState to)
        : base($"A session cannot move from {from} to {to}.")
    {
    }
}
