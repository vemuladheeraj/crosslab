namespace CrossLab.Contracts;

/// <summary>HTTP headers shared by the control plane and node agents.</summary>
public static class CrossLabHeaders
{
    /// <summary>Carries the shared registration token when a node registers.</summary>
    public const string RegistrationToken = "X-CrossLab-Registration-Token";
}
