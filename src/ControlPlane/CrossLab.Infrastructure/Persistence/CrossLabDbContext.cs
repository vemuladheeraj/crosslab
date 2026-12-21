using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Reservations;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CrossLab.Infrastructure.Persistence;

/// <summary>
/// Every entity that belongs to an organization has a query filter built from the <see cref="AccessContext"/>
/// of the current scope. A query that forgets to check the tenant therefore returns nothing foreign, and a
/// scope without an identity sees nothing at all. Users, memberships and sign-ins are not filtered because
/// they are needed to establish the identity; their repositories take the organization explicitly.
/// </summary>
public sealed class CrossLabDbContext(DbContextOptions<CrossLabDbContext> options, AccessContext access) : DbContext(options)
{
    public DbSet<ExecutionNode> Nodes => Set<ExecutionNode>();

    public DbSet<NodePairingCode> PairingCodes => Set<NodePairingCode>();

    public DbSet<BrowserSession> Sessions => Set<BrowserSession>();

    public DbSet<SessionEvent> SessionEvents => Set<SessionEvent>();

    public DbSet<SessionArtifact> SessionArtifacts => Set<SessionArtifact>();

    public DbSet<TestRun> TestRuns => Set<TestRun>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<User> Users => Set<User>();

    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();

    public DbSet<PasswordReset> PasswordResets => Set<PasswordReset>();

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<OrganizationMember> Members => Set<OrganizationMember>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    // EF Core reads these from the current instance for every query.
    private bool IsSystem => access.IsSystem;

    private Guid? CurrentOrganization => access.OrganizationId;

    private bool AllProjects => access.AllProjects;

    private List<Guid> VisibleProjects => [.. access.ProjectIds];

    /// <exception cref="ConcurrencyConflictException">Somebody else changed or created the same record first.</exception>
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The record was changed by another request.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConcurrencyConflictException("The record was created by another request.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrossLabDbContext).Assembly);

        modelBuilder.Entity<ExecutionNode>().HasQueryFilter(n => IsSystem || n.OrganizationId == CurrentOrganization);
        modelBuilder.Entity<NodePairingCode>().HasQueryFilter(c => IsSystem || c.OrganizationId == CurrentOrganization);
        modelBuilder.Entity<Invitation>().HasQueryFilter(i => IsSystem || i.OrganizationId == CurrentOrganization);
        modelBuilder.Entity<ApiKey>().HasQueryFilter(k => IsSystem || k.OrganizationId == CurrentOrganization);
        modelBuilder.Entity<AuditEvent>().HasQueryFilter(e => IsSystem || e.OrganizationId == CurrentOrganization);
        modelBuilder.Entity<ProjectMember>().HasQueryFilter(m => IsSystem || m.OrganizationId == CurrentOrganization);

        modelBuilder.Entity<Project>().HasQueryFilter(p =>
            IsSystem || (p.OrganizationId == CurrentOrganization && (AllProjects || VisibleProjects.Contains(p.Id))));
        modelBuilder.Entity<TestRun>().HasQueryFilter(r =>
            IsSystem || (r.OrganizationId == CurrentOrganization && (AllProjects || VisibleProjects.Contains(r.ProjectId))));
        modelBuilder.Entity<Reservation>().HasQueryFilter(r =>
            IsSystem || (r.OrganizationId == CurrentOrganization && (AllProjects || VisibleProjects.Contains(r.ProjectId))));
        modelBuilder.Entity<BrowserSession>().HasQueryFilter(s =>
            IsSystem || (s.OrganizationId == CurrentOrganization
                && (AllProjects || (s.ProjectId != null && VisibleProjects.Contains(s.ProjectId.Value)))));

        // Events and evidence are visible exactly when their session is.
        modelBuilder.Entity<SessionEvent>().HasQueryFilter(e => IsSystem || Sessions.Any(s => s.Id == e.SessionId));
        modelBuilder.Entity<SessionArtifact>().HasQueryFilter(a => IsSystem || Sessions.Any(s => s.Id == a.SessionId));
    }
}
