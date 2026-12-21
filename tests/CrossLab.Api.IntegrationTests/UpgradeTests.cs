using CrossLab.Application.Identity;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using CrossLab.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrossLab.Api.IntegrationTests;

internal sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CROSSLAB_TEST_POSTGRES")))
        {
            Skip = "Set CROSSLAB_TEST_POSTGRES to a disposable PostgreSQL server to test migrations.";
        }
    }
}

/// <summary>A database from before accounts existed must keep everything it holds.</summary>
public sealed class UpgradeTests
{
    [PostgresFact]
    public async Task Phase_4_data_moves_into_the_default_organization_and_project()
    {
        var options = new DbContextOptionsBuilder<CrossLabDbContext>()
            .UseNpgsql($"{Environment.GetEnvironmentVariable("CROSSLAB_TEST_POSTGRES")};Database=crosslab-upgrade-{Guid.NewGuid():N};Pooling=false")
            .Options;
        var access = new AccessContext();
        access.UseSystem();
        await using var db = new CrossLabDbContext(options, access);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("AppiumSessions");
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO execution_nodes (id, name, operating_system, architecture, agent_version, cpu_count, memory_mb, capabilities, status, secret_hash, registered_at, last_heartbeat_at)
            VALUES (gen_random_uuid(), 'old-node', 'Windows', 'X64', '0.4.0', 8, 16000, ARRAY['browser:chrome'], 'Draining', 'hash', now(), now()),
                   (gen_random_uuid(), 'old-online', 'Linux', 'X64', '0.4.0', 8, 16000, ARRAY['browser:chrome'], 'Online', 'hash', now(), now());
            INSERT INTO test_runs (id, name, tags, status, started_at, version) VALUES ('11111111-1111-4111-8111-111111111111', 'old run', ARRAY[]::text[], 'Completed', now(), 1);
            INSERT INTO browser_sessions (id, environment_id, browser, browser_version, image, mode, state, cleanup_state, cpu_limit, memory_mb, timeout_minutes, created_at, expires_at, state_changed_at, access_token_hash, version, test_run_id)
            VALUES ('22222222-2222-4222-8222-222222222222', 'chrome', 'chrome', '1', 'img', 'Automated', 'Completed', 'Done', 1, 1024, 10, now(), now(), now(), 'hash', 1, '11111111-1111-4111-8111-111111111111');
            INSERT INTO session_artifacts (id, session_id, kind, file_name, content_type, size_bytes, created_at, sha256)
            VALUES (gen_random_uuid(), '22222222-2222-4222-8222-222222222222', 'Screenshot', 'a.png', 'image/png', 3, now(), repeat('0', 64));
            """);

        await migrator.MigrateAsync();

        var session = await db.Sessions.SingleAsync();
        Assert.Equal((Organization.DefaultId, (Guid?)Project.DefaultId), (session.OrganizationId, session.ProjectId));
        Assert.Equal(1, await db.SessionArtifacts.CountAsync());
        Assert.Equal("old run", (await db.TestRuns.SingleAsync(r => r.ProjectId == Project.DefaultId)).Name);
        var nodes = await db.Nodes.OrderBy(n => n.Name).ToListAsync();
        Assert.All(nodes, n => Assert.Equal(Organization.DefaultId, n.OrganizationId));
        Assert.Equal([NodeHold.Draining, NodeHold.None], nodes.Select(n => n.Hold));
        await db.Database.EnsureDeletedAsync();
    }
}
