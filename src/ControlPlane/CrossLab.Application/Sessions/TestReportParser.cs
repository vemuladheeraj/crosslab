using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

/// <summary>
/// Reads JUnit XML, NUnit 3 XML, TRX and Playwright JSON. Outcomes are taken from the file as they are; a test
/// the file does not mention does not appear. Reports come from CI jobs, so they are treated as untrusted input:
/// no DTDs or external entities, and limits on size and count.
/// </summary>
public static partial class TestReportParser
{
    public const int MaxBytes = 20 * 1024 * 1024;
    public const int MaxTests = 20_000;

    /// <exception cref="FormatException">The file is not a report this understands. The message is for the sender.</exception>
    public static (string Format, IReadOnlyList<TestResult> Results) Parse(ReadOnlyMemory<byte> content, string? format)
    {
        var wanted = string.IsNullOrWhiteSpace(format) ? TestReportFormats.Auto : format.Trim();
        if (!TestReportFormats.All.Contains(wanted, StringComparer.OrdinalIgnoreCase))
        {
            throw new FormatException($"Unknown format. Choose from: {string.Join(", ", TestReportFormats.All)}.");
        }

        List<Case> cases;
        string found;
        if (FirstCharacter(content.Span) == '{')
        {
            (found, cases) = (TestReportFormats.Playwright, ReadPlaywright(content));
        }
        else
        {
            var root = LoadXml(content);
            (found, cases) = root.Name.LocalName switch
            {
                "testsuites" or "testsuite" => (TestReportFormats.JUnit, ReadJUnit(root)),
                "test-run" => (TestReportFormats.NUnit, ReadNUnit(root)),
                "TestRun" => (TestReportFormats.Trx, ReadTrx(root)),
                "test-results" => throw new FormatException("This is an NUnit 2 report. Use the NUnit 3 format."),
                var other => throw new FormatException(
                    $"'{(other.Length > 40 ? other[..40] : other)}' is not the start of a JUnit, NUnit 3 or TRX report."),
            };
        }

        if (!wanted.Equals(TestReportFormats.Auto, StringComparison.OrdinalIgnoreCase) && !wanted.Equals(found, StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException($"The file is a {found} report, not {wanted}.");
        }

        if (cases.Count > MaxTests)
        {
            throw new FormatException($"A report may have at most {MaxTests} tests. Split it into several files.");
        }

        return (found, cases.Select((c, i) => TestResult.Create(
            i, c.Suite, c.Name, c.Outcome, c.DurationMs,
            c.Outcome == TestOutcome.Failed ? Categorize($"{c.ErrorType} {c.Message} {c.Details}") : null,
            Clean(c.Message), Clean(c.Details), c.SessionId)).ToList());
    }

    /// <summary>Groups failures by what their text looks like. The order matters: a timeout waiting for an element is about the element.</summary>
    public static FailureCategory Categorize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var start = text.Length > 4000 ? text[..4000] : text;
        return SessionLost().IsMatch(start) ? FailureCategory.Session
            : NoElement().IsMatch(start) ? FailureCategory.ElementNotFound
            : Asserted().IsMatch(start) ? FailureCategory.Assertion
            : Unreachable().IsMatch(start) ? FailureCategory.Connection
            : TimedOut().IsMatch(start) ? FailureCategory.Timeout
            : FailureCategory.Unknown;
    }

    private sealed record Case(
        string Suite, string Name, TestOutcome Outcome, double? DurationMs,
        string? ErrorType, string? Message, string? Details, Guid? SessionId);

    private static List<Case> ReadJUnit(XElement root)
    {
        List<Case> cases = [];
        foreach (var test in root.Descendants().Where(e => e.Name.LocalName == "testcase"))
        {
            var problem = Child(test, "failure") ?? Child(test, "error");
            var skipped = Child(test, "skipped");
            cases.Add(new Case(
                Text(test, "classname") ?? Text(test.Parent, "name") ?? string.Empty,
                Text(test, "name") ?? "(unnamed)",
                problem is not null ? TestOutcome.Failed : skipped is not null ? TestOutcome.Skipped : TestOutcome.Passed,
                Milliseconds(Text(test, "time")),
                Text(problem, "type"),
                Text(problem, "message") ?? FirstLine(problem?.Value) ?? Text(skipped, "message"),
                problem?.Value,
                FindSession(test)));
        }

        return cases;
    }

    private static List<Case> ReadNUnit(XElement root)
    {
        List<Case> cases = [];
        foreach (var test in root.Descendants().Where(e => e.Name.LocalName == "test-case"))
        {
            var failure = Child(test, "failure");
            cases.Add(new Case(
                Text(test, "classname") ?? Text(test.Parent, "fullname") ?? string.Empty,
                Text(test, "name") ?? "(unnamed)",
                Text(test, "result") switch
                {
                    "Passed" or "Warning" => TestOutcome.Passed,
                    "Failed" => TestOutcome.Failed,
                    "Skipped" => TestOutcome.Skipped,
                    _ => TestOutcome.Other,
                },
                Milliseconds(Text(test, "duration")),
                Text(test, "label"),
                Child(failure, "message")?.Value ?? Child(Child(test, "reason"), "message")?.Value,
                Child(failure, "stack-trace")?.Value,
                FindSession(test)));
        }

        return cases;
    }

    private static List<Case> ReadTrx(XElement root)
    {
        var classes = root.Descendants().Where(e => e.Name.LocalName == "UnitTest" && Text(e, "id") is not null)
            .GroupBy(e => Text(e, "id")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Text(Child(g.First(), "TestMethod"), "className") ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        List<Case> cases = [];

        // Only leaves: a data-driven test also has a parent result that would count its rows twice.
        foreach (var test in root.Descendants().Where(e => e.Name.LocalName == "UnitTestResult" && Child(e, "InnerResults") is null))
        {
            var outcome = Text(test, "outcome");
            var output = Child(test, "Output");
            var error = Child(output, "ErrorInfo");
            var suite = classes.GetValueOrDefault(Text(test, "testId") ?? string.Empty, string.Empty).Split(',')[0];
            var name = Text(test, "testName") ?? "(unnamed)";
            cases.Add(new Case(
                suite,
                suite.Length > 0 && name.StartsWith(suite + ".", StringComparison.Ordinal) ? name[(suite.Length + 1)..] : name,
                outcome switch
                {
                    "Passed" or "PassedButRunAborted" => TestOutcome.Passed,
                    "Failed" or "Error" or "Timeout" or "Aborted" => TestOutcome.Failed,
                    "NotExecuted" or "NotRunnable" => TestOutcome.Skipped,
                    _ => TestOutcome.Other,
                },
                TimeSpan.TryParse(Text(test, "duration"), CultureInfo.InvariantCulture, out var time) ? time.TotalMilliseconds : null,
                outcome == "Timeout" ? "timed out" : null,
                Child(error, "Message")?.Value ?? (outcome == "NotExecuted" ? FirstLine(output?.Value) : null),
                Child(error, "StackTrace")?.Value,
                FindSession(test)));
        }

        return cases;
    }

    private static List<Case> ReadPlaywright(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            if (!document.RootElement.TryGetProperty("suites", out var suites) || suites.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException("The JSON has no 'suites'. Use Playwright's json reporter.");
            }

            List<Case> cases = [];
            foreach (var suite in suites.EnumerateArray())
            {
                ReadPlaywrightSuite(suite, string.Empty, cases);
            }

            return cases;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new FormatException("The file is not valid Playwright JSON.", ex);
        }
    }

    private static void ReadPlaywrightSuite(JsonElement suite, string parent, List<Case> cases)
    {
        var title = String(suite, "title") ?? string.Empty;
        var path = parent.Length == 0 ? title : title.Length == 0 ? parent : $"{parent} › {title}";
        foreach (var spec in Items(suite, "specs"))
        {
            foreach (var test in Items(spec, "tests"))
            {
                cases.Add(ReadPlaywrightTest(path, String(spec, "title") ?? "(unnamed)", test));
            }
        }

        foreach (var inner in Items(suite, "suites"))
        {
            ReadPlaywrightSuite(inner, path, cases);
        }
    }

    private static Case ReadPlaywrightTest(string path, string title, JsonElement test)
    {
        var attempts = Items(test, "results");
        var status = String(test, "status");
        var project = String(test, "projectName");
        var failed = attempts.LastOrDefault(r => String(r, "status") is "failed" or "timedOut" or "interrupted");
        var hasFailed = failed.ValueKind == JsonValueKind.Object;
        JsonElement error = default;
        var hasError = hasFailed && failed.TryGetProperty("error", out error) && error.ValueKind == JsonValueKind.Object;
        var message = hasError ? String(error, "message") : null;
        var session = Items(test, "annotations").Where(a => String(a, "type") == "crosslab-session")
            .Select(a => String(a, "description")).FirstOrDefault();
        return new Case(
            project is { Length: > 0 } ? $"{path} [{project}]" : path,
            title,
            status switch
            {
                "expected" or "flaky" => TestOutcome.Passed,
                "unexpected" => TestOutcome.Failed,
                "skipped" => TestOutcome.Skipped,
                _ => TestOutcome.Other,
            },
            attempts.Count == 0 ? null : attempts.Sum(r => r.TryGetProperty("duration", out var d) && d.TryGetDouble(out var ms) ? ms : 0),
            hasFailed && String(failed, "status") == "timedOut" ? "timed out" : null,
            status == "flaky" ? $"Flaky: passed on attempt {attempts.Count}. {message}" : status == "unexpected" ? message : null,
            status == "unexpected" && hasError ? String(error, "stack") : null,
            Guid.TryParse(session, out var id) ? id : null);
    }

    private static XElement LoadXml(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var stream = new MemoryStream(content.ToArray(), writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes,

                // Test output often holds control characters that XML does not allow.
                CheckCharacters = false,
            });
            return XDocument.Load(reader).Root!;
        }
        catch (XmlException ex)
        {
            throw new FormatException($"The file is not valid XML (line {ex.LineNumber}).", ex);
        }
    }

    /// <summary>A property named crosslab.session, or a line "crosslab-session: id" in the test's output.</summary>
    private static Guid? FindSession(XElement test)
    {
        var property = test.Descendants()
            .Where(e => e.Name.LocalName == "property" && Text(e, "name") is "crosslab.session" or "crosslab-session")
            .Select(e => Text(e, "value") ?? e.Value.Trim()).FirstOrDefault();
        return Guid.TryParse(property ?? SessionLine().Match(test.Value).Groups[1].Value, out var id) ? id : null;
    }

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static string? Text(XElement? element, string attribute) =>
        element?.Attribute(attribute)?.Value is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<JsonElement> Items(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : [];

    private static double? Milliseconds(string? seconds) =>
        double.TryParse(seconds, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var s) && s is >= 0 and < 1e7
            ? s * 1000
            : null;

    private static string? FirstLine(string? text) =>
        text?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);

    /// <summary>Removes terminal colours and the credentials that a WebDriver address or key would put into an error.</summary>
    private static string? Clean(string? text) =>
        text is null ? null : Secrets().Replace(Colours().Replace(text, string.Empty), m => m.Groups["scheme"].Value + (m.Groups["scheme"].Success ? "***@" : "***"));

    private static char FirstCharacter(ReadOnlySpan<byte> content)
    {
        foreach (var b in content.StartsWith(Encoding.UTF8.Preamble) ? content[3..] : content)
        {
            if (!char.IsWhiteSpace((char)b))
            {
                return (char)b;
            }
        }

        throw new FormatException("The file is empty.");
    }

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex Colours();

    [GeneratedRegex(@"(?<scheme>\b[a-z]{2,10}://)[^\s/@]+@|clk_[A-Za-z0-9_\-]{8,}|(?<=Bearer )[A-Za-z0-9_\-.]{12,}", RegexOptions.IgnoreCase)]
    private static partial Regex Secrets();

    [GeneratedRegex(@"crosslab[-. ]session\s*[:=]\s*([0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12})", RegexOptions.IgnoreCase)]
    private static partial Regex SessionLine();

    [GeneratedRegex(@"invalid session id|no such window|session (not found|is not running|deleted|terminated)|target (page, context or browser|closed)|browser has been closed|SessionNotCreated|session not created|instrumentation process (is not running|cannot be initialized)", RegexOptions.IgnoreCase)]
    private static partial Regex SessionLost();

    [GeneratedRegex(@"NoSuchElement|no such element|unable to locate element|element(\(s\))? not found|stale element|waiting for (locator|selector|get)|element could not be located|ElementNotInteractable|element not interactable", RegexOptions.IgnoreCase)]
    private static partial Regex NoElement();

    [GeneratedRegex(@"Assert|expect\(|\bexpected\b.*\b(but|actual|received|was)\b|Xunit\.Sdk|ComparisonFailure", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Asserted();

    [GeneratedRegex(@"ECONNREFUSED|ECONNRESET|ENOTFOUND|connection (refused|reset|closed|error)|ERR_(CONNECTION|NAME_NOT|INTERNET|PROXY|ADDRESS|TUNNEL)|could not start a new session|HttpRequestException|UnreachableBrowser|name or service not known", RegexOptions.IgnoreCase)]
    private static partial Regex Unreachable();

    [GeneratedRegex(@"time[d]?[ -]?out|TimeoutException", RegexOptions.IgnoreCase)]
    private static partial Regex TimedOut();
}
