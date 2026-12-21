using CrossLab.Domain.Identity;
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
        builder.Property(s => s.OrganizationId).HasColumnName("organization_id").HasDefaultValue(Organization.DefaultId);
        // No database default: a warm session has no project, and a default would silently give it one.
        builder.Property(s => s.ProjectId).HasColumnName("project_id");
        builder.Property(s => s.OwnerUserId).HasColumnName("owner_user_id");
        builder.Property(s => s.ApiKeyId).HasColumnName("api_key_id");
        builder.Property(s => s.IsWarm).HasColumnName("is_warm").HasDefaultValue(false);
        builder.Property(s => s.CaptureNetwork).HasColumnName("capture_network").HasDefaultValue(false);
        builder.Property(s => s.NetworkProfile).HasColumnName("network_profile").HasMaxLength(32);
        builder.Property(s => s.Settings).HasColumnName("settings").HasColumnType("jsonb")
            .HasConversion(RuntimeSettingsJson.Converter, RuntimeSettingsJson.Comparer);
        builder.Property(s => s.Template).HasColumnName("template").HasMaxLength(80);
        builder.Property(s => s.AgentVersion).HasColumnName("agent_version").HasMaxLength(64);
        builder.Property(s => s.NodeSystem).HasColumnName("node_system").HasMaxLength(160);
        builder.Property(s => s.AllocatedAt).HasColumnName("allocated_at");
        builder.Property(s => s.StartAttempts).HasColumnName("start_attempts").HasDefaultValue(0);
        builder.HasIndex(s => new { s.OrganizationId, s.CreatedAt });
        builder.HasIndex(s => s.ProjectId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(s => s.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.EnvironmentId).HasColumnName("environment_id").HasMaxLength(64).IsRequired();
        builder.Property(s => s.Browser).HasColumnName("browser").HasMaxLength(32).IsRequired();
        builder.Property(s => s.BrowserVersion).HasColumnName("browser_version").HasMaxLength(64).IsRequired();
        builder.Property(s => s.Image).HasColumnName("image").HasMaxLength(256).IsRequired();
        builder.Property(s => s.Mode).HasColumnName("mode").HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.Engine).HasColumnName("engine").HasConversion<string>().HasMaxLength(16).HasDefaultValue(SessionEngine.Selenium);
        builder.Property(s => s.RecordVideo).HasColumnName("record_video").HasDefaultValue(false);
        builder.Property(s => s.TestRunId).HasColumnName("test_run_id");
        builder.Property(s => s.TestName).HasColumnName("test_name").HasMaxLength(BrowserSession.MaxTestNameLength);
        builder.Property(s => s.Tags).HasColumnName("tags");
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
        builder.Property(s => s.AvdName).HasColumnName("avd_name").HasMaxLength(BrowserSession.MaxAvdNameLength);
        builder.Property(s => s.EmulatorInstanceId).HasColumnName("emulator_instance_id");
        builder.Property(s => s.AdbSerial).HasColumnName("adb_serial").HasMaxLength(BrowserSession.MaxAdbSerialLength);
        builder.Property(s => s.AppiumSessionId).HasColumnName("appium_session_id").HasMaxLength(BrowserSession.MaxAppiumSessionIdLength);
        builder.Property(s => s.SystemPort).HasColumnName("system_port");
        builder.Property(s => s.AppiumState).HasColumnName("appium_state").HasMaxLength(BrowserSession.MaxAppiumStateLength);
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(s => s.State);
        builder.HasIndex(s => s.Cleanup);
        builder.HasIndex(s => s.CreatedAt);
        builder.HasIndex(s => s.TestRunId);
        builder.HasOne<TestRun>().WithMany().HasForeignKey(s => s.TestRunId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class TestRunConfiguration : IEntityTypeConfiguration<TestRun>
{
    public void Configure(EntityTypeBuilder<TestRun> builder)
    {
        builder.ToTable("test_runs");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.OrganizationId).HasColumnName("organization_id").HasDefaultValue(Organization.DefaultId);
        builder.Property(r => r.ProjectId).HasColumnName("project_id").HasDefaultValue(Project.DefaultId);
        builder.Property(r => r.OwnerUserId).HasColumnName("owner_user_id");
        builder.HasIndex(r => new { r.OrganizationId, r.StartedAt });
        builder.HasOne<Organization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Name).HasColumnName("name").HasMaxLength(TestRun.MaxNameLength).IsRequired();
        builder.Property(r => r.Branch).HasColumnName("branch").HasMaxLength(TestRun.MaxBranchLength);
        builder.Property(r => r.CommitSha).HasColumnName("commit_sha").HasMaxLength(TestRun.MaxCommitLength);
        builder.Property(r => r.ExternalId).HasColumnName("external_id").HasMaxLength(TestRun.MaxExternalIdLength);
        builder.Property(r => r.Tags).HasColumnName("tags");
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Summary).HasColumnName("summary").HasMaxLength(TestRun.MaxSummaryLength);
        builder.Property(r => r.StartedAt).HasColumnName("started_at");
        builder.Property(r => r.EndedAt).HasColumnName("ended_at");
        builder.Property(r => r.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(r => r.StartedAt);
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
