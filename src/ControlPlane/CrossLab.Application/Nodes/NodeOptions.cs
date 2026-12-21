using System.ComponentModel.DataAnnotations;

namespace CrossLab.Application.Nodes;

public sealed class NodeOptions
{
    public const string SectionName = "Nodes";

    /// <summary>
    /// Shared secret that lets any agent join the default organization. Optional: leave it empty to allow only
    /// single-use pairing codes. Set it via configuration (environment variable <c>Nodes__RegistrationToken</c>
    /// or user secrets); never commit a real value.
    /// </summary>
    public string RegistrationToken { get; set; } = string.Empty;

    /// <summary>
    /// Refuses to send session traffic to a node over plain HTTP. Such a node stays visible but gets no work.
    /// </summary>
    public bool RequireTls { get; set; }

    [Range(1, 1440)]
    public int PairingCodeMinutes { get; set; } = 30;

    /// <summary>A node is asked to replace its secret when it is this old.</summary>
    [Range(1, 3650)]
    public int SecretRotationDays { get; set; } = 30;

    [Range(5, 300)]
    public int HeartbeatIntervalSeconds { get; set; } = 15;

    /// <summary>A node with no heartbeat for this long is marked offline.</summary>
    [Range(10, 3600)]
    public int OfflineAfterSeconds { get; set; } = 60;
}
