namespace CrossLab.Domain.Identity;

/// <summary>
/// A credential for automation. It acts for the member who created it and can never do more than that
/// member currently can: lowering their role or removing them also limits the key.
/// </summary>
public sealed class ApiKey
{
    public const int MaxNameLength = 100;

    private ApiKey()
    {
        Name = string.Empty;
        Prefix = string.Empty;
        SecretHash = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>Limits the key to one project; null follows the creator's project access.</summary>
    public Guid? ProjectId { get; private set; }

    public Guid CreatedBy { get; private set; }

    public string Name { get; private set; }

    /// <summary>Public part of the key, used to look it up and to recognise it in lists.</summary>
    public string Prefix { get; private set; }

    public string SecretHash { get; private set; }

    public List<string> Scopes { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static ApiKey Create(
        Guid organizationId, Guid? projectId, Guid createdBy, string name, string prefix, string secretHash,
        IEnumerable<string> scopes, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Trim().Length, MaxNameLength);
        return new ApiKey
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ProjectId = projectId,
            CreatedBy = createdBy,
            Name = name.Trim(),
            Prefix = prefix,
            SecretHash = secretHash,
            Scopes = [.. scopes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || now < ExpiresAt);

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

/// <summary>Who did what, when. Append-only; never contains secrets.</summary>
public sealed class AuditEvent
{
    public const int MaxDetailLength = 500;

    private AuditEvent()
    {
        ActorName = string.Empty;
        Action = string.Empty;
    }

    public Guid Id { get; private set; }

    /// <summary>Null for events that concern the installation rather than one organization.</summary>
    public Guid? OrganizationId { get; private set; }

    public DateTimeOffset At { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public Guid? ApiKeyId { get; private set; }

    /// <summary>Kept as text so that the trail stays readable after an account is gone.</summary>
    public string ActorName { get; private set; }

    /// <summary>For example <c>session.create</c> or <c>member.remove</c>.</summary>
    public string Action { get; private set; }

    public string? TargetType { get; private set; }

    public string? TargetId { get; private set; }

    public string? Detail { get; private set; }

    public string? IpAddress { get; private set; }

    public static AuditEvent Create(
        Guid? organizationId, DateTimeOffset at, Guid? actorUserId, Guid? apiKeyId, string actorName, string action,
        string? targetType, string? targetId, string? detail, string? ipAddress) => new()
        {
            Id = Guid.CreateVersion7(at),
            OrganizationId = organizationId,
            At = at,
            ActorUserId = actorUserId,
            ApiKeyId = apiKeyId,
            ActorName = actorName,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Detail = detail is { Length: > MaxDetailLength } ? detail[..MaxDetailLength] : detail,
            IpAddress = ipAddress,
        };
}
