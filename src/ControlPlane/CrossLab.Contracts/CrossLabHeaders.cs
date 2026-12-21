namespace CrossLab.Contracts;

/// <summary>HTTP headers shared by the control plane and node agents.</summary>
public static class CrossLabHeaders
{
    /// <summary>Carries a pairing code, or the shared registration token, when a node registers.</summary>
    public const string RegistrationToken = "X-CrossLab-Registration-Token";

    /// <summary>Selects one of the caller's organizations. The default organization is used without it.</summary>
    public const string Organization = "X-CrossLab-Organization";

    /// <summary>Must be present, with any value, on changing requests that are authenticated by cookie.</summary>
    public const string Csrf = "X-CrossLab-Csrf";

    /// <summary>Specifies the kind of evidence file being uploaded (e.g. Video, PlaywrightTrace).</summary>
    public const string ArtifactKind = "X-CrossLab-Artifact-Kind";
}
