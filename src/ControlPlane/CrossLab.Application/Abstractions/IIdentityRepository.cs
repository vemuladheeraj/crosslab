using CrossLab.Domain.Identity;

namespace CrossLab.Application.Abstractions;

/// <summary>
/// Accounts and their sign-ins. These are not tenant data and are not filtered by organization, so callers
/// must only return what the actor is entitled to.
/// </summary>
public interface IUserRepository
{
    Task<bool> AnyAsync(CancellationToken cancellationToken);

    Task<User?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);

    Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken);

    void Add(User user);

    Task<AuthSession?> FindSessionByAccessHashAsync(string hash, CancellationToken cancellationToken);

    /// <summary>Matches the current refresh token or the one used just before it.</summary>
    Task<AuthSession?> FindSessionByRefreshHashAsync(string hash, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthSession>> ListSessionsAsync(Guid userId, CancellationToken cancellationToken);

    void Add(AuthSession session);

    Task<PasswordReset?> FindResetAsync(string hash, CancellationToken cancellationToken);

    Task<IReadOnlyList<PasswordReset>> ListResetsAsync(Guid userId, CancellationToken cancellationToken);

    void Add(PasswordReset reset);

    /// <summary>Removes sign-ins and reset links that ended before <paramref name="cutoff"/>.</summary>
    Task<int> PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    /// <exception cref="ConcurrencyConflictException">Another request changed the same record first.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Organizations and everything that decides who belongs to them.</summary>
public interface IOrganizationRepository
{
    Task<Organization?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Organization>> ListAsync(CancellationToken cancellationToken);

    void Add(Organization organization);

    Task<OrganizationMember?> FindMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<(OrganizationMember Member, User User)>> ListMembersAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<(OrganizationMember Member, Organization Organization)>> ListForUserAsync(Guid userId, CancellationToken cancellationToken);

    void Add(OrganizationMember member);

    void Remove(OrganizationMember member);

    /// <summary>Looked up by its secret, before the invited person belongs to the organization.</summary>
    Task<Invitation?> FindInvitationByHashAsync(string hash, CancellationToken cancellationToken);

    Task<Invitation?> FindInvitationAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Invitation>> ListInvitationsAsync(CancellationToken cancellationToken);

    void Add(Invitation invitation);

    Task<Project?> FindProjectAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken cancellationToken);

    void Add(Project project);

    Task<IReadOnlyList<Guid>> ListProjectIdsForUserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProjectMember>> ListProjectMembersAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ProjectMember member);

    void Remove(ProjectMember member);

    /// <summary>Looked up by its public prefix while authenticating, before an organization is known.</summary>
    Task<ApiKey?> FindApiKeyByPrefixAsync(string prefix, CancellationToken cancellationToken);

    Task<ApiKey?> FindApiKeyAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken cancellationToken);

    void Add(ApiKey key);

    Task TouchApiKeyAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);
}

public interface IAuditRepository
{
    void Add(AuditEvent auditEvent);

    /// <summary>Newest first, for the current organization.</summary>
    Task<IReadOnlyList<AuditEvent>> ListAsync(string? action, DateTimeOffset? before, int limit, CancellationToken cancellationToken);

    Task<int> PurgeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

/// <summary>An established, salted and deliberately slow password hash.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <param name="needsRehash">The stored hash uses outdated parameters and should be replaced.</param>
    bool Verify(string hash, string password, out bool needsRehash);
}

/// <summary>Delivers invitation and reset links. Not configured by default; links can then be passed on by hand.</summary>
public interface IMailSender
{
    bool IsConfigured { get; }

    /// <summary>
    /// Returns at once and delivers in the background, so a response time cannot reveal whether a message was sent.
    /// </summary>
    void Queue(string recipient, string subject, string body);
}
