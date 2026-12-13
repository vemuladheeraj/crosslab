using System.Security.Cryptography;
using System.Text;

namespace CrossLab.Contracts.Sessions;

/// <summary>
/// Passwords protecting one browser container, derived from the session's runtime secret so that the
/// control plane and the node agree on them without sending them separately.
/// </summary>
public static class SessionSecrets
{
    public const string RouterUser = "crosslab";

    public static string RouterPassword(string runtimeSecret) => Derive(runtimeSecret, "router", 32);

    /// <summary>The VNC protocol only uses the first eight characters of a password.</summary>
    public static string VncPassword(string runtimeSecret) => Derive(runtimeSecret, "vnc", 8);

    private static string Derive(string secret, string purpose, int length)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(purpose));
        return Convert.ToHexString(hash)[..length];
    }
}
