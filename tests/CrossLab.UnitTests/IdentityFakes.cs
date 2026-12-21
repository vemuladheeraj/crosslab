using CrossLab.Application.Abstractions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Reservations;

namespace CrossLab.UnitTests;

internal sealed class FakeAuditRepository : IAuditRepository
{
    public List<AuditEvent> Events { get; } = [];

    public void Add(AuditEvent auditEvent) => Events.Add(auditEvent);

    public Task<IReadOnlyList<AuditEvent>> ListAsync(string? action, DateTimeOffset? before, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AuditEvent>>(Events);

    public Task<int> PurgeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) => Task.FromResult(Events.RemoveAll(e => e.At < cutoff));
}

internal sealed class FakeReservationRepository : IReservationRepository
{
    public List<Reservation> Items { get; } = [];

    public Task<IReadOnlyList<Reservation>> ListAsync(DateTimeOffset endsAfter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Reservation>>(Items.Where(r => r.EndsAt > endsAfter).ToList());

    public Task<IReadOnlyList<Reservation>> ListForNodeAsync(Guid nodeId, DateTimeOffset endsAfter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Reservation>>(Items.Where(r => r.NodeId == nodeId && r.EndsAt > endsAfter).ToList());

    public Task<Reservation?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.FirstOrDefault(r => r.Id == id));

    public void Add(Reservation reservation) => Items.Add(reservation);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Only what the scheduler needs. Identity services are tested through the API with real repositories.</summary>
internal sealed class FakeOrganizationRepository : IOrganizationRepository
{
    public List<Organization> Organizations { get; } = [];

    public List<Project> Projects { get; } = [];

    public Task<Organization?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Organizations.FirstOrDefault(o => o.Id == id));

    public Task<IReadOnlyList<Organization>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Organization>>(Organizations);

    public void Add(Organization organization) => Organizations.Add(organization);

    public Task<Project?> FindProjectAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Projects.FirstOrDefault(p => p.Id == id));

    public Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Project>>(Projects);

    public void Add(Project project) => Projects.Add(project);

    public Task<OrganizationMember?> FindMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<(OrganizationMember Member, User User)>> ListMembersAsync(Guid organizationId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<(OrganizationMember Member, Organization Organization)>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(OrganizationMember member) => throw new NotSupportedException();

    public void Remove(OrganizationMember member) => throw new NotSupportedException();

    public Task<Invitation?> FindInvitationByHashAsync(string hash, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Invitation?> FindInvitationAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<Invitation>> ListInvitationsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(Invitation invitation) => throw new NotSupportedException();

    public Task<IReadOnlyList<Guid>> ListProjectIdsForUserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ProjectMember>> ListProjectMembersAsync(Guid organizationId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(ProjectMember member) => throw new NotSupportedException();

    public void Remove(ProjectMember member) => throw new NotSupportedException();

    public Task<ApiKey?> FindApiKeyByPrefixAsync(string prefix, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ApiKey?> FindApiKeyAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(ApiKey key) => throw new NotSupportedException();

    public Task TouchApiKeyAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
}
