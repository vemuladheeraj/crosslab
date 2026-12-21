namespace CrossLab.Contracts.Sessions;

/// <summary>Values of the <c>format</c> parameter when results are imported.</summary>
public static class TestReportFormats
{
    public const string Auto = "auto";
    public const string JUnit = "junit";
    public const string NUnit = "nunit";
    public const string Trx = "trx";
    public const string Playwright = "playwright";

    public static readonly IReadOnlyList<string> All = [Auto, JUnit, NUnit, Trx, Playwright];
}

/// <summary>Counts from imported reports. A run without any import has none: CrossLab never guesses them.</summary>
public sealed record TestResultCountsDto(int Total, int Passed, int Failed, int Skipped, int Other, double DurationMs);

/// <param name="Outcome">Passed, Failed, Skipped or Other (for example inconclusive or not run), as the report says.</param>
/// <param name="Category">For failures: a guess from the error text, to group them. See the documentation.</param>
/// <param name="SessionId">The session the test used, if the report names it or exactly one session has the test's name.</param>
public sealed record TestResultDto(
    Guid Id,
    string Suite,
    string Name,
    string Outcome,
    double? DurationMs,
    string? Category,
    string? Message,
    string? Details,
    Guid? SessionId);

public sealed record TestReportDto(
    Guid Id, string Format, string? FileName, DateTimeOffset ImportedAt, TestResultCountsDto Counts);

/// <param name="AlreadyImported">The same file was imported before; nothing was added.</param>
public sealed record ImportResultsResponse(TestReportDto Report, bool AlreadyImported);

public sealed record TestResultPageDto(int Total, IReadOnlyList<TestResultDto> Items);

/// <param name="BaseOutcome">Null if the test was not in the base run.</param>
/// <param name="HeadOutcome">Null if the test was not in the head run.</param>
public sealed record TestComparisonItemDto(
    string Suite, string Name, string? BaseOutcome, string? HeadOutcome,
    double? BaseDurationMs, double? HeadDurationMs, string? Category, string? Message, Guid? SessionId);

/// <summary>What changed between two runs that both have imported results.</summary>
public sealed record TestRunComparisonDto(
    TestRunDto Base,
    TestRunDto Head,
    IReadOnlyList<TestComparisonItemDto> NewFailures,
    IReadOnlyList<TestComparisonItemDto> StillFailing,
    IReadOnlyList<TestComparisonItemDto> Fixed,
    IReadOnlyList<TestComparisonItemDto> Added,
    IReadOnlyList<TestComparisonItemDto> Removed,
    int Unchanged);
