using System.Text;

namespace CrossLab.NodeAgent.Android;

/// <summary>Reads the simple <c>key=value</c> files used by the SDK and AVDs. Values are never expanded or executed.</summary>
internal static class KeyValueFile
{
    private const int MaxBytes = 256 * 1024;

    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is implausibly large.</exception>
    public static IReadOnlyDictionary<string, string> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxBytes)
        {
            throw new InvalidDataException("The configuration file is too large.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0 && line[0] != '#')
            {
                values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        return values;
    }
}
