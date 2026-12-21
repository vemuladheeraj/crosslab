namespace CrossLab.Domain.Identity;

public sealed class Organization
{
    public const int MaxNameLength = 100;

    /// <summary>Holds everything created before CrossLab had accounts. The first registered user becomes its owner.</summary>
    public static readonly Guid DefaultId = new("00000000-0000-4000-8000-000000000001");

    private Organization() => Name = string.Empty;

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>Sessions of this organization that may hold node resources at once; null uses the server default.</summary>
    public int? MaxConcurrentSessions { get; private set; }

    /// <summary>Evidence older than this is deleted; null uses the server default.</summary>
    public int? RetentionDays { get; private set; }

    /// <summary>Sessions to keep started in advance, as <c>environment=count</c>. Empty by default.</summary>
    public List<string> WarmPool { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public static Organization Create(string name, DateTimeOffset now, Guid? id = null)
    {
        var organization = new Organization { Id = id ?? Guid.NewGuid(), CreatedAt = now };
        organization.Rename(name);
        return organization;
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Trim().Length, MaxNameLength);
        Name = name.Trim();
    }

    public void Configure(int? maxConcurrentSessions, int? retentionDays, IEnumerable<string> warmPool)
    {
        MaxConcurrentSessions = maxConcurrentSessions;
        RetentionDays = retentionDays;
        WarmPool = [.. warmPool];
    }
}

public sealed class OrganizationMember
{
    private OrganizationMember()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid UserId { get; private set; }

    public OrganizationRole Role { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    public static OrganizationMember Create(Guid organizationId, Guid userId, OrganizationRole role, DateTimeOffset now) =>
        new() { OrganizationId = organizationId, UserId = userId, Role = role, JoinedAt = now };

    public void ChangeRole(OrganizationRole role) => Role = role;
}

/// <summary>An offer to join an organization, bound to one email address and usable once.</summary>
public sealed class Invitation
{
    private Invitation()
    {
        Email = string.Empty;
        TokenHash = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Email { get; private set; }

    public OrganizationRole Role { get; private set; }

    public List<Guid> ProjectIds { get; private set; } = [];

    public string TokenHash { get; private set; }

    public Guid InvitedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static Invitation Create(
        Guid organizationId, string email, OrganizationRole role, IEnumerable<Guid> projectIds,
        string tokenHash, Guid invitedBy, TimeSpan lifetime, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            Email = User.NormalizeEmail(email),
            Role = role,
            ProjectIds = [.. projectIds.Distinct()],
            TokenHash = tokenHash,
            InvitedBy = invitedBy,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };

    public bool IsPending(DateTimeOffset now) => AcceptedAt is null && RevokedAt is null && now < ExpiresAt;

    public void Accept(DateTimeOffset now) => AcceptedAt = now;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

public sealed class Project
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;

    public static readonly Guid DefaultId = new("00000000-0000-4000-8000-000000000002");

    private Project() => Name = string.Empty;

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public int? MaxConcurrentSessions { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Archived projects keep their history but accept no new sessions or runs.</summary>
    public DateTimeOffset? ArchivedAt { get; private set; }

    public static Project Create(
        Guid organizationId, string name, string? description, int? maxConcurrentSessions, DateTimeOffset now)
    {
        var project = new Project { Id = Guid.NewGuid(), OrganizationId = organizationId, CreatedAt = now };
        project.Update(name, description, maxConcurrentSessions);
        return project;
    }

    public void Update(string name, string? description, int? maxConcurrentSessions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Trim().Length, MaxNameLength);
        Name = name.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        MaxConcurrentSessions = maxConcurrentSessions;
    }

    public void SetArchived(bool archived, DateTimeOffset now) => ArchivedAt = archived ? ArchivedAt ?? now : null;
}

public sealed class ProjectMember
{
    private ProjectMember()
    {
    }

    public Guid ProjectId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public static ProjectMember Create(Guid organizationId, Guid projectId, Guid userId) =>
        new() { OrganizationId = organizationId, ProjectId = projectId, UserId = userId };
}
