namespace CrossLab.Domain.Sessions;

/// <summary>Lifecycle of a browser session. Allowed moves are defined in <see cref="BrowserSession"/>.</summary>
public enum SessionState
{
    Requested,
    Queued,
    Allocating,
    Starting,
    Ready,
    Running,
    Stopping,
    CollectingEvidence,
    Completed,
    AllocationFailed,
    StartupFailed,
    ExecutionFailed,
    TimedOut,
    Cancelled,
}

public enum SessionMode
{
    Manual,
    Automated,
}

public enum SessionEngine
{
    Selenium,
    Playwright,

    /// <summary>A managed Android emulator rather than a browser.</summary>
    Android,
}

/// <summary>Whether a runtime container may still exist for the session.</summary>
public enum CleanupState
{
    /// <summary>No node was ever asked to create anything.</summary>
    NotRequired,

    /// <summary>A node may hold a container; it has not yet confirmed removal.</summary>
    Pending,

    Done,
}
