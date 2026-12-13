namespace CrossLab.NodeAgent.State;

/// <summary>The registered identity, set by the heartbeat loop and used by the session sync loop.</summary>
public sealed class AgentIdentity
{
    private volatile AgentState? _current;

    public AgentState? Current
    {
        get => _current;
        set => _current = value;
    }
}
