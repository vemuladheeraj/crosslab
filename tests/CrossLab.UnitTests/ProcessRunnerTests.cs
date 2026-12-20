using System.Diagnostics;
using CrossLab.NodeAgent.Android;

namespace CrossLab.UnitTests;

/// <summary>Runs small tools that ship with Windows and Linux.</summary>
public sealed class ProcessRunnerTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static readonly (string File, string[] Arguments) Sleep = OperatingSystem.IsWindows()
        ? ("ping", ["-n", "60", "127.0.0.1"])
        : ("sleep", ["60"]);

    [Fact]
    public async Task Timeout_stops_the_process_and_is_distinguishable()
    {
        var watch = Stopwatch.StartNew();

        var result = await new ProcessRunner().RunAsync(
            Sleep.File, Sleep.Arguments, null, TimeSpan.FromMilliseconds(300), CancellationToken.None);

        Assert.Equal(IProcessRunner.TimedOutExitCode, result.ExitCode);
        Assert.True(watch.Elapsed < Long);
    }

    [Fact]
    public async Task Cancellation_stops_the_process_and_throws()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessRunner().RunAsync(Sleep.File, Sleep.Arguments, null, Long, cancellation.Token));

        Assert.True(watch.Elapsed < Long);
    }

    [Fact]
    public async Task Missing_executable_is_a_result_not_an_exception()
    {
        var result = await new ProcessRunner().RunAsync("crosslab-no-such-tool", [], null, Long, CancellationToken.None);

        Assert.Equal(IProcessRunner.NotStartedExitCode, result.ExitCode);
    }

    [Fact]
    public async Task Process_that_reads_input_gets_end_of_file()
    {
        var (file, arguments) = OperatingSystem.IsWindows() ? ("findstr", new[] { "x" }) : ("cat", []);

        var result = await new ProcessRunner().RunAsync(file, arguments, null, Long, CancellationToken.None);

        Assert.NotEqual(IProcessRunner.TimedOutExitCode, result.ExitCode);
    }

    [Fact]
    public async Task Extra_environment_variables_reach_the_process()
    {
        var (file, arguments) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "set", "CROSSLAB_TEST" })
            : ("printenv", ["CROSSLAB_TEST"]);

        var result = await new ProcessRunner().RunAsync(
            file, arguments, new Dictionary<string, string> { ["CROSSLAB_TEST"] = "hello" }, Long, CancellationToken.None);

        Assert.Contains("hello", result.Output, StringComparison.Ordinal);
    }
}
