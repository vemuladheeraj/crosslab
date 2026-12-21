namespace CrossLab.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        return await new CliApp(CliEnvironment.FromProcess()).RunAsync(args, cancel.Token).ConfigureAwait(false);
    }
}
