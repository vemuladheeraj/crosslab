using System.ComponentModel.DataAnnotations;

namespace CrossLab.Application.Nodes;

public sealed class NodeOptions
{
    public const string SectionName = "Nodes";

    /// <summary>
    /// Shared secret a node agent must present to register. Set it via configuration
    /// (environment variable <c>Nodes__RegistrationToken</c> or user secrets); never commit a real value.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [MinLength(16)]
    public string RegistrationToken { get; set; } = string.Empty;

    [Range(5, 300)]
    public int HeartbeatIntervalSeconds { get; set; } = 15;

    /// <summary>A node with no heartbeat for this long is marked offline.</summary>
    [Range(10, 3600)]
    public int OfflineAfterSeconds { get; set; } = 60;
}
