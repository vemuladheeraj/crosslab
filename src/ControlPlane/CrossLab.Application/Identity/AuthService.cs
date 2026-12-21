using System.Net.Mail;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Identity;

public sealed record ClientInfo(string? UserAgent, string? IpAddress);

public sealed record SignIn(User User, AuthSession Session, string AccessToken, string RefreshToken);

/// <summary>Accounts and sign-in sessions. Passwords live in <see cref="PasswordService"/>.</summary>
public sealed class AuthService(
    IUserRepository users,
    IOrganizationRepository organizations,
    InvitationService invitations,
    IPasswordHasher hasher,
    SetupGate setup,
    AuditTrail audit,
    AccessContext access,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    /// <summary>
    /// Two browser tabs can send the same refresh token at once. The slower one is told to retry with the new
    /// cookie instead of being treated as a thief.
    /// </summary>
    private static readonly TimeSpan RefreshRaceWindow = TimeSpan.FromSeconds(20);

    private static readonly Error BadCredentials = new(ErrorKind.Unauthorized, "The email address or password is wrong.");
    private static readonly Error SessionEnded = new(ErrorKind.Unauthorized, "Your session has ended. Sign in again.");
    private static readonly Error JustRefreshed = Error.Conflict("The session was just refreshed. Try again.");

    private readonly AuthOptions _options = options.Value;

    public async Task<AuthStatusDto> GetStatusAsync(CancellationToken cancellationToken) => new(
        !await users.AnyAsync(cancellationToken).ConfigureAwait(false),
        _options.Registration.ToString(),
        _options.MinPasswordLength);

    public async Task<Result<SignIn>> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);
        if (!TryNormalizeEmail(request.Email, out var email))
        {
            return Error.Invalid("email", "Enter a valid email address.");
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > User.MaxNameLength)
        {
            return Error.Invalid("displayName", $"Enter a name of at most {User.MaxNameLength} characters.");
        }

        if (PasswordPolicy.Check(request.Password, email, _options.MinPasswordLength) is { } weakness)
        {
            return Error.Invalid("password", weakness);
        }

        var isFirst = !await users.AnyAsync(cancellationToken).ConfigureAwait(false);
        Invitation? invitation = null;
        if (isFirst)
        {
            if (!setup.Accepts(request.SetupToken))
            {
                return Error.Forbidden("The first account needs the setup token. It is in the API's configuration or log.");
            }
        }
        else if (!string.IsNullOrWhiteSpace(request.InvitationToken))
        {
            var found = await invitations.FindPendingAsync(request.InvitationToken, cancellationToken).ConfigureAwait(false);
            if (found.Error is not null)
            {
                return found.Error;
            }

            invitation = found.Value!;
            if (invitation.Email != email)
            {
                return Error.Invalid("email", "Use the email address the invitation was sent to.");
            }
        }
        else if (_options.Registration != RegistrationMode.Open)
        {
            return Error.Forbidden("You need an invitation to create an account here.");
        }

        if (await users.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false) is not null)
        {
            return Error.Conflict("An account with this email address already exists. Sign in instead.");
        }

        var now = clock.GetUtcNow();
        var user = User.Create(email, request.DisplayName, hasher.Hash(request.Password), now, platformAdmin: isFirst);
        users.Add(user);
        access.SignIn(user, null, null, user.Email);

        if (invitation is not null)
        {
            await invitations.JoinAsync(invitation, user, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await AddOwnOrganizationAsync(user, isFirst, request.OrganizationName, now, cancellationToken).ConfigureAwait(false);
        }

        audit.RecordFor(user.DefaultOrganizationId, "user.register", "user", user.Id);
        return await StartSessionAsync(user, client, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<SignIn>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);
        var now = clock.GetUtcNow();
        var password = request.Password is { Length: <= PasswordPolicy.MaxLength } ? request.Password : string.Empty;
        var user = TryNormalizeEmail(request.Email, out var email)
            ? await users.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false)
            : null;

        // An unknown or locked account gets the same answer, after the same work, as a wrong password:
        // neither the text nor the response time reveals which addresses exist.
        if (user is null || user.IsLocked(now))
        {
            _ = hasher.Hash(password);
            return BadCredentials;
        }

        if (!hasher.Verify(user.PasswordHash, password, out var needsRehash))
        {
            user.RecordFailedLogin(now);
            if (user.IsLocked(now))
            {
                audit.RecordFor(user.DefaultOrganizationId, "user.locked", "user", user.Id, $"{user.FailedLogins} failed sign-ins");
            }

            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return BadCredentials;
        }

        if (user.Status != UserStatus.Active)
        {
            return Error.Forbidden("This account is disabled. Ask an administrator.");
        }

        if (needsRehash)
        {
            user.SetPasswordHash(hasher.Hash(password));
        }

        user.RecordLogin(now);
        access.SignIn(user, null, null, user.Email);
        audit.RecordFor(user.DefaultOrganizationId, "user.login", "user", user.Id);
        return await StartSessionAsync(user, client, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Exchanges a refresh token for new tokens. A token seen twice means it was copied: the sign-in is revoked.</summary>
    public async Task<Result<SignIn>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return SessionEnded;
        }

        var now = clock.GetUtcNow();
        var hash = NodeSecrets.Hash(refreshToken);
        var session = await users.FindSessionByRefreshHashAsync(hash, cancellationToken).ConfigureAwait(false);
        if (session is null || !session.IsActive(now))
        {
            return SessionEnded;
        }

        if (session.RefreshTokenHash != hash)
        {
            if (now - session.RefreshedAt < RefreshRaceWindow)
            {
                return JustRefreshed;
            }

            session.Revoke(now);
            audit.RecordFor(
                null, "user.refresh-reuse", "user", session.UserId,
                "A used refresh token was presented again; the sign-in was revoked.");
            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return SessionEnded;
        }

        var user = await users.FindAsync(session.UserId, cancellationToken).ConfigureAwait(false);
        if (user is not { Status: UserStatus.Active })
        {
            return SessionEnded;
        }

        var (accessToken, newRefreshToken) = (NodeSecrets.Generate(), NodeSecrets.Generate());
        session.Rotate(
            NodeSecrets.Hash(accessToken), NodeSecrets.Hash(newRefreshToken),
            TimeSpan.FromMinutes(_options.AccessTokenMinutes), TimeSpan.FromDays(_options.RefreshTokenDays), now);
        try
        {
            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return JustRefreshed;
        }

        return new SignIn(user, session, accessToken, newRefreshToken);
    }

    public async Task LogoutAsync(string? accessToken, string? refreshToken, CancellationToken cancellationToken)
    {
        var session = string.IsNullOrWhiteSpace(refreshToken)
            ? null
            : await users.FindSessionByRefreshHashAsync(NodeSecrets.Hash(refreshToken), cancellationToken).ConfigureAwait(false);
        if (session is null && !string.IsNullOrWhiteSpace(accessToken))
        {
            session = await users.FindSessionByAccessHashAsync(NodeSecrets.Hash(accessToken), cancellationToken).ConfigureAwait(false);
        }

        if (session is not null)
        {
            session.Revoke(clock.GetUtcNow());
            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<(User User, AuthSession Session)?> AuthenticateAsync(string accessToken, CancellationToken cancellationToken)
    {
        var session = await users.FindSessionByAccessHashAsync(NodeSecrets.Hash(accessToken), cancellationToken).ConfigureAwait(false);
        if (session is null || !session.AcceptsAccess(clock.GetUtcNow()))
        {
            return null;
        }

        var user = await users.FindAsync(session.UserId, cancellationToken).ConfigureAwait(false);
        return user is { Status: UserStatus.Active } ? (user, session) : null;
    }

    public async Task<Result<UserDto>> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await users.FindAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        if (request.DisplayName is { } name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > User.MaxNameLength)
            {
                return Error.Invalid("displayName", $"Enter a name of at most {User.MaxNameLength} characters.");
            }

            user!.Rename(name);
        }

        if (request.DefaultOrganizationId is { } organizationId)
        {
            if (await organizations.FindMemberAsync(organizationId, user!.Id, cancellationToken).ConfigureAwait(false) is null)
            {
                return Error.NotFound("The organization");
            }

            user.SetDefaultOrganization(organizationId);
        }

        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return user!.ToDto();
    }

    public async Task<IReadOnlyList<AuthSessionDto>> ListSessionsAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var all = await users.ListSessionsAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        return all.Where(s => s.IsActive(now))
            .OrderByDescending(s => s.RefreshedAt)
            .Select(s => new AuthSessionDto(
                s.Id, s.Client, s.IpAddress, s.CreatedAt, s.RefreshedAt,
                s.RefreshExpiresAt < s.AbsoluteExpiresAt ? s.RefreshExpiresAt : s.AbsoluteExpiresAt,
                s.Id == access.AuthSessionId))
            .ToList();
    }

    public async Task<Result<Done>> RevokeSessionAsync(Guid id, CancellationToken cancellationToken)
    {
        var all = await users.ListSessionsAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        if (all.FirstOrDefault(s => s.Id == id) is not { } session)
        {
            return Error.NotFound("The sign-in");
        }

        session.Revoke(clock.GetUtcNow());
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    public static bool TryNormalizeEmail(string? value, out string email)
    {
        email = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > User.MaxEmailLength
            || !MailAddress.TryCreate(value.Trim(), out var parsed) || parsed.Address != value.Trim())
        {
            return false;
        }

        email = User.NormalizeEmail(value);
        return true;
    }

    private async Task AddOwnOrganizationAsync(
        User user, bool isFirst, string? name, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The first account takes over whatever existed before accounts did.
        var organization = isFirst
            ? await organizations.FindAsync(Organization.DefaultId, cancellationToken).ConfigureAwait(false)
            : null;
        var chosen = string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(name.Trim().Length, Organization.MaxNameLength)];
        if (organization is null)
        {
            var fallback = $"{user.DisplayName}'s team";
            organization = Organization.Create(chosen ?? fallback[..Math.Min(fallback.Length, Organization.MaxNameLength)], now);
            organizations.Add(organization);
            organizations.Add(Project.Create(organization.Id, "Default", null, null, now));
        }
        else if (chosen is not null)
        {
            organization.Rename(chosen);
        }

        organizations.Add(OrganizationMember.Create(organization.Id, user.Id, OrganizationRole.Owner, now));
        user.SetDefaultOrganization(organization.Id);
    }

    private async Task<SignIn> StartSessionAsync(User user, ClientInfo client, CancellationToken cancellationToken)
    {
        var (accessToken, refreshToken) = (NodeSecrets.Generate(), NodeSecrets.Generate());
        var session = AuthSession.Start(
            user.Id, NodeSecrets.Hash(accessToken), NodeSecrets.Hash(refreshToken),
            TimeSpan.FromMinutes(_options.AccessTokenMinutes), TimeSpan.FromDays(_options.RefreshTokenDays),
            TimeSpan.FromDays(_options.MaxSessionDays), client.UserAgent, client.IpAddress, clock.GetUtcNow());
        users.Add(session);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SignIn(user, session, accessToken, refreshToken);
    }
}
