using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Reservations;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CrossLab.Infrastructure.Persistence.Configurations;

internal static class ColumnSizes
{
    public const int Hash = 128;
    public const int PasswordHash = 256;
    public const int IpAddress = 64;
}

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(u => u.Email).HasColumnName("email").HasMaxLength(User.MaxEmailLength).IsRequired();
        builder.HasIndex(u => u.Email).IsUnique();
        builder.Property(u => u.DisplayName).HasColumnName("display_name").HasMaxLength(User.MaxNameLength).IsRequired();
        builder.Property(u => u.PasswordHash).HasColumnName("password_hash").HasMaxLength(ColumnSizes.PasswordHash).IsRequired();
        builder.Property(u => u.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(u => u.IsPlatformAdmin).HasColumnName("is_platform_admin");
        builder.Property(u => u.DefaultOrganizationId).HasColumnName("default_organization_id");
        builder.Property(u => u.FailedLogins).HasColumnName("failed_logins");
        builder.Property(u => u.LockedUntil).HasColumnName("locked_until");
        builder.Property(u => u.CreatedAt).HasColumnName("created_at");
        builder.Property(u => u.LastLoginAt).HasColumnName("last_login_at");
        builder.HasOne<Organization>().WithMany().HasForeignKey(u => u.DefaultOrganizationId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
{
    public void Configure(EntityTypeBuilder<AuthSession> builder)
    {
        builder.ToTable("auth_sessions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.UserId).HasColumnName("user_id");
        builder.Property(s => s.AccessTokenHash).HasColumnName("access_token_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.HasIndex(s => s.AccessTokenHash).IsUnique();
        builder.Property(s => s.AccessExpiresAt).HasColumnName("access_expires_at");
        builder.Property(s => s.RefreshTokenHash).HasColumnName("refresh_token_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.HasIndex(s => s.RefreshTokenHash).IsUnique();
        builder.Property(s => s.PreviousRefreshTokenHash).HasColumnName("previous_refresh_token_hash").HasMaxLength(ColumnSizes.Hash);
        builder.HasIndex(s => s.PreviousRefreshTokenHash);
        builder.Property(s => s.RefreshedAt).HasColumnName("refreshed_at");
        builder.Property(s => s.RefreshExpiresAt).HasColumnName("refresh_expires_at");
        builder.Property(s => s.AbsoluteExpiresAt).HasColumnName("absolute_expires_at");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.RevokedAt).HasColumnName("revoked_at");
        builder.Property(s => s.Client).HasColumnName("client").HasMaxLength(AuthSession.MaxClientLength);
        builder.Property(s => s.IpAddress).HasColumnName("ip_address").HasMaxLength(ColumnSizes.IpAddress);
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(s => s.UserId);
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PasswordResetConfiguration : IEntityTypeConfiguration<PasswordReset>
{
    public void Configure(EntityTypeBuilder<PasswordReset> builder)
    {
        builder.ToTable("password_resets");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.UserId).HasColumnName("user_id");
        builder.Property(r => r.TokenHash).HasColumnName("token_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.HasIndex(r => r.TokenHash).IsUnique();
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at");
        builder.Property(r => r.UsedAt).HasColumnName("used_at");
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(o => o.Name).HasColumnName("name").HasMaxLength(Organization.MaxNameLength).IsRequired();
        builder.Property(o => o.MaxConcurrentSessions).HasColumnName("max_concurrent_sessions");
        builder.Property(o => o.RetentionDays).HasColumnName("retention_days");
        builder.Property(o => o.WarmPool).HasColumnName("warm_pool");
        builder.Property(o => o.CreatedAt).HasColumnName("created_at");

        // Everything that existed before organizations did belongs here. The first account becomes its owner.
        builder.HasData(new
        {
            Id = Organization.DefaultId,
            Name = "Default",
            WarmPool = new List<string>(),
            CreatedAt = DateTimeOffset.UnixEpoch,
        });
    }
}

internal sealed class OrganizationMemberConfiguration : IEntityTypeConfiguration<OrganizationMember>
{
    public void Configure(EntityTypeBuilder<OrganizationMember> builder)
    {
        builder.ToTable("organization_members");
        builder.HasKey(m => new { m.OrganizationId, m.UserId });
        builder.Property(m => m.OrganizationId).HasColumnName("organization_id");
        builder.Property(m => m.UserId).HasColumnName("user_id");
        builder.Property(m => m.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(16);
        builder.Property(m => m.JoinedAt).HasColumnName("joined_at");
        builder.HasIndex(m => m.UserId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.OrganizationId).HasColumnName("organization_id");
        builder.Property(i => i.Email).HasColumnName("email").HasMaxLength(User.MaxEmailLength).IsRequired();
        builder.Property(i => i.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(16);
        builder.Property(i => i.ProjectIds).HasColumnName("project_ids");
        builder.Property(i => i.TokenHash).HasColumnName("token_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.HasIndex(i => i.TokenHash).IsUnique();
        builder.Property(i => i.InvitedBy).HasColumnName("invited_by");
        builder.Property(i => i.CreatedAt).HasColumnName("created_at");
        builder.Property(i => i.ExpiresAt).HasColumnName("expires_at");
        builder.Property(i => i.AcceptedAt).HasColumnName("accepted_at");
        builder.Property(i => i.RevokedAt).HasColumnName("revoked_at");
        builder.HasOne<Organization>().WithMany().HasForeignKey(i => i.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("projects");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.OrganizationId).HasColumnName("organization_id");
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(Project.MaxNameLength).IsRequired();
        builder.Property(p => p.Description).HasColumnName("description").HasMaxLength(Project.MaxDescriptionLength);
        builder.Property(p => p.MaxConcurrentSessions).HasColumnName("max_concurrent_sessions");
        builder.Property(p => p.CreatedAt).HasColumnName("created_at");
        builder.Property(p => p.ArchivedAt).HasColumnName("archived_at");
        builder.HasIndex(p => new { p.OrganizationId, p.Name }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasData(new
        {
            Id = Project.DefaultId,
            OrganizationId = Organization.DefaultId,
            Name = "Default",
            CreatedAt = DateTimeOffset.UnixEpoch,
        });
    }
}

internal sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> builder)
    {
        builder.ToTable("project_members");
        builder.HasKey(m => new { m.ProjectId, m.UserId });
        builder.Property(m => m.ProjectId).HasColumnName("project_id");
        builder.Property(m => m.UserId).HasColumnName("user_id");
        builder.Property(m => m.OrganizationId).HasColumnName("organization_id");
        builder.HasIndex(m => new { m.OrganizationId, m.UserId });
        builder.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // Losing the membership removes the project access with it.
        builder.HasOne<OrganizationMember>().WithMany()
            .HasForeignKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("api_keys");
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(k => k.OrganizationId).HasColumnName("organization_id");
        builder.Property(k => k.ProjectId).HasColumnName("project_id");
        builder.Property(k => k.CreatedBy).HasColumnName("created_by");
        builder.Property(k => k.Name).HasColumnName("name").HasMaxLength(ApiKey.MaxNameLength).IsRequired();
        builder.Property(k => k.Prefix).HasColumnName("prefix").HasMaxLength(32).IsRequired();
        builder.HasIndex(k => k.Prefix).IsUnique();
        builder.Property(k => k.SecretHash).HasColumnName("secret_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.Property(k => k.Scopes).HasColumnName("scopes");
        builder.Property(k => k.CreatedAt).HasColumnName("created_at");
        builder.Property(k => k.ExpiresAt).HasColumnName("expires_at");
        builder.Property(k => k.LastUsedAt).HasColumnName("last_used_at");
        builder.Property(k => k.RevokedAt).HasColumnName("revoked_at");
        builder.HasIndex(k => k.OrganizationId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(k => k.OrganizationId).OnDelete(DeleteBehavior.Cascade);

        // A key limited to a project must never widen to the whole organization, so it goes with the project.
        builder.HasOne<Project>().WithMany().HasForeignKey(k => k.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(k => k.CreatedBy).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        // No foreign keys: the trail outlives what it describes.
        builder.ToTable("audit_events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.OrganizationId).HasColumnName("organization_id");
        builder.Property(e => e.At).HasColumnName("at");
        builder.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(e => e.ApiKeyId).HasColumnName("api_key_id");
        builder.Property(e => e.ActorName).HasColumnName("actor_name").HasMaxLength(400).IsRequired();
        builder.Property(e => e.Action).HasColumnName("action").HasMaxLength(64).IsRequired();
        builder.Property(e => e.TargetType).HasColumnName("target_type").HasMaxLength(32);
        builder.Property(e => e.TargetId).HasColumnName("target_id").HasMaxLength(128);
        builder.Property(e => e.Detail).HasColumnName("detail").HasMaxLength(AuditEvent.MaxDetailLength);
        builder.Property(e => e.IpAddress).HasColumnName("ip_address").HasMaxLength(ColumnSizes.IpAddress);
        builder.HasIndex(e => new { e.OrganizationId, e.At });
    }
}

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.OrganizationId).HasColumnName("organization_id");
        builder.Property(r => r.ProjectId).HasColumnName("project_id");
        builder.Property(r => r.CreatedBy).HasColumnName("created_by");
        builder.Property(r => r.NodeId).HasColumnName("node_id");
        builder.Property(r => r.AvdName).HasColumnName("avd_name").HasMaxLength(BrowserSession.MaxAvdNameLength);
        builder.Property(r => r.StartsAt).HasColumnName("starts_at");
        builder.Property(r => r.EndsAt).HasColumnName("ends_at");
        builder.Property(r => r.Note).HasColumnName("note").HasMaxLength(Reservation.MaxNoteLength);
        builder.Property(r => r.CreatedAt).HasColumnName("created_at");
        builder.Property(r => r.CancelledAt).HasColumnName("cancelled_at");
        builder.HasIndex(r => new { r.NodeId, r.EndsAt });
        builder.HasIndex(r => r.OrganizationId);
        builder.HasOne<Project>().WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ExecutionNode>().WithMany().HasForeignKey(r => r.NodeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NodePairingCodeConfiguration : IEntityTypeConfiguration<NodePairingCode>
{
    public void Configure(EntityTypeBuilder<NodePairingCode> builder)
    {
        builder.ToTable("node_pairing_codes");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.OrganizationId).HasColumnName("organization_id");
        builder.Property(c => c.CodeHash).HasColumnName("code_hash").HasMaxLength(ColumnSizes.Hash).IsRequired();
        builder.HasIndex(c => c.CodeHash).IsUnique();
        builder.Property(c => c.CreatedBy).HasColumnName("created_by");
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");
        builder.Property(c => c.ExpiresAt).HasColumnName("expires_at");
        builder.Property(c => c.UsedAt).HasColumnName("used_at");
        builder.Property(c => c.UsedByNodeId).HasColumnName("used_by_node_id");
        builder.Property(c => c.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
