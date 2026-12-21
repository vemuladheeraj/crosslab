using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CrossLab.Infrastructure.Persistence.Configurations;

internal sealed class ExecutionNodeConfiguration : IEntityTypeConfiguration<ExecutionNode>
{
    public void Configure(EntityTypeBuilder<ExecutionNode> builder)
    {
        builder.ToTable("execution_nodes");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(n => n.Name).HasColumnName("name").HasMaxLength(ExecutionNode.MaxNameLength).IsRequired();
        builder.Property(n => n.OrganizationId).HasColumnName("organization_id").HasDefaultValue(Organization.DefaultId);
        builder.HasIndex(n => new { n.OrganizationId, n.Name }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(n => n.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(n => n.IsShared).HasColumnName("is_shared").HasDefaultValue(false);
        builder.Property(n => n.Hold).HasColumnName("hold").HasConversion<string>().HasMaxLength(16).HasDefaultValue(NodeHold.None);
        builder.Property(n => n.MaxSessions).HasColumnName("max_sessions");
        builder.Property(n => n.CpuPercent).HasColumnName("cpu_percent");
        builder.Property(n => n.MemoryUsedMb).HasColumnName("memory_used_mb");
        builder.Property(n => n.DiskFreeMb).HasColumnName("disk_free_mb");
        builder.Property(n => n.PendingSecretHash).HasColumnName("pending_secret_hash").HasMaxLength(128);
        builder.Property(n => n.RotationRequested).HasColumnName("rotation_requested").HasDefaultValue(false);
        builder.Property(n => n.SecretRotatedAt).HasColumnName("secret_rotated_at");
        builder.Property(n => n.RevokedAt).HasColumnName("revoked_at");
        builder.Property(n => n.OperatingSystem).HasColumnName("operating_system").HasMaxLength(256).IsRequired();
        builder.Property(n => n.Architecture).HasColumnName("architecture").HasMaxLength(32).IsRequired();
        builder.Property(n => n.AgentVersion).HasColumnName("agent_version").HasMaxLength(64).IsRequired();
        builder.Property(n => n.CpuCount).HasColumnName("cpu_count");
        builder.Property(n => n.MemoryMb).HasColumnName("memory_mb");
        builder.Property(n => n.Capabilities).HasColumnName("capabilities");
        builder.Property(n => n.GatewayUrl).HasColumnName("gateway_url").HasMaxLength(512);
        builder.Property(n => n.GatewayPins).HasColumnName("gateway_pins").HasDefaultValueSql("'{}'");
        builder.Property(n => n.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(n => n.Status);
        builder.Property(n => n.SecretHash).HasColumnName("secret_hash").HasMaxLength(128).IsRequired();
        builder.Property(n => n.RegisteredAt).HasColumnName("registered_at");
        builder.Property(n => n.LastHeartbeatAt).HasColumnName("last_heartbeat_at");
    }
}
