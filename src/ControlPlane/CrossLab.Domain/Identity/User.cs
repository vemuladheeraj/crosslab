namespace CrossLab.Domain.Identity;

public enum UserStatus
{
    Active = 0,
    Disabled = 1,
}

public sealed class User
{
    public const int MaxEmailLength = 254;
    public const int MaxNameLength = 100;

    /// <summary>Failed sign-ins in a row before the account is locked for a while.</summary>
    public const int LockoutThreshold = 5;

    private static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);

    private User()
    {
        Email = string.Empty;
        DisplayName = string.Empty;
        PasswordHash = string.Empty;
    }

    public Guid Id { get; private set; }

    /// <summary>Lower case; unique.</summary>
    public string Email { get; private set; }

    public string DisplayName { get; private set; }

    public string PasswordHash { get; private set; }

    public UserStatus Status { get; private set; }

    /// <summary>Operates this installation: manages accounts and shared nodes. Grants no access to tenant data.</summary>
    public bool IsPlatformAdmin { get; private set; }

    /// <summary>The organization used when a request does not name one.</summary>
    public Guid? DefaultOrganizationId { get; private set; }

    public int FailedLogins { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    public static User Create(string email, string displayName, string passwordHash, DateTimeOffset now, bool platformAdmin = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = NormalizeEmail(email),
            PasswordHash = passwordHash,
            CreatedAt = now,
            IsPlatformAdmin = platformAdmin,
        };
        user.Rename(displayName);
        return user;
    }

#pragma warning disable CA1308 // Addresses are stored and shown in lower case.
    public static string NormalizeEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        return email.Trim().ToLowerInvariant();
    }
#pragma warning restore CA1308

    public void Rename(string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(displayName.Trim().Length, MaxNameLength);
        DisplayName = displayName.Trim();
    }

    public void SetPasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }

    /// <summary>A completed reset proves control of the account, so a lockout no longer protects anything.</summary>
    public void ClearLockout()
    {
        FailedLogins = 0;
        LockedUntil = null;
    }

    public bool IsLocked(DateTimeOffset now) => LockedUntil > now;

    /// <summary>Locks for one minute after the threshold, doubling with every further failure.</summary>
    public void RecordFailedLogin(DateTimeOffset now)
    {
        FailedLogins++;
        if (FailedLogins >= LockoutThreshold)
        {
            var minutes = Math.Pow(2, Math.Min(FailedLogins - LockoutThreshold, 10));
            LockedUntil = now + TimeSpan.FromMinutes(Math.Min(minutes, MaxLockout.TotalMinutes));
        }
    }

    public void RecordLogin(DateTimeOffset now)
    {
        ClearLockout();
        LastLoginAt = now;
    }

    public void SetStatus(UserStatus status) => Status = status;

    public void SetPlatformAdmin(bool value) => IsPlatformAdmin = value;

    public void SetDefaultOrganization(Guid? organizationId) => DefaultOrganizationId = organizationId;
}

/// <summary>
/// One signed-in client. Holds hashes of the current access and refresh tokens; the refresh token changes on
/// every use, and presenting an already used one revokes the whole session.
/// </summary>
public sealed class AuthSession
{
    public const int MaxClientLength = 200;

    private AuthSession()
    {
        AccessTokenHash = string.Empty;
        RefreshTokenHash = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string AccessTokenHash { get; private set; }

    public DateTimeOffset AccessExpiresAt { get; private set; }

    public string RefreshTokenHash { get; private set; }

    public string? PreviousRefreshTokenHash { get; private set; }

    public DateTimeOffset RefreshedAt { get; private set; }

    /// <summary>Moves forward on use, up to <see cref="AbsoluteExpiresAt"/>.</summary>
    public DateTimeOffset RefreshExpiresAt { get; private set; }

    public DateTimeOffset AbsoluteExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? Client { get; private set; }

    public string? IpAddress { get; private set; }

    /// <summary>Optimistic concurrency token: two parallel refreshes cannot both rotate.</summary>
    public int Version { get; private set; }

    public static AuthSession Start(
        Guid userId, string accessHash, string refreshHash, TimeSpan accessLifetime, TimeSpan refreshLifetime,
        TimeSpan absoluteLifetime, string? client, string? ipAddress, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AccessTokenHash = accessHash,
            RefreshTokenHash = refreshHash,
            AccessExpiresAt = now + accessLifetime,
            RefreshExpiresAt = now + refreshLifetime,
            AbsoluteExpiresAt = now + absoluteLifetime,
            RefreshedAt = now,
            CreatedAt = now,
            Client = client is { Length: > MaxClientLength } ? client[..MaxClientLength] : client,
            IpAddress = ipAddress,
        };

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < RefreshExpiresAt && now < AbsoluteExpiresAt;

    public bool AcceptsAccess(DateTimeOffset now) => IsActive(now) && now < AccessExpiresAt;

    public void Rotate(string accessHash, string refreshHash, TimeSpan accessLifetime, TimeSpan refreshLifetime, DateTimeOffset now)
    {
        PreviousRefreshTokenHash = RefreshTokenHash;
        AccessTokenHash = accessHash;
        RefreshTokenHash = refreshHash;
        AccessExpiresAt = now + accessLifetime;
        RefreshExpiresAt = now + refreshLifetime;
        RefreshedAt = now;
        Version++;
    }

    public void Revoke(DateTimeOffset now)
    {
        RevokedAt ??= now;
        Version++;
    }
}

/// <summary>A single-use password reset link. Only the hash of its secret is stored.</summary>
public sealed class PasswordReset
{
    private PasswordReset() => TokenHash = string.Empty;

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public static PasswordReset Create(Guid userId, string tokenHash, DateTimeOffset expiresAt) =>
        new() { Id = Guid.NewGuid(), UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt };

    public bool IsUsable(DateTimeOffset now) => UsedAt is null && now < ExpiresAt;

    public void Use(DateTimeOffset now) => UsedAt = now;
}
