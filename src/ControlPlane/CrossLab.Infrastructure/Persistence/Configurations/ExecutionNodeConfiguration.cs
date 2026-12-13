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
        builder.HasIndex(n => n.Name).IsUnique();
        builder.Property(n => n.OperatingSystem).HasColumnName("operating_system").HasMaxLength(256).IsRequired();
        builder.Property(n => n.Architecture).HasColumnName("architecture").HasMaxLength(32).IsRequired();
        builder.Property(n => n.AgentVersion).HasColumnName("agent_version").HasMaxLength(64).IsRequired();
        builder.Property(n => n.CpuCount).HasColumnName("cpu_count");
        builder.Property(n => n.MemoryMb).HasColumnName("memory_mb");
        builder.Property(n => n.Capabilities).HasColumnName("capabilities");
        builder.Property(n => n.GatewayUrl).HasColumnName("gateway_url").HasMaxLength(512);
        builder.Property(n => n.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(n => n.Status);
        builder.Property(n => n.SecretHash).HasColumnName("secret_hash").HasMaxLength(128).IsRequired();
        builder.Property(n => n.RegisteredAt).HasColumnName("registered_at");
        builder.Property(n => n.LastHeartbeatAt).HasColumnName("last_heartbeat_at");
    }
}
