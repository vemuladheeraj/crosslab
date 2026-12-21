namespace CrossLab.Cli;

/// <summary>
/// Words and <c>--name value</c> options. Kept deliberately small: the command set is fixed and a parser
/// library would be the CLI's only dependency besides the contracts.
/// </summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    private Arguments(List<string> words) => Words = words;

    public List<string> Words { get; }

    /// <summary>Everything after "--". Also at the end of <see cref="Words"/>.</summary>
    public IReadOnlyList<string> Rest { get; private set; } = [];

    /// <param name="flags">Options that take no value.</param>
    public static Arguments Parse(IReadOnlyList<string> args, ISet<string> flags)
    {
        var parsed = new Arguments([]);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                parsed.Rest = [.. args.Skip(i + 1)];
                parsed.Words.AddRange(parsed.Rest);
                break;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
            {
                parsed.Words.Add(arg);
                continue;
            }

            var name = arg[2..];
            string value;
            if (name.IndexOf('=', StringComparison.Ordinal) is var eq and > 0)
            {
                (name, value) = (name[..eq], name[(eq + 1)..]);
            }
            else if (flags.Contains(name))
            {
                value = "true";
            }
            else if (i + 1 < args.Count)
            {
                value = args[++i];
            }
            else
            {
                throw new CliException($"--{name} needs a value.", 2);
            }

            if (!parsed._options.TryGetValue(name, out var values))
            {
                parsed._options[name] = values = [];
            }

            values.Add(value);
        }

        return parsed;
    }

    public string? Option(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var values) ? values[^1] : null;
    }

    public IReadOnlyList<string> Options(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var values) ? values : [];
    }

    public bool Flag(string name) => Option(name) is "true" or "1" or "yes";

    public int? Number(string name) =>
        Option(name) is not { } text ? null
            : int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0
                ? n
                : throw new CliException($"--{name} must be a whole number.", 2);

    /// <summary>The word at a position, or an error naming what is missing.</summary>
    public string Word(int index, string what) =>
        index < Words.Count ? Words[index] : throw new CliException($"Give the {what}.", 2);

    /// <summary>Refuses options that the command did not read, so typos do not pass silently.</summary>
    public void RejectUnknown()
    {
        var unknown = _options.Keys.Where(k => !_used.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            throw new CliException($"Unknown option: {string.Join(", ", unknown.Select(u => "--" + u))}. See 'crosslab help'.", 2);
        }
    }
}

/// <summary>A problem to report in one line, without a stack trace.</summary>
internal sealed class CliException(string message, int exitCode = 1) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}
