using System.ComponentModel.DataAnnotations;

namespace CrossLab.NodeAgent.Android;

public sealed class AndroidOptions
{
    public const string SectionName = "Agent:Android";

    /// <summary>When false, Android host discovery is skipped and no Android capability tags are reported.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Optional explicit Android SDK root path. Never guessed when absent; standard env vars are checked first.</summary>
    public string? SdkRoot { get; set; }

    /// <summary>Timeout applied individually to each CLI or TCP discovery probe.</summary>
    [Range(1, 60)]
    public int ProbeTimeoutSeconds { get; set; } = 10;

    /// <summary>Timeout for one <c>avdmanager create avd</c> run.</summary>
    [Range(10, 600)]
    public int AvdCreateTimeoutSeconds { get; set; } = 120;

    /// <summary>Maximum time allowed for an emulator launch operation to start and stabilize.</summary>
    [Range(5, 600)]
    public int EmulatorStartupTimeoutSeconds { get; set; } = 60;

    /// <summary>Brief post-launch window to detect immediate startup failures (not OS boot readiness).</summary>
    [Range(0, 10000)]
    public int EmulatorStartupStabilityMs { get; set; } = 1500;

    /// <summary>Grace period when terminating a CrossLab-launched emulator process.</summary>
    [Range(1, 60)]
    public int EmulatorStopGraceSeconds { get; set; } = 10;

    /// <summary>Maximum stdout/stderr lines retained per emulator instance for diagnostics.</summary>
    [Range(20, 2000)]
    public int EmulatorLogMaxLines { get; set; } = 200;

    /// <summary>How often the agent refreshes Android host capabilities in the background.</summary>
    [Range(15, 3600)]
    public int RefreshIntervalSeconds { get; set; } = 60;
}
