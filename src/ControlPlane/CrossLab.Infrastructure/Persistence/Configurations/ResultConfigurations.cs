using System.Text.Json;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CrossLab.Infrastructure.Persistence.Configurations;

/// <summary>Written once with the session, so comparing the JSON is enough.</summary>
internal static class RuntimeSettingsJson
{
    public static readonly ValueConverter<RuntimeSettings?, string?> Converter = new(
        s => s == null ? null : JsonSerializer.Serialize(s, JsonSerializerOptions.Web),
        s => s == null ? null : JsonSerializer.Deserialize<RuntimeSettings>(s, JsonSerializerOptions.Web));

    public static readonly ValueComparer<RuntimeSettings?> Comparer = new(
        (a, b) => ReferenceEquals(a, b) || Text(a) == Text(b),
        s => StringComparer.Ordinal.GetHashCode(Text(s)),
        s => s);

    private static string Text(RuntimeSettings? settings) => JsonSerializer.Serialize(settings, JsonSerializerOptions.Web);
}

internal sealed class SessionTemplateConfiguration : IEntityTypeConfiguration<SessionTemplate>
{
    public void Configure(EntityTypeBuilder<SessionTemplate> builder)
    {
        builder.ToTable("session_templates");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.OrganizationId).HasColumnName("organization_id");
        builder.Property(t => t.Name).HasColumnName("name").HasMaxLength(SessionTemplate.MaxNameLength).IsRequired();
        builder.Property(t => t.Version).HasColumnName("version");
        builder.Property(t => t.Definition).HasColumnName("definition").HasColumnType("jsonb").IsRequired();
        builder.Property(t => t.CreatedAt).HasColumnName("created_at");
        builder.Property(t => t.CreatedBy).HasColumnName("created_by");
        builder.Property(t => t.ArchivedAt).HasColumnName("archived_at");
        builder.HasIndex(t => new { t.OrganizationId, t.Name, t.Version }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(t => t.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TestReportConfiguration : IEntityTypeConfiguration<TestReport>
{
    public void Configure(EntityTypeBuilder<TestReport> builder)
    {
        builder.ToTable("test_reports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.TestRunId).HasColumnName("test_run_id");
        builder.Property(r => r.Format).HasColumnName("format").HasMaxLength(16).IsRequired();
        builder.Property(r => r.FileName).HasColumnName("file_name").HasMaxLength(TestReport.MaxFileNameLength);
        builder.Property(r => r.Sha256).HasColumnName("sha256").HasMaxLength(64).IsRequired();
        builder.Property(r => r.ImportedAt).HasColumnName("imported_at");
        builder.Property(r => r.Passed).HasColumnName("passed");
        builder.Property(r => r.Failed).HasColumnName("failed");
        builder.Property(r => r.Skipped).HasColumnName("skipped");
        builder.Property(r => r.Other).HasColumnName("other");
        builder.Property(r => r.DurationMs).HasColumnName("duration_ms");
        builder.Ignore(r => r.Total);
        builder.HasIndex(r => new { r.TestRunId, r.Sha256 }).IsUnique();
        builder.HasOne<TestRun>().WithMany().HasForeignKey(r => r.TestRunId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TestResultConfiguration : IEntityTypeConfiguration<TestResult>
{
    public void Configure(EntityTypeBuilder<TestResult> builder)
    {
        builder.ToTable("test_results");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.TestReportId).HasColumnName("test_report_id");
        builder.Property(r => r.TestRunId).HasColumnName("test_run_id");
        builder.Property(r => r.Position).HasColumnName("position");
        builder.Property(r => r.Suite).HasColumnName("suite").HasMaxLength(TestResult.MaxNameLength).IsRequired();
        builder.Property(r => r.Name).HasColumnName("name").HasMaxLength(TestResult.MaxNameLength).IsRequired();
        builder.Property(r => r.Outcome).HasColumnName("outcome").HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.DurationMs).HasColumnName("duration_ms");
        builder.Property(r => r.Category).HasColumnName("category").HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Message).HasColumnName("message").HasMaxLength(TestResult.MaxMessageLength);
        builder.Property(r => r.Details).HasColumnName("details").HasMaxLength(TestResult.MaxDetailsLength);
        builder.Property(r => r.SessionId).HasColumnName("session_id");
        builder.HasIndex(r => new { r.TestRunId, r.Outcome });
        builder.HasOne<TestReport>().WithMany().HasForeignKey(r => r.TestReportId).OnDelete(DeleteBehavior.Cascade);
    }
}
