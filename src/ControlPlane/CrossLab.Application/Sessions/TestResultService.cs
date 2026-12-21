using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

/// <summary>Imports, lists and compares the results of test runs. It repeats what reports say and adds no outcome of its own.</summary>
public sealed class TestResultService(
    ISessionRepository sessions, ITestResultRepository results, AuditTrail audit, TimeProvider clock)
{
    private const int MaxResultsPerRun = 50_000;
    private const int MaxPage = 500;

    private static readonly Error NotFound = Error.NotFound("The test run");

    /// <summary>
    /// Adds a report file to a run. A finished run also accepts one, because CI often completes the run in the
    /// step before; its status is then left as it was set.
    /// </summary>
    public async Task<Result<ImportResultsResponse>> ImportAsync(
        Guid runId, ReadOnlyMemory<byte> content, string? format, string? fileName, CancellationToken cancellationToken)
    {
        if (await sessions.FindTestRunAsync(runId, cancellationToken).ConfigureAwait(false) is not { } run)
        {
            return NotFound;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        if (await results.FindReportAsync(runId, hash, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return new ImportResultsResponse(ToDto(existing), AlreadyImported: true);
        }

        string found;
        IReadOnlyList<TestResult> parsed;
        try
        {
            (found, parsed) = TestReportParser.Parse(content, format);
        }
        catch (FormatException ex)
        {
            return Error.Invalid("file", ex.Message);
        }

        if (await results.CountAsync(runId, cancellationToken).ConfigureAwait(false) + parsed.Count > MaxResultsPerRun)
        {
            return Error.Invalid("file", $"A run may have at most {MaxResultsPerRun} results.");
        }

        LinkSessions(parsed, await sessions.ListSessionsForRunAsync(runId, cancellationToken).ConfigureAwait(false));
        var name = string.IsNullOrWhiteSpace(fileName) ? null : Path.GetFileName(fileName.Trim().Replace('\\', '/'));
        var report = TestReport.Create(runId, found, name, hash, parsed, clock.GetUtcNow());
        results.Add(report, parsed);
        audit.Record("run.import", "test-run", run.Id, $"{found}, {parsed.Count} tests");
        await results.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new ImportResultsResponse(ToDto(report), AlreadyImported: false);
    }

    /// <returns>Null if there is no such run.</returns>
    public async Task<TestResultPageDto?> ListAsync(
        Guid runId, string? outcome, string? category, string? search, int offset, int limit, CancellationToken cancellationToken)
    {
        if (await sessions.FindTestRunAsync(runId, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        TestOutcome? o = Enum.TryParse<TestOutcome>(outcome, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
        FailureCategory? c = Enum.TryParse<FailureCategory>(category, ignoreCase: true, out var kind) && Enum.IsDefined(kind) ? kind : null;
        var (total, items) = await results.ListAsync(
            runId, new TestResultFilter(o, c, search, Math.Max(offset, 0), Math.Clamp(limit, 1, MaxPage)), cancellationToken).ConfigureAwait(false);
        return new TestResultPageDto(total, items.Select(r => new TestResultDto(
            r.Id, r.Suite, r.Name, r.Outcome.ToString(), r.DurationMs, r.Category?.ToString(), r.Message, r.Details, r.SessionId)).ToList());
    }

    /// <summary>Compares two runs test by test. Both need imported results, because sessions alone do not say what a test did.</summary>
    public async Task<Result<TestRunComparisonDto>> CompareAsync(Guid baseId, Guid headId, CancellationToken cancellationToken)
    {
        if (await sessions.FindTestRunAsync(baseId, cancellationToken).ConfigureAwait(false) is not { } first
            || await sessions.FindTestRunAsync(headId, cancellationToken).ConfigureAwait(false) is not { } second)
        {
            return NotFound;
        }

        var reports = (await results.ListReportsAsync([baseId, headId], cancellationToken).ConfigureAwait(false)).ToLookup(r => r.TestRunId);
        if (!reports[baseId].Any() || !reports[headId].Any())
        {
            return Error.Invalid("run", "Both runs need imported test results before they can be compared.");
        }

        var before = Newest(await results.ListAllAsync(baseId, cancellationToken).ConfigureAwait(false));
        var after = Newest(await results.ListAllAsync(headId, cancellationToken).ConfigureAwait(false));
        var pairs = before.Keys.Union(after.Keys)
            .Select(key => new Pair(before.GetValueOrDefault(key), after.GetValueOrDefault(key)))
            .OrderBy(p => p.Any.Suite, StringComparer.Ordinal).ThenBy(p => p.Any.Name, StringComparer.Ordinal)
            .ToList();
        List<TestComparisonItemDto> Pick(Func<Pair, bool> which) => pairs.Where(which).Select(ToItem).ToList();
        async Task<TestRunDto> Describe(TestRun run) => TestRunService.ToDto(
            run, await sessions.ListSessionsForRunAsync(run.Id, cancellationToken).ConfigureAwait(false), [.. reports[run.Id]]);

        return new TestRunComparisonDto(
            await Describe(first).ConfigureAwait(false),
            await Describe(second).ConfigureAwait(false),
            NewFailures: Pick(p => Fails(p.Head) && !Fails(p.Base)),
            StillFailing: Pick(p => Fails(p.Head) && Fails(p.Base)),

            // A test that is now skipped is not fixed.
            Fixed: Pick(p => Fails(p.Base) && p.Head?.Outcome == TestOutcome.Passed),
            Added: Pick(p => p.Base is null && !Fails(p.Head)),
            Removed: Pick(p => p.Head is null),
            Unchanged: pairs.Count(p => p.Base is not null && p.Head is not null && p.Base.Outcome == p.Head.Outcome && !Fails(p.Head)));
    }

    public static TestReportDto ToDto(TestReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new TestReportDto(report.Id, report.Format, report.FileName, report.ImportedAt, Total([report])!);
    }

    /// <returns>Null without reports: there is nothing to say about the tests then.</returns>
    public static TestResultCountsDto? Total(IReadOnlyList<TestReport>? reports) =>
        reports is { Count: > 0 }
            ? new TestResultCountsDto(
                reports.Sum(r => r.Total), reports.Sum(r => r.Passed), reports.Sum(r => r.Failed),
                reports.Sum(r => r.Skipped), reports.Sum(r => r.Other), reports.Sum(r => r.DurationMs))
            : null;

    private sealed record Pair(TestResult? Base, TestResult? Head)
    {
        public TestResult Any => (Head ?? Base)!;
    }

    private static bool Fails(TestResult? result) => result?.Outcome == TestOutcome.Failed;

    /// <summary>A test that was reported more than once, for example after a retry, counts with its last result.</summary>
    private static Dictionary<(string, string), TestResult> Newest(IReadOnlyList<TestResult> all)
    {
        var newest = new Dictionary<(string, string), TestResult>();
        foreach (var result in all)
        {
            newest[(result.Suite, result.Name)] = result;
        }

        return newest;
    }

    private static TestComparisonItemDto ToItem(Pair pair) => new(
        pair.Any.Suite, pair.Any.Name, pair.Base?.Outcome.ToString(), pair.Head?.Outcome.ToString(),
        pair.Base?.DurationMs, pair.Head?.DurationMs, pair.Head?.Category?.ToString(), pair.Head?.Message, pair.Head?.SessionId);

    /// <summary>
    /// Connects results to evidence: by the id in the report if that session belongs to the run, or by name if
    /// exactly one session has it. Anything less certain stays unlinked.
    /// </summary>
    private static void LinkSessions(IReadOnlyList<TestResult> parsed, IReadOnlyList<BrowserSession> runSessions)
    {
        var ids = runSessions.Select(s => s.Id).ToHashSet();
        var byName = runSessions.Where(s => s.TestName is not null)
            .GroupBy(s => s.TestName!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        foreach (var result in parsed)
        {
            if (result.SessionId is { } named && ids.Contains(named))
            {
                continue;
            }

            result.LinkTo(byName.TryGetValue(result.Name, out var match) || byName.TryGetValue($"{result.Suite}.{result.Name}", out match)
                ? match
                : null);
        }
    }
}
