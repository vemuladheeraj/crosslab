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

    private static readonly Dictionary<SessionState, SessionState[]> Transitions = new()
    {
        [SessionState.Requested] = [SessionState.Queued, SessionState.Cancelled],
        [SessionState.Queued] = [SessionState.Allocating, SessionState.AllocationFailed, SessionState.Cancelled, SessionState.TimedOut],
        [SessionState.Allocating] = [SessionState.Starting, SessionState.AllocationFailed, SessionState.StartupFailed, SessionState.Cancelled, SessionState.TimedOut],
        [SessionState.Starting] = [SessionState.Ready, SessionState.StartupFailed, SessionState.Cancelled, SessionState.TimedOut],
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

    public string EnvironmentId { get; private set; }

    public string Browser { get; private set; }

    public string BrowserVersion { get; private set; }

    public string Image { get; private set; }

    public SessionMode Mode { get; private set; }

    public SessionEngine Engine { get; private set; }

    public bool RecordVideo { get; private set; }

    public Guid? TestRunId { get; private set; }

    public string? TestName { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public SessionState State { get; private set; }

    public CleanupState Cleanup { get; private set; }

    public Guid? NodeId { get; private set; }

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

        var trimmedTestName = string.IsNullOrWhiteSpace(testName) ? null : testName.Trim();
        if (trimmedTestName is { Length: > MaxTestNameLength })
        {
            trimmedTestName = trimmedTestName[..MaxTestNameLength];
        }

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
            TestName = trimmedTestName,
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
