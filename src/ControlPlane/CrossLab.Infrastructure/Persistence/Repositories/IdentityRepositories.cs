using CrossLab.Application.Abstractions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Reservations;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence.Repositories;

internal sealed class UserRepository(CrossLabDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken cancellationToken) => db.Users.AnyAsync(cancellationToken);

    public async Task<User?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Users.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(User user) => db.Users.Add(user);

    public Task<AuthSession?> FindSessionByAccessHashAsync(string hash, CancellationToken cancellationToken) =>
        db.AuthSessions.FirstOrDefaultAsync(s => s.AccessTokenHash == hash, cancellationToken);

    public Task<AuthSession?> FindSessionByRefreshHashAsync(string hash, CancellationToken cancellationToken) =>
        db.AuthSessions.FirstOrDefaultAsync(
            s => s.RefreshTokenHash == hash || s.PreviousRefreshTokenHash == hash, cancellationToken);

    public async Task<IReadOnlyList<AuthSession>> ListSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.AuthSessions.Where(s => s.UserId == userId && s.RevokedAt == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(AuthSession session) => db.AuthSessions.Add(session);

    public Task<PasswordReset?> FindResetAsync(string hash, CancellationToken cancellationToken) =>
        db.PasswordResets.FirstOrDefaultAsync(r => r.TokenHash == hash, cancellationToken);

    public async Task<IReadOnlyList<PasswordReset>> ListResetsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.PasswordResets.Where(r => r.UserId == userId && r.UsedAt == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(PasswordReset reset) => db.PasswordResets.Add(reset);

    public async Task<int> PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var sessions = await db.AuthSessions
            .Where(s => s.RevokedAt < cutoff || s.RefreshExpiresAt < cutoff || s.AbsoluteExpiresAt < cutoff)
            .OrderBy(s => s.Id).Take(1000).ToListAsync(cancellationToken).ConfigureAwait(false);
        var resets = await db.PasswordResets.Where(r => r.ExpiresAt < cutoff)
            .OrderBy(r => r.Id).Take(1000).ToListAsync(cancellationToken).ConfigureAwait(false);
        var codes = await db.PairingCodes.Where(c => c.ExpiresAt < cutoff)
            .OrderBy(c => c.Id).Take(1000).ToListAsync(cancellationToken).ConfigureAwait(false);
        db.RemoveRange(sessions);
        db.RemoveRange(resets);
        db.RemoveRange(codes);
        await db.SaveAsync(cancellationToken).ConfigureAwait(false);
        return sessions.Count + resets.Count + codes.Count;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);
}

internal sealed class OrganizationRepository(CrossLabDbContext db) : IOrganizationRepository
{
    public async Task<Organization?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Organizations.FindAsync([id], cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Organization>> ListAsync(CancellationToken cancellationToken) =>
        await db.Organizations.AsNoTracking().OrderBy(o => o.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Organization organization) => db.Organizations.Add(organization);

    public Task<OrganizationMember?> FindMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        db.Members.FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<(OrganizationMember Member, User User)>> ListMembersAsync(
        Guid organizationId, CancellationToken cancellationToken)
    {
        var rows = await db.Members.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId)
            .Join(db.Users.AsNoTracking(), m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .OrderBy(r => r.u.Email)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => (r.m, r.u)).ToList();
    }

    public async Task<IReadOnlyList<(OrganizationMember Member, Organization Organization)>> ListForUserAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        var rows = await db.Members.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Join(db.Organizations.AsNoTracking(), m => m.OrganizationId, o => o.Id, (m, o) => new { m, o })
            .OrderBy(r => r.o.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => (r.m, r.o)).ToList();
    }

    public void Add(OrganizationMember member) => db.Members.Add(member);

    public void Remove(OrganizationMember member) => db.Members.Remove(member);

    public Task<Invitation?> FindInvitationByHashAsync(string hash, CancellationToken cancellationToken) =>
        db.Invitations.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.TokenHash == hash, cancellationToken);

    public Task<Invitation?> FindInvitationAsync(Guid id, CancellationToken cancellationToken) =>
        db.Invitations.FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Invitation>> ListInvitationsAsync(CancellationToken cancellationToken) =>
        await db.Invitations.OrderByDescending(i => i.CreatedAt).Take(500).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Invitation invitation) => db.Invitations.Add(invitation);

    public Task<Project?> FindProjectAsync(Guid id, CancellationToken cancellationToken) =>
        db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken cancellationToken) =>
        await db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(Project project) => db.Projects.Add(project);

    public async Task<IReadOnlyList<Guid>> ListProjectIdsForUserAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        // Runs while the access context is being built, so the tenant filter cannot apply yet.
        await db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId)
            .Select(m => m.ProjectId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<ProjectMember>> ListProjectMembersAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.ProjectMembers.Where(m => m.OrganizationId == organizationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(ProjectMember member) => db.ProjectMembers.Add(member);

    public void Remove(ProjectMember member) => db.ProjectMembers.Remove(member);

    public Task<ApiKey?> FindApiKeyByPrefixAsync(string prefix, CancellationToken cancellationToken) =>
        db.ApiKeys.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(k => k.Prefix == prefix, cancellationToken);

    public Task<ApiKey?> FindApiKeyAsync(Guid id, CancellationToken cancellationToken) =>
        db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ApiKey>> ListApiKeysAsync(CancellationToken cancellationToken) =>
        await db.ApiKeys.OrderByDescending(k => k.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

    public void Add(ApiKey key) => db.ApiKeys.Add(key);

    public async Task TouchApiKeyAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.ApiKeys.IgnoreQueryFilters().Where(k => k.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now), cancellationToken).ConfigureAwait(false);
        }
    }
}

internal sealed class AuditRepository(CrossLabDbContext db) : IAuditRepository
{
    public void Add(AuditEvent auditEvent) => db.AuditEvents.Add(auditEvent);

    public async Task<IReadOnlyList<AuditEvent>> ListAsync(
        string? action, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        var query = db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(action))
        {
            // "member" matches every action on members.
            query = query.Where(e => e.Action == action || e.Action.StartsWith(action + "."));
        }

        if (before is { } cutoff)
        {
            query = query.Where(e => e.At < cutoff);
        }

        return await query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> PurgeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var old = await db.AuditEvents.Where(e => e.At < cutoff).OrderBy(e => e.At).Take(1000).ToListAsync(cancellationToken).ConfigureAwait(false);
        db.RemoveRange(old);
        await db.SaveAsync(cancellationToken).ConfigureAwait(false);
        return old.Count;
    }
}

internal sealed class ReservationRepository(CrossLabDbContext db) : IReservationRepository
{
    public async Task<IReadOnlyList<Reservation>> ListAsync(DateTimeOffset endsAfter, CancellationToken cancellationToken) =>
        await db.Reservations.AsNoTracking()
            .Where(r => r.EndsAt > endsAfter)
            .OrderBy(r => r.StartsAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Reservation>> ListForNodeAsync(
        Guid nodeId, DateTimeOffset endsAfter, CancellationToken cancellationToken) =>
        await db.Reservations.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.NodeId == nodeId && r.EndsAt > endsAfter && r.CancelledAt == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<Reservation?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Reservations.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public void Add(Reservation reservation) => db.Reservations.Add(reservation);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);
}
