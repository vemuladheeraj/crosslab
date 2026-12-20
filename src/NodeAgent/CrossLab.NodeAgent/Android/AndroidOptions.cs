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

    /// <summary>How often the agent refreshes Android host capabilities in the background.</summary>
    [Range(15, 3600)]
    public int RefreshIntervalSeconds { get; set; } = 60;
}
