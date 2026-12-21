namespace CrossLab.Domain.Nodes;

/// <summary>Lifecycle state of an execution node as seen by the control plane.</summary>
public enum NodeStatus
{
    /// <summary>The node is sending heartbeats and can accept work.</summary>
    Online = 0,

    /// <summary>The node missed its heartbeat window.</summary>
    Offline = 1,

    /// <summary>The node is online but must not receive new sessions.</summary>
    Draining = 2,

    /// <summary>An operator took the node out of service; its sessions are stopped.</summary>
    Maintenance = 3,

    /// <summary>The node's identity was withdrawn. It can only return through a new pairing code.</summary>
    Revoked = 4,
}

/// <summary>
/// What an operator asked of a node. Kept apart from liveness so that a drained node which goes offline
/// does not come back accepting work.
/// </summary>
public enum NodeHold
{
    None = 0,
    Draining = 1,
    Maintenance = 2,
}
