using System.ComponentModel.DataAnnotations;

namespace CrossLab.NodeAgent;

public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Base URL of the CrossLab control plane API, e.g. http://localhost:5080/.</summary>
    [Required]
    public Uri? ControlPlaneUrl { get; set; }

    /// <summary>
    /// A pairing code from the dashboard, or the shared token of the control plane (<c>Nodes:RegistrationToken</c>).
    /// Needed only to join: afterwards the node has its own secret and this may be removed.
    /// </summary>
    public string RegistrationToken { get; set; } = string.Empty;

    /// <summary>Display name of this node. Defaults to the machine name.</summary>
    public string? NodeName { get; set; }

    /// <summary>
    /// Where the agent stores its node id and secret. Defaults to
    /// %LOCALAPPDATA%\CrossLab\agent on Windows and ~/.local/share/crosslab/agent elsewhere.
    /// </summary>
    public string? StateDirectory { get; set; }

    /// <summary>Extra capability tags to advertise, in addition to auto-detected ones.</summary>
    public List<string> Capabilities { get; set; } = [];

    [Range(1, 300)]
    public int MaxRetryDelaySeconds { get; set; } = 60;
}
