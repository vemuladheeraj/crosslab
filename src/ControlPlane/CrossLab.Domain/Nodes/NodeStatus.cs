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
}
