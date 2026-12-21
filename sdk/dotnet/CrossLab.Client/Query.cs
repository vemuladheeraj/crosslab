using System.Globalization;
using System.Text;

namespace CrossLab.Client;

/// <summary>Builds query strings; values that are null are left out.</summary>
internal static class Query
{
    public static string With(string path, params (string Name, object? Value)[] values)
    {
        var text = new StringBuilder(path);
        var separator = '?';
        foreach (var (name, value) in values)
        {
            var formatted = value switch
            {
                null => null,
                DateTimeOffset at => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };
            if (!string.IsNullOrEmpty(formatted))
            {
                text.Append(separator).Append(name).Append('=').Append(Uri.EscapeDataString(formatted));
                separator = '&';
            }
        }

        return text.ToString();
    }
}
