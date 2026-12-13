using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CrossLab.Infrastructure.Persistence.Configurations;

internal sealed class BrowserSessionConfiguration : IEntityTypeConfiguration<BrowserSession>
{
    public void Configure(EntityTypeBuilder<BrowserSession> builder)
    {
        builder.ToTable("browser_sessions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.EnvironmentId).HasColumnName("environment_id").HasMaxLength(64).IsRequired();
        builder.Property(s => s.Browser).HasColumnName("browser").HasMaxLength(32).IsRequired();
        builder.Property(s => s.BrowserVersion).HasColumnName("browser_version").HasMaxLength(64).IsRequired();
        builder.Property(s => s.Image).HasColumnName("image").HasMaxLength(256).IsRequired();
        builder.Property(s => s.Mode).HasColumnName("mode").HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.State).HasColumnName("state").HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Cleanup).HasColumnName("cleanup_state").HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.NodeId).HasColumnName("node_id");
        builder.Property(s => s.CpuLimit).HasColumnName("cpu_limit");
        builder.Property(s => s.MemoryMb).HasColumnName("memory_mb");
        builder.Property(s => s.TimeoutMinutes).HasColumnName("timeout_minutes");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.ExpiresAt).HasColumnName("expires_at");
        builder.Property(s => s.StateChangedAt).HasColumnName("state_changed_at");
        builder.Property(s => s.ReadyAt).HasColumnName("ready_at");
        builder.Property(s => s.EndedAt).HasColumnName("ended_at");
        builder.Property(s => s.FailureReason).HasColumnName("failure_reason").HasMaxLength(BrowserSession.MaxFailureLength);
        builder.Property(s => s.AccessTokenHash).HasColumnName("access_token_hash").HasMaxLength(128).IsRequired();
        builder.Property(s => s.RuntimeSecret).HasColumnName("runtime_secret").HasMaxLength(128);
        builder.Property(s => s.WebDriverSessionId).HasColumnName("webdriver_session_id").HasMaxLength(128);
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(s => s.State);
        builder.HasIndex(s => s.Cleanup);
        builder.HasIndex(s => s.CreatedAt);
    }
}

internal sealed class SessionEventConfiguration : IEntityTypeConfiguration<SessionEvent>
{
    public void Configure(EntityTypeBuilder<SessionEvent> builder)
    {
        builder.ToTable("session_events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.SessionId).HasColumnName("session_id");
        builder.Property(e => e.At).HasColumnName("at");
        builder.Property(e => e.Type).HasColumnName("type").HasMaxLength(32).IsRequired();
        builder.Property(e => e.Message).HasColumnName("message").HasMaxLength(SessionEvent.MaxMessageLength).IsRequired();
        builder.HasOne<BrowserSession>().WithMany().HasForeignKey(e => e.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SessionArtifactConfiguration : IEntityTypeConfiguration<SessionArtifact>
{
    public void Configure(EntityTypeBuilder<SessionArtifact> builder)
    {
        builder.ToTable("session_artifacts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.SessionId).HasColumnName("session_id");
        builder.Property(a => a.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32);
        builder.Property(a => a.FileName).HasColumnName("file_name").HasMaxLength(128).IsRequired();
        builder.Property(a => a.ContentType).HasColumnName("content_type").HasMaxLength(64).IsRequired();
        builder.Property(a => a.SizeBytes).HasColumnName("size_bytes");
        builder.Property(a => a.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(a => a.CreatedAt);
        builder.HasOne<BrowserSession>().WithMany().HasForeignKey(a => a.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}
