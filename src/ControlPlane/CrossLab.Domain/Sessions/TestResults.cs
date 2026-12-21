namespace CrossLab.Domain.Sessions;

public enum TestOutcome
{
    Passed,
    Failed,
    Skipped,

    /// <summary>Anything else a report can say: inconclusive, not run, aborted.</summary>
    Other,
}

/// <summary>A guess from the error text, used only to group failures.</summary>
public enum FailureCategory
{
    Unknown,
    Assertion,
    ElementNotFound,
    Timeout,

    /// <summary>The test could not reach the browser, the site or CrossLab.</summary>
    Connection,

    /// <summary>The browser, device or its session was gone.</summary>
    Session,
}

/// <summary>One result file added to a run.</summary>
public sealed class TestReport
{
    public const int MaxFileNameLength = 128;

    private TestReport()
    {
        Format = string.Empty;
        Sha256 = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid TestRunId { get; private set; }

    public string Format { get; private set; }

    public string? FileName { get; private set; }

    /// <summary>Finds a file that is sent twice, for example by a repeated CI step.</summary>
    public string Sha256 { get; private set; }

    public DateTimeOffset ImportedAt { get; private set; }

    public int Passed { get; private set; }

    public int Failed { get; private set; }

    public int Skipped { get; private set; }

    public int Other { get; private set; }

    public double DurationMs { get; private set; }

    public int Total => Passed + Failed + Skipped + Other;

    public static TestReport Create(
        Guid testRunId, string format, string? fileName, string sha256, IReadOnlyCollection<TestResult> results, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(results);
        var report = new TestReport
        {
            Id = Guid.CreateVersion7(now),
            TestRunId = testRunId,
            Format = format,
            FileName = fileName is { Length: > MaxFileNameLength } ? fileName[..MaxFileNameLength] : fileName,
            Sha256 = sha256,
            ImportedAt = now,
            Passed = results.Count(r => r.Outcome == TestOutcome.Passed),
            Failed = results.Count(r => r.Outcome == TestOutcome.Failed),
            Skipped = results.Count(r => r.Outcome == TestOutcome.Skipped),
            Other = results.Count(r => r.Outcome == TestOutcome.Other),
            DurationMs = results.Sum(r => r.DurationMs ?? 0),
        };
        foreach (var result in results)
        {
            result.AttachTo(report);
        }

        return report;
    }
}

/// <summary>One test of an imported report, exactly as the report states it.</summary>
public sealed class TestResult
{
    public const int MaxNameLength = 512;
    public const int MaxMessageLength = 2000;
    public const int MaxDetailsLength = 16_000;

    private TestResult()
    {
        Suite = string.Empty;
        Name = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid TestReportId { get; private set; }

    public Guid TestRunId { get; private set; }

    public int Position { get; private set; }

    public string Suite { get; private set; }

    public string Name { get; private set; }

    public TestOutcome Outcome { get; private set; }

    /// <summary>Null if the report gives none.</summary>
    public double? DurationMs { get; private set; }

    public FailureCategory? Category { get; private set; }

    public string? Message { get; private set; }

    public string? Details { get; private set; }

    /// <summary>No foreign key: the result outlives the session's retention.</summary>
    public Guid? SessionId { get; private set; }

    public static TestResult Create(
        int position, string suite, string name, TestOutcome outcome, double? durationMs,
        FailureCategory? category, string? message, string? details, Guid? sessionId) => new()
        {
            Id = Guid.NewGuid(),
            Position = position,
            Suite = Clip(suite, MaxNameLength) ?? string.Empty,
            Name = Clip(name, MaxNameLength) ?? "(unnamed)",
            Outcome = outcome,
            DurationMs = durationMs,
            Category = outcome == TestOutcome.Failed ? category ?? FailureCategory.Unknown : null,
            Message = Clip(message, MaxMessageLength),
            Details = Clip(details, MaxDetailsLength),
            SessionId = sessionId,
        };

    public void LinkTo(Guid? sessionId) => SessionId = sessionId;

    internal void AttachTo(TestReport report) => (TestReportId, TestRunId) = (report.Id, report.TestRunId);

    /// <summary>PostgreSQL text cannot hold NUL, and a cut must not split a surrogate pair.</summary>
    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var clean = value.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (clean.Length > length)
        {
            clean = clean[..(char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length)];
        }

        return clean;
    }
}
