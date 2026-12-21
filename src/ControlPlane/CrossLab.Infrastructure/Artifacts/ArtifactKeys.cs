using System.Text;
using CrossLab.Application.Sessions;

namespace CrossLab.Infrastructure.Artifacts;

/// <summary>The master keys. They encrypt only the random key inside each file, never the evidence itself.</summary>
internal sealed class ArtifactKeys
{
    public const int KeyBytes = 32;
    private static readonly char[] Separators = [',', ';', ' ', '\n', '\r', '\t'];

    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

    public ArtifactKeys(ArtifactOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrWhiteSpace(options.EncryptionKey))
        {
            CurrentId = Add(options.EncryptionKey, "Artifacts:EncryptionKey");
        }
        else if (options.RequireEncryption)
        {
            throw new InvalidOperationException("Artifacts:RequireEncryption is on, but Artifacts:EncryptionKey is not set.");
        }

        foreach (var key in options.PreviousEncryptionKeys.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            Add(key, "Artifacts:PreviousEncryptionKeys");
        }
    }

    /// <summary>Null when new files are not encrypted.</summary>
    public string? CurrentId { get; }

    public byte[]? Find(string id) => _keys.GetValueOrDefault(id);

    private string Add(string value, string setting)
    {
        // The message must never repeat the value.
        var parts = value.Trim().Split(':', 2);
        var key = new byte[KeyBytes];
        if (parts.Length != 2 || Encoding.UTF8.GetByteCount(parts[0]) is < 1 or > 32
            || !Convert.TryFromBase64String(parts[1], key, out var written) || written != KeyBytes)
        {
            throw new InvalidOperationException($"{setting} must be id:key with an id of 1 to 32 characters and a key of 32 bytes in base64.");
        }

        if (!_keys.TryAdd(parts[0], key))
        {
            throw new InvalidOperationException($"{setting} uses the key id '{parts[0]}' twice. Give every key its own id.");
        }

        return parts[0];
    }
}
