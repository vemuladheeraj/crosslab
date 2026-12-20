using System.Text.RegularExpressions;

namespace CrossLab.NodeAgent.Android;

/// <summary>Removes host paths, which usually contain the user name, from text sent to the control plane.</summary>
internal static partial class AndroidLogRedactor
{
    public static string Redact(string text) => AbsolutePath().Replace(text, "<path>");

    /// <summary>
    /// A drive, UNC or rooted path up to the next quote, comma or line end. Deliberately greedy: folder names
    /// may contain spaces, and losing the rest of a log line is better than leaking part of a path.
    /// </summary>
    [GeneratedRegex("""(?:(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\|(?<![\w.:<>/\\-])/(?=[\w.~-]+/))[^'"\r\n,;|]*""")]
    private static partial Regex AbsolutePath();
}
