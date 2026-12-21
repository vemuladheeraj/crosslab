using System.Text;
using CrossLab.Application.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.UnitTests;

public sealed class TestReportParserTests
{
    private const string Session = "0198c0de-1111-7222-8333-444455556666";

    private static (string Format, IReadOnlyList<TestResult> Results) Parse(string text, string? format = null) =>
        TestReportParser.Parse(Encoding.UTF8.GetBytes(text), format);

    [Fact]
    public void JUnit_keeps_outcomes_durations_and_the_session_id()
    {
        var (format, results) = Parse($"""
            <?xml version="1.0"?>
            <testsuites><testsuite name="shop" tests="4">
              <testcase classname="shop.Cart" name="adds" time="1.5"><properties><property name="crosslab.session" value="{Session}"/></properties></testcase>
              <testcase classname="shop.Cart" name="pays" time="0.25"><failure type="java.lang.AssertionError" message="expected 3 but was 2">at Cart.java:4</failure></testcase>
              <testcase classname="shop.Cart" name="breaks"><error type="org.openqa.selenium.NoSuchElementException">Unable to locate element: #x</error></testcase>
              <testcase name="later"><skipped message="not yet"/><system-out>crosslab-session: {Session}</system-out></testcase>
            </testsuite></testsuites>
            """);

        Assert.Equal("junit", format);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Failed, TestOutcome.Skipped], results.Select(r => r.Outcome));
        Assert.Equal((1500.0, Guid.Parse(Session)), (results[0].DurationMs!.Value, results[0].SessionId!.Value));
        Assert.Equal((FailureCategory.Assertion, "expected 3 but was 2"), (results[1].Category!.Value, results[1].Message));
        Assert.Equal((FailureCategory.ElementNotFound, "Unable to locate element: #x"), (results[2].Category!.Value, results[2].Message));
        Assert.Equal(("shop", "not yet", Guid.Parse(Session)), (results[3].Suite, results[3].Message, results[3].SessionId!.Value));
        Assert.Null(results[3].Category);
        Assert.Null(results[2].DurationMs);
    }

    [Fact]
    public void NUnit_reports_inconclusive_as_other_not_as_passed()
    {
        var (format, results) = Parse("""
            <test-run id="2"><test-suite fullname="Shop.Tests"><test-case name="A" classname="Shop.Tests.Cart" result="Passed" duration="0.5"/>
            <test-case name="B" classname="Shop.Tests.Cart" result="Failed"><failure><message><![CDATA[  Expected: 1
            But was: 2]]></message><stack-trace>at B()</stack-trace></failure></test-case>
            <test-case name="C" result="Inconclusive"/><test-case name="D" result="Skipped"><reason><message>later</message></reason></test-case></test-suite></test-run>
            """);

        Assert.Equal("nunit", format);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Other, TestOutcome.Skipped], results.Select(r => r.Outcome));
        Assert.Equal((FailureCategory.Assertion, "at B()"), (results[1].Category!.Value, results[1].Details));
        Assert.Equal(("Shop.Tests", "later"), (results[2].Suite, results[3].Message));
    }

    [Fact]
    public void Trx_uses_class_names_and_counts_data_rows_once()
    {
        var (format, results) = Parse($"""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
              <UnitTestResult testId="1" testName="Shop.Cart.Adds" outcome="Passed" duration="00:00:01.5000000"><Output><StdOut>crosslab-session: {Session}</StdOut></Output></UnitTestResult>
              <UnitTestResult testId="2" testName="Rows" outcome="Failed"><InnerResults><UnitTestResult testId="2" testName="Rows (1)" outcome="Failed" duration="00:00:00.1">
                <Output><ErrorInfo><Message>OpenQA.Selenium.WebDriverTimeoutException: Timed out after 5 seconds</Message></ErrorInfo></Output></UnitTestResult></InnerResults></UnitTestResult>
              <UnitTestResult testId="3" testName="Later" outcome="NotExecuted"/>
            </Results><TestDefinitions><UnitTest id="1"><TestMethod className="Shop.Cart" name="Adds"/></UnitTest></TestDefinitions></TestRun>
            """);

        Assert.Equal("trx", format);
        Assert.Equal(["Adds", "Rows (1)", "Later"], results.Select(r => r.Name));
        Assert.Equal(("Shop.Cart", 1500.0, Guid.Parse(Session)), (results[0].Suite, results[0].DurationMs!.Value, results[0].SessionId!.Value));
        Assert.Equal((TestOutcome.Failed, FailureCategory.Timeout), (results[1].Outcome, results[1].Category!.Value));
        Assert.Equal(TestOutcome.Skipped, results[2].Outcome);
    }

    [Fact]
    public void Playwright_marks_flaky_tests_and_strips_colours_and_credentials()
    {
        var (format, results) = Parse("""
            {"suites":[{"title":"cart.spec.ts","specs":[],"suites":[{"title":"cart","specs":[
              {"title":"flaky","tests":[{"projectName":"chromium","status":"flaky","annotations":[{"type":"crosslab-session","description":"0198c0de-1111-7222-8333-444455556666"}],
                "results":[{"status":"failed","duration":10,"error":{"message":"boom"}},{"status":"passed","duration":5}]}]},
              {"title":"bad","tests":[{"projectName":"chromium","status":"unexpected","results":[{"status":"failed","duration":7,
                "error":{"message":"\u001b[31mTimeout waiting for locator('#a')\u001b[39m at wss://user:secret@host/x key clk_abcdefghijkl","stack":"s"}}]}]},
              {"title":"off","tests":[{"projectName":"chromium","status":"skipped","results":[]}]}]}]}]}
            """);

        Assert.Equal("playwright", format);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Skipped], results.Select(r => r.Outcome));
        Assert.StartsWith("Flaky: passed on attempt 2", results[0].Message, StringComparison.Ordinal);
        Assert.Equal((15.0, Guid.Parse(Session)), (results[0].DurationMs!.Value, results[0].SessionId!.Value));
        Assert.Equal("Timeout waiting for locator('#a') at wss://***@host/x key ***", results[1].Message);
        Assert.Equal((FailureCategory.ElementNotFound, "cart.spec.ts › cart [chromium]"), (results[1].Category!.Value, results[1].Suite));
    }

    [Theory]
    [InlineData("", null, "empty")]
    [InlineData("<a/>", null, "not the start")]
    [InlineData("<testsuite", null, "not valid XML")]
    [InlineData("{\"a\":1}", null, "suites")]
    [InlineData("{", null, "not valid Playwright")]
    [InlineData("<testsuite/>", "trx", "is a junit report")]
    [InlineData("<testsuite/>", "csv", "Unknown format")]
    [InlineData("<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///etc/passwd'>]><testsuite><testcase name='&e;'/></testsuite>", null, "not valid XML")]
    public void Anything_else_is_refused_with_a_reason(string text, string? format, string expected) =>
        Assert.Contains(expected, Assert.Throws<FormatException>(() => Parse(text, format)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("invalid session id: browser has closed", FailureCategory.Session)]
    [InlineData("net::ERR_CONNECTION_REFUSED at http://x", FailureCategory.Connection)]
    [InlineData("Test timed out after 30 s", FailureCategory.Timeout)]
    [InlineData("NullReferenceException", FailureCategory.Unknown)]
    public void Failures_are_grouped_by_their_text(string text, FailureCategory expected) =>
        Assert.Equal(expected, TestReportParser.Categorize(text));
}
