using System.Collections.Frozen;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Identity;

/// <summary>Length over composition rules, as NIST SP 800-63B recommends, plus the most guessable choices.</summary>
public static class PasswordPolicy
{
    public const int MaxLength = 128;

    private static readonly FrozenSet<string> Common = new[]
    {
        "password", "passwort", "qwerty", "qwertyuiop", "letmein", "welcome", "admin", "administrator", "crosslab",
        "changeme", "iloveyou", "monkey", "dragon", "football", "secret",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <returns>What is wrong with the password, or null.</returns>
    public static string? Check(string? password, string email, int minLength)
    {
        ArgumentNullException.ThrowIfNull(email);
        if (password is null || password.Length < minLength)
        {
            return $"Use at least {minLength} characters.";
        }

        if (password.Length > MaxLength)
        {
            return $"Use at most {MaxLength} characters.";
        }

        if (password.Distinct().Count() < 5)
        {
            return "Use more different characters.";
        }

        // "Password12345!" is a common word with decoration.
        var letters = new string(password.Where(char.IsLetter).ToArray());
        var account = email.Split('@')[0];
        return Common.Contains(letters)
            || Common.Any(c => letters.Length > 0 && letters.Replace(c, string.Empty, StringComparison.OrdinalIgnoreCase).Length == 0)
            || (account.Length >= 4 && password.Contains(account, StringComparison.OrdinalIgnoreCase))
            ? "This password is too easy to guess."
            : null;
    }
}

/// <summary>Changing a known password and recovering a forgotten one. Both end other sign-ins.</summary>
public sealed class PasswordService(
    IUserRepository users,
    IPasswordHasher hasher,
    IMailSender mail,
    AuditTrail audit,
    AccessContext access,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    private readonly AuthOptions _options = options.Value;

    public async Task<Result<Done>> ChangeAsync(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var user = (await users.FindAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false))!;
        if (user.IsLocked(now) || !hasher.Verify(user.PasswordHash, request.CurrentPassword ?? string.Empty, out _))
        {
            user.RecordFailedLogin(now);
            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Error.Invalid("currentPassword", "The current password is wrong.");
        }

        if (PasswordPolicy.Check(request.NewPassword, user.Email, _options.MinPasswordLength) is { } weakness)
        {
            return Error.Invalid("newPassword", weakness);
        }

        user.SetPasswordHash(hasher.Hash(request.NewPassword));
        user.ClearLockout();
        await RevokeSignInsAsync(user.Id, except: access.AuthSessionId, cancellationToken).ConfigureAwait(false);
        audit.Record("user.password-change", "user", user.Id);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    /// <summary>
    /// Emails a reset link if mail is configured. The answer never says whether the account exists. Without mail,
    /// the operator of the installation hands out the link instead (<see cref="UserAdminService.CreateResetLinkAsync"/>).
    /// </summary>
    public async Task RequestResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!mail.IsConfigured
            || !AuthService.TryNormalizeEmail(request.Email, out var email)
            || await users.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false) is not { Status: UserStatus.Active } user)
        {
            return;
        }

        var (link, expires) = await CreateLinkAsync(user, cancellationToken).ConfigureAwait(false);
        audit.RecordFor(user.DefaultOrganizationId, "user.reset-requested", "user", user.Id);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        mail.Queue(
            user.Email,
            "Reset your CrossLab password",
            $"Open this link to choose a new password. It works once, until {expires:u}.\n\n{link}\n\nIf you did not ask for this, ignore this message.");
    }

    public async Task<Result<Done>> ResetAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var reset = string.IsNullOrWhiteSpace(request.Token)
            ? null
            : await users.FindResetAsync(NodeSecrets.Hash(request.Token.Trim()), cancellationToken).ConfigureAwait(false);
        var user = reset?.IsUsable(now) == true
            ? await users.FindAsync(reset.UserId, cancellationToken).ConfigureAwait(false)
            : null;
        if (user is not { Status: UserStatus.Active })
        {
            return Error.Invalid("token", "This reset link is no longer valid. Request a new one.");
        }

        if (PasswordPolicy.Check(request.NewPassword, user.Email, _options.MinPasswordLength) is { } weakness)
        {
            return Error.Invalid("newPassword", weakness);
        }

        reset!.Use(now);
        user.SetPasswordHash(hasher.Hash(request.NewPassword));
        user.ClearLockout();
        await RevokeSignInsAsync(user.Id, except: null, cancellationToken).ConfigureAwait(false);
        audit.RecordFor(user.DefaultOrganizationId, "user.password-reset", "user", user.Id);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    /// <summary>A new link replaces older ones. The caller saves.</summary>
    internal async Task<(string Link, DateTimeOffset ExpiresAt)> CreateLinkAsync(User user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var old in await users.ListResetsAsync(user.Id, cancellationToken).ConfigureAwait(false))
        {
            old.Use(now);
        }

        var token = NodeSecrets.Generate();
        var reset = PasswordReset.Create(user.Id, NodeSecrets.Hash(token), now.AddMinutes(_options.PasswordResetMinutes));
        users.Add(reset);

        // After '#', so the token is never sent to a server as part of a URL.
        return (new Uri(_options.DashboardUrl, $"#/reset/{token}").AbsoluteUri, reset.ExpiresAt);
    }

    /// <summary>The caller saves.</summary>
    internal async Task RevokeSignInsAsync(Guid userId, Guid? except, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var session in await users.ListSessionsAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            if (session.Id != except && session.RevokedAt is null)
            {
                session.Revoke(now);
            }
        }
    }
}
