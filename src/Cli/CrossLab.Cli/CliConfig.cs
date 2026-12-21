using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrossLab.Cli;

/// <summary>What <c>crosslab login</c> remembers. Secrets are stored protected, never as plain text on Windows.</summary>
internal sealed class CliConfig
{
    public string? Url { get; set; }

    public Guid? OrganizationId { get; set; }

    public Guid? ProjectId { get; set; }

    /// <summary>A PEM file with a certificate authority to trust, for servers with a private one.</summary>
    public string? CaCertificate { get; set; }

    /// <summary><c>apikey</c> or <c>password</c>, which stores a refresh token.</summary>
    public string? CredentialKind { get; set; }

    public string? ProtectedSecret { get; set; }

    public string? ProtectedAccessToken { get; set; }

    public DateTimeOffset? AccessExpiresAt { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string PathIn(string directory) => Path.Combine(directory, "cli.json");

    public static CliConfig Load(string directory)
    {
        var path = PathIn(directory);
        if (!File.Exists(path))
        {
            return new CliConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<CliConfig>(File.ReadAllText(path), Json) ?? new CliConfig();
        }
        catch (JsonException)
        {
            throw new CliException($"{path} is damaged. Delete it and log in again.");
        }
    }

    public void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = PathIn(directory);
        var temporary = path + ".tmp";
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
        }
        else
        {
            // Readable by the user only, from the moment it exists.
            using var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            });
            stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, Json)));
        }

        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The credential in plain text. Never serialized: only the protected form is written.</summary>
    [JsonIgnore]
    public string? Secret
    {
        get => Unprotect(ProtectedSecret);
        set => ProtectedSecret = Protect(value);
    }

    [JsonIgnore]
    public string? AccessToken
    {
        get => Unprotect(ProtectedAccessToken);
        set => ProtectedAccessToken = Protect(value);
    }

    public void ForgetCredentials()
    {
        (CredentialKind, ProtectedSecret, ProtectedAccessToken, AccessExpiresAt) = (null, null, null, null);
    }

    private static readonly byte[] Entropy = "CrossLab CLI credential"u8.ToArray();

    private static string? Protect(string? value) =>
        value is null ? null
            : OperatingSystem.IsWindows() ? "dpapi:" + Convert.ToBase64String(ProtectWindows(Encoding.UTF8.GetBytes(value)))
            : "plain:" + value;

    private static string? Unprotect(string? value)
    {
        try
        {
            return value switch
            {
                null => null,
                _ when value.StartsWith("dpapi:", StringComparison.Ordinal) && OperatingSystem.IsWindows() =>
                    Encoding.UTF8.GetString(UnprotectWindows(Convert.FromBase64String(value["dpapi:".Length..]))),
                _ when value.StartsWith("plain:", StringComparison.Ordinal) => value["plain:".Length..],
                _ => null,
            };
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Copied from another account or machine.
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
