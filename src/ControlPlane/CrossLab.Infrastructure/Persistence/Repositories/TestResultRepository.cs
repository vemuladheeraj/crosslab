using CrossLab.Application.Abstractions;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence.Repositories;

internal sealed class TestResultRepository(CrossLabDbContext db) : ITestResultRepository
{
    public async Task<IReadOnlyList<TestRun>> ListRunsAsync(TestRunFilter filter, CancellationToken cancellationToken)
    {
        var query = db.TestRuns.AsNoTracking().AsQueryable();
        if (filter.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        if (filter.Branch is { Length: > 0 } branch)
        {
            query = query.Where(r => r.Branch == branch);
        }

        if (filter.ProjectId is { } project)
        {
            query = query.Where(r => r.ProjectId == project);
        }

        if (filter.Before is { } before)
        {
            query = query.Where(r => r.StartedAt < before);
        }

        if (Lower(filter.Search) is { } search)
        {
#pragma warning disable CA1304, CA1311, CA1862 // Translated to SQL lower().
            query = query.Where(r => r.Name.ToLower().Contains(search) || (r.CommitSha != null && r.CommitSha.ToLower().StartsWith(search)));
#pragma warning restore CA1304, CA1311, CA1862
        }

        return await query.OrderByDescending(r => r.StartedAt).Take(filter.Limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TestReport>> ListReportsAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken) =>
        await db.TestReports.AsNoTracking().Where(r => runIds.Contains(r.TestRunId)).OrderBy(r => r.ImportedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<TestReport?> FindReportAsync(Guid runId, string sha256, CancellationToken cancellationToken) =>
        db.TestReports.AsNoTracking().FirstOrDefaultAsync(r => r.TestRunId == runId && r.Sha256 == sha256, cancellationToken);

    public Task<int> CountAsync(Guid runId, CancellationToken cancellationToken) =>
        db.TestResults.CountAsync(r => r.TestRunId == runId, cancellationToken);

    public void Add(TestReport report, IEnumerable<TestResult> results)
    {
        db.TestReports.Add(report);
        db.TestResults.AddRange(results);
    }

    public async Task<(int Total, IReadOnlyList<TestResult> Items)> ListAsync(
        Guid runId, TestResultFilter filter, CancellationToken cancellationToken)
    {
        var query = db.TestResults.AsNoTracking().Where(r => r.TestRunId == runId);
        if (filter.Outcome is { } outcome)
        {
            query = query.Where(r => r.Outcome == outcome);
        }

        if (filter.Category is { } category)
        {
            query = query.Where(r => r.Category == category);
        }

        if (Lower(filter.Search) is { } search)
        {
#pragma warning disable CA1304, CA1311, CA1862 // Translated to SQL lower().
            query = query.Where(r => r.Name.ToLower().Contains(search) || r.Suite.ToLower().Contains(search));
#pragma warning restore CA1304, CA1311, CA1862
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        // Failures first: they are what people open a run for. The enum is stored as text, so rank it here.
        var items = await query
            .OrderBy(r => r.Outcome == TestOutcome.Failed ? 0 : 1).ThenBy(r => r.TestReportId).ThenBy(r => r.Position)
            .Skip(filter.Offset).Take(filter.Limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return (total, items);
    }

    public async Task<IReadOnlyList<TestResult>> ListAllAsync(Guid runId, CancellationToken cancellationToken) =>
        (await db.TestResults.AsNoTracking().Where(r => r.TestRunId == runId)
            .OrderBy(r => r.TestReportId).ThenBy(r => r.Position)
            .Select(r => new { r.Position, r.Suite, r.Name, r.Outcome, r.DurationMs, r.Category, r.Message, r.SessionId })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
        .Select(r => TestResult.Create(r.Position, r.Suite, r.Name, r.Outcome, r.DurationMs, r.Category, r.Message, null, r.SessionId))
        .ToList();

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);

#pragma warning disable CA1308 // Compared with SQL lower().
    private static string? Lower(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
#pragma warning restore CA1308
}

internal sealed class TemplateRepository(CrossLabDbContext db) : ITemplateRepository
{
    public async Task<IReadOnlyList<SessionTemplate>> ListLatestAsync(CancellationToken cancellationToken) =>
        await db.Templates.AsNoTracking()
            .Where(t => t.ArchivedAt == null
                && !db.Templates.Any(o => o.Name == t.Name && o.ArchivedAt == null && o.Version > t.Version))
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SessionTemplate>> ListVersionsAsync(string name, CancellationToken cancellationToken) =>
        await db.Templates.Where(t => t.Name == name && t.ArchivedAt == null)
            .OrderByDescending(t => t.Version)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<int> LastVersionAsync(string name, CancellationToken cancellationToken) =>
        await db.Templates.Where(t => t.Name == name).MaxAsync(t => (int?)t.Version, cancellationToken).ConfigureAwait(false) ?? 0;

    public void Add(SessionTemplate version) => db.Templates.Add(version);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);
}
