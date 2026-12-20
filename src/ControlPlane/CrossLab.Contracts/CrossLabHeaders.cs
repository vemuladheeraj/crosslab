namespace CrossLab.Contracts;

/// <summary>HTTP headers shared by the control plane and node agents.</summary>
public static class CrossLabHeaders
{
    /// <summary>Carries the shared registration token when a node registers.</summary>
    public const string RegistrationToken = "X-CrossLab-Registration-Token";

    /// <summary>Specifies the kind of evidence file being uploaded (e.g. Video, PlaywrightTrace).</summary>
    public const string ArtifactKind = "X-CrossLab-Artifact-Kind";
}
