using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Identity;

public enum AccessOutcome
{
    Anonymous,
    SignedIn,

    /// <summary>Credentials were presented and are not valid.</summary>
    Rejected,

    /// <summary>The actor does not belong to the requested organization.</summary>
    WrongOrganization,
}

/// <summary>Turns a presented credential into the <see cref="AccessContext"/> of the request.</summary>
public sealed class AccessResolver(
    AuthService auth,
    ApiKeyService apiKeys,
    IUserRepository users,
    IOrganizationRepository organizations,
    AccessContext access)
{
    public async Task<AccessOutcome> ResolveAsync(string? credential, Guid? requestedOrganization, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(credential))
        {
            return AccessOutcome.Anonymous;
        }

        return credential.StartsWith(ApiKeyService.Scheme, StringComparison.Ordinal)
            ? await ResolveKeyAsync(credential, requestedOrganization, cancellationToken).ConfigureAwait(false)
            : await ResolveUserAsync(credential, requestedOrganization, cancellationToken).ConfigureAwait(false);
    }

    private async Task<AccessOutcome> ResolveUserAsync(string token, Guid? requested, CancellationToken cancellationToken)
    {
        if (await auth.AuthenticateAsync(token, cancellationToken).ConfigureAwait(false) is not var (user, session))
        {
            return AccessOutcome.Rejected;
        }

        access.SignIn(user, session.Id, null, user.Email);
        if ((requested ?? user.DefaultOrganizationId) is not { } organizationId)
        {
            return AccessOutcome.SignedIn;
        }

        var member = await organizations.FindMemberAsync(organizationId, user.Id, cancellationToken).ConfigureAwait(false);
        if (member is null)
        {
            return requested is null ? AccessOutcome.SignedIn : AccessOutcome.WrongOrganization;
        }

        await EnterAsync(member, Permissions.For(member.Role), null, cancellationToken).ConfigureAwait(false);
        return AccessOutcome.SignedIn;
    }

    private async Task<AccessOutcome> ResolveKeyAsync(string presented, Guid? requested, CancellationToken cancellationToken)
    {
        if (await apiKeys.AuthenticateAsync(presented, cancellationToken).ConfigureAwait(false) is not { } key
            || await users.FindAsync(key.CreatedBy, cancellationToken).ConfigureAwait(false) is not { Status: UserStatus.Active } user
            || await organizations.FindMemberAsync(key.OrganizationId, key.CreatedBy, cancellationToken).ConfigureAwait(false) is not { } member)
        {
            return AccessOutcome.Rejected;
        }

        if (requested is { } organizationId && organizationId != key.OrganizationId)
        {
            return AccessOutcome.WrongOrganization;
        }

        access.SignIn(user, null, key.Id, $"{user.Email} (key {key.Name})");
        var current = Permissions.For(member.Role);
        await EnterAsync(member, key.Scopes.Where(current.Contains), key.ProjectId, cancellationToken).ConfigureAwait(false);
        return AccessOutcome.SignedIn;
    }

    private async Task EnterAsync(
        OrganizationMember member, IEnumerable<string> permissions, Guid? onlyProject, CancellationToken cancellationToken)
    {
        var all = Permissions.SeesAllProjects(member.Role);
        var projects = all
            ? []
            : await organizations.ListProjectIdsForUserAsync(member.OrganizationId, member.UserId, cancellationToken).ConfigureAwait(false);
        if (onlyProject is { } id)
        {
            projects = all || projects.Contains(id) ? [id] : [];
            all = false;
        }

        access.EnterOrganization(member.OrganizationId, member.Role, permissions, all, projects);
    }
}

/// <summary>
/// Holds the token that the first account must present, so that nobody else can claim a fresh installation.
/// Generated for the lifetime of the process if none is configured.
/// </summary>
public sealed class SetupGate(IOptions<AuthOptions> options)
{
    public bool IsGenerated { get; } = string.IsNullOrWhiteSpace(options.Value.SetupToken);

    public string Token { get; } =
        string.IsNullOrWhiteSpace(options.Value.SetupToken) ? NodeSecrets.Generate() : options.Value.SetupToken.Trim();

    public bool Accepts(string? presented) =>
        !string.IsNullOrEmpty(presented) && NodeSecrets.FixedTimeEquals(presented.Trim(), Token);
}

/// <summary>Account administration for the operator of the installation.</summary>
public sealed class UserAdminService(
    IUserRepository users,
    PasswordService passwords,
    AuditTrail audit,
    AccessContext access)
{
    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken) =>
        (await users.ListAsync(cancellationToken).ConfigureAwait(false)).Select(u => u.ToDto()).ToList();

    /// <summary>Disabling signs the account out everywhere and stops its API keys.</summary>
    public async Task<Result<UserDto>> SetStatusAsync(Guid id, SetUserStatusRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.TryParse<UserStatus>(request.Status, ignoreCase: true, out var status) || !Enum.IsDefined(status))
        {
            return Error.Invalid("status", "Status must be Active or Disabled.");
        }

        if (id == access.UserId)
        {
            return Error.Conflict("You cannot change the status of your own account.");
        }

        if (await users.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return Error.NotFound("The account");
        }

        user.SetStatus(status);
        if (status == UserStatus.Disabled)
        {
            await passwords.RevokeSignInsAsync(id, except: null, cancellationToken).ConfigureAwait(false);
        }

        audit.RecordFor(user.DefaultOrganizationId, "user.status", "user", id, status.ToString());
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return user.ToDto();
    }

    public async Task<Result<SecretLinkDto>> CreateResetLinkAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await users.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return Error.NotFound("The account");
        }

        var (link, expires) = await passwords.CreateLinkAsync(user, cancellationToken).ConfigureAwait(false);
        audit.RecordFor(user.DefaultOrganizationId, "user.reset-link", "user", id);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SecretLinkDto(link, expires, Emailed: false);
    }
}
