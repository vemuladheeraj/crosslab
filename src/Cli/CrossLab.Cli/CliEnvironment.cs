namespace CrossLab.Cli;

/// <summary>Everything the CLI takes from its surroundings, so tests can replace it.</summary>
internal sealed record CliEnvironment(
    TextWriter Out,
    TextWriter Error,
    TextReader Input,
    bool InputIsTerminal,
    Func<string, string?> Variable,
    string ConfigDirectory,
    HttpMessageHandler? Handler = null)
{
    public Setup.IMachine Machine { get; init; } = new Setup.LocalMachine();

    /// <summary>Where the search for an installation starts.</summary>
    public string WorkingDirectory { get; init; } = Directory.GetCurrentDirectory();

    /// <summary>Between two looks at something that takes a while.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(2);

    /// <returns>The answer, or the suggestion if the person just presses Enter.</returns>
    public string? Ask(string question, string? suggestion)
    {
        Error.Write(suggestion is null ? $"{question}: " : $"{question} [{suggestion}]: ");
        var answer = Input.ReadLine()?.Trim();
        return string.IsNullOrEmpty(answer) ? suggestion : answer;
    }

    /// <summary>False without a terminal: scripts have to say yes with an option.</summary>
    public bool Confirm(string question) =>
        InputIsTerminal && (Ask(question + " (y/n)", "n") ?? "n").StartsWith("y", StringComparison.OrdinalIgnoreCase);

    public static CliEnvironment FromProcess() => new(
        Console.Out,
        Console.Error,
        Console.In,
        !Console.IsInputRedirected,
        Environment.GetEnvironmentVariable,
        Environment.GetEnvironmentVariable("CROSSLAB_CONFIG_DIR") is { Length: > 0 } dir ? dir : DefaultConfigDirectory());

    /// <summary>%APPDATA%\CrossLab on Windows, $XDG_CONFIG_HOME/crosslab or ~/.config/crosslab elsewhere.</summary>
    private static string DefaultConfigDirectory() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrossLab")
            : Path.Combine(
                Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
                    ? xdg
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
                "crosslab");

    /// <summary>Reads a secret without showing it when a person types it.</summary>
    public string? ReadSecret(string prompt)
    {
        if (!InputIsTerminal)
        {
            return Input.ReadLine()?.Trim();
        }

        Error.Write(prompt);
        var secret = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Error.WriteLine();
                return secret.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                secret.Length = Math.Max(0, secret.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                secret.Append(key.KeyChar);
            }
        }
    }
}
