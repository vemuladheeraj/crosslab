using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CrossLab.Api.Gateway;

/// <summary>
/// Short-lived, single-session tickets for the live viewer. Signed with a per-process key, so they
/// also stop working when the API restarts.
/// </summary>
internal sealed class ViewerTickets(TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public const string Vnc = "vnc";

    /// <param name="purpose">What the ticket opens. A ticket for one purpose is no good for another.</param>
    public (string Ticket, DateTimeOffset ExpiresAt) Issue(Guid sessionId, string purpose = Vnc)
    {
        var expires = clock.GetUtcNow().Add(Lifetime);
        var seconds = expires.ToUnixTimeSeconds();
        return ($"{seconds.ToString(CultureInfo.InvariantCulture)}.{Sign(sessionId, seconds, purpose)}", expires);
    }

    public bool IsValid(Guid sessionId, string? ticket, string purpose = Vnc)
    {
        var parts = ticket?.Split('.');
        if (parts is not { Length: 2 }
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds < clock.GetUtcNow().ToUnixTimeSeconds())
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(parts[1]), Encoding.ASCII.GetBytes(Sign(sessionId, seconds, purpose)));
    }

    private string Sign(Guid sessionId, long expires, string purpose) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{sessionId:N}:{expires}:{purpose}")));
}
