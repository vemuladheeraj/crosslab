using System.Security.Cryptography;
using System.Text;
using CrossLab.Domain.Nodes;

namespace CrossLab.Application.Nodes;

/// <summary>Generates and verifies per-node secrets. Secrets are 256-bit random values, so a SHA-256 hash is sufficient.</summary>
public static class NodeSecrets
{
    public static string Generate() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    public static bool Verify(string secret, string expectedHash)
    {
        ArgumentNullException.ThrowIfNull(expectedHash);
        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }

        return FixedTimeEquals(Hash(secret), expectedHash);
    }

    /// <summary>
    /// Checks a node's secret. Accepts a newly issued one too and then retires the old one, so callers must save.
    /// </summary>
    public static bool Authenticate(ExecutionNode node, string? secret, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.RevokedAt is not null || string.IsNullOrEmpty(secret))
        {
            return false;
        }

        if (Verify(secret, node.SecretHash))
        {
            return true;
        }

        if (node.PendingSecretHash is not { } pending || !Verify(secret, pending))
        {
            return false;
        }

        node.PromotePendingSecret(now);
        return true;
    }

    public static bool FixedTimeEquals(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }
}
