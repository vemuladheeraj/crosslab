using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Abstractions;

/// <param name="Before">Only runs that started earlier.</param>
public sealed record TestRunFilter(
    TestRunStatus? Status, string? Branch, string? Search, Guid? ProjectId, DateTimeOffset? Before, int Limit);

public sealed record TestResultFilter(TestOutcome? Outcome, FailureCategory? Category, string? Search, int Offset, int Limit);

/// <summary>Imported results. Visible exactly when their run is.</summary>
public interface ITestResultRepository
{
    Task<IReadOnlyList<TestRun>> ListRunsAsync(TestRunFilter filter, CancellationToken cancellationToken);

    Task<IReadOnlyList<TestReport>> ListReportsAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken);

    Task<TestReport?> FindReportAsync(Guid runId, string sha256, CancellationToken cancellationToken);

    Task<int> CountAsync(Guid runId, CancellationToken cancellationToken);

    void Add(TestReport report, IEnumerable<TestResult> results);

    Task<(int Total, IReadOnlyList<TestResult> Items)> ListAsync(Guid runId, TestResultFilter filter, CancellationToken cancellationToken);

    /// <summary>Without the long error details.</summary>
    Task<IReadOnlyList<TestResult>> ListAllAsync(Guid runId, CancellationToken cancellationToken);

    /// <exception cref="ConcurrencyConflictException">Another request imported the same file first.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface ITemplateRepository
{
    /// <summary>The newest version of each template that is not archived.</summary>
    Task<IReadOnlyList<SessionTemplate>> ListLatestAsync(CancellationToken cancellationToken);

    /// <summary>Every version that is not archived, newest first.</summary>
    Task<IReadOnlyList<SessionTemplate>> ListVersionsAsync(string name, CancellationToken cancellationToken);

    /// <summary>The highest version ever used, archived ones included, so a number is never used twice.</summary>
    Task<int> LastVersionAsync(string name, CancellationToken cancellationToken);

    void Add(SessionTemplate version);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
