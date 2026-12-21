namespace CrossLab.Api.Access;

internal enum AccessKind
{
    /// <summary>Anybody. Credentials are not even looked at.</summary>
    Public,

    /// <summary>
    /// The endpoint authenticates its caller itself, by a node secret, a session token or a signed ticket, and
    /// runs in the system scope. It must never return data the presented secret does not stand for.
    /// </summary>
    OwnSecret,

    /// <summary>A person or an API key.</summary>
    SignedIn,

    /// <summary>A person. API keys are refused, so a leaked key cannot change an account or an organization.</summary>
    Person,

    /// <summary>The operator of the installation.</summary>
    PlatformAdmin,

    /// <summary>An actor whose role, or key scope, includes a permission in the selected organization.</summary>
    Permission,
}

/// <summary>Endpoint metadata read by <see cref="AccessMiddleware"/>. An endpoint without a rule is refused.</summary>
internal sealed record AccessRule(AccessKind Kind, string? Permission = null);

internal static class AccessRuleExtensions
{
    public static T Allow<T>(this T builder, AccessKind kind)
        where T : IEndpointConventionBuilder =>
        builder.WithMetadata(new AccessRule(kind));

    public static T Require<T>(this T builder, string permission)
        where T : IEndpointConventionBuilder =>
        builder.WithMetadata(new AccessRule(AccessKind.Permission, permission));
}
