using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Identity;

public sealed class InvitationService(
    IOrganizationRepository organizations,
    IUserRepository users,
    IMailSender mail,
    AuditTrail audit,
    AccessContext access,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    private const int MaxPending = 200;

    private static readonly Error NotValid = Error.Invalid("token", "This invitation is no longer valid. Ask for a new one.");

    public async Task<IReadOnlyList<InvitationDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await organizations.ListInvitationsAsync(cancellationToken).ConfigureAwait(false);
        return all.Select(ToDto).ToList();
    }

    public async Task<Result<CreateInvitationResponse>> CreateAsync(CreateInvitationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var organizationId = access.RequiredOrganizationId;
        if (!AuthService.TryNormalizeEmail(request.Email, out var email))
        {
            return Error.Invalid("email", "Enter a valid email address.");
        }

        if (!RoleRules.TryParse(request.Role, out var role))
        {
            return Error.Invalid("role", RoleRules.Expected);
        }

        if (!RoleRules.MayAssign(access.Role, role))
        {
            return Error.Forbidden("You cannot invite somebody with a higher role than your own.");
        }

        var projects = await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false);
        var projectIds = request.ProjectIds ?? projects.Where(p => p.ArchivedAt is null).Select(p => p.Id).ToList();
        if (projectIds.Any(id => projects.All(p => p.Id != id)))
        {
            return Error.Invalid("projectIds", "Unknown project.");
        }

        var now = clock.GetUtcNow();
        var existing = await users.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false);
        if (existing is not null
            && await organizations.FindMemberAsync(organizationId, existing.Id, cancellationToken).ConfigureAwait(false) is not null)
        {
            return Error.Conflict("This person is already a member.");
        }

        var all = await organizations.ListInvitationsAsync(cancellationToken).ConfigureAwait(false);
        if (all.Count(i => i.IsPending(now)) >= MaxPending)
        {
            return new Error(ErrorKind.LimitReached, "Too many invitations are open. Revoke some first.");
        }

        // A new invitation replaces an open one, so an old link cannot grant an outdated role.
        foreach (var previous in all.Where(i => i.Email == email && i.IsPending(now)))
        {
            previous.Revoke(now);
        }

        var token = NodeSecrets.Generate();
        var invitation = Invitation.Create(
            organizationId, email, role, projectIds, NodeSecrets.Hash(token), access.UserId!.Value,
            TimeSpan.FromDays(options.Value.InvitationDays), now);
        organizations.Add(invitation);
        audit.Record("member.invite", "invitation", invitation.Id, $"{email} as {role}");
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var url = new Uri(options.Value.DashboardUrl, $"#/invite/{token}").AbsoluteUri;
        if (mail.IsConfigured)
        {
            var organization = await organizations.FindAsync(organizationId, cancellationToken).ConfigureAwait(false);
            mail.Queue(
                email,
                $"Join {organization?.Name} on CrossLab",
                $"{access.ActorName} invited you to {organization?.Name} as {role}. The link works once, until {invitation.ExpiresAt:u}.\n\n{url}");
        }

        return new CreateInvitationResponse(ToDto(invitation), new SecretLinkDto(url, invitation.ExpiresAt, mail.IsConfigured));
    }

    public async Task<Result<Done>> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await organizations.FindInvitationAsync(id, cancellationToken).ConfigureAwait(false) is not { } invitation)
        {
            return Error.NotFound("The invitation");
        }

        invitation.Revoke(clock.GetUtcNow());
        audit.Record("member.invite-revoke", "invitation", id, invitation.Email);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    public async Task<Result<InvitationPreviewDto>> PreviewAsync(string? token, CancellationToken cancellationToken)
    {
        var found = await FindPendingAsync(token, cancellationToken).ConfigureAwait(false);
        if (found.Value is not { } invitation)
        {
            return found.Error!;
        }

        var organization = await organizations.FindAsync(invitation.OrganizationId, cancellationToken).ConfigureAwait(false);
        var hasAccount = await users.FindByEmailAsync(invitation.Email, cancellationToken).ConfigureAwait(false) is not null;
        return new InvitationPreviewDto(organization!.Name, invitation.Email, invitation.Role.ToString(), invitation.ExpiresAt, hasAccount);
    }

    /// <summary>For somebody who already has an account and is signed in to it.</summary>
    public async Task<Result<MembershipDto>> AcceptAsync(string? token, CancellationToken cancellationToken)
    {
        var found = await FindPendingAsync(token, cancellationToken).ConfigureAwait(false);
        if (found.Value is not { } invitation)
        {
            return found.Error!;
        }

        var user = await users.FindAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        if (user is null || user.Email != invitation.Email)
        {
            return Error.Forbidden("This invitation is for a different email address.");
        }

        await JoinAsync(invitation, user, cancellationToken).ConfigureAwait(false);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var organization = await organizations.FindAsync(invitation.OrganizationId, cancellationToken).ConfigureAwait(false);
        return new MembershipDto(invitation.OrganizationId, organization!.Name, invitation.Role.ToString());
    }

    internal async Task<Result<Invitation>> FindPendingAsync(string? token, CancellationToken cancellationToken)
    {
        var invitation = string.IsNullOrWhiteSpace(token)
            ? null
            : await organizations.FindInvitationByHashAsync(NodeSecrets.Hash(token.Trim()), cancellationToken).ConfigureAwait(false);
        return invitation is not null && invitation.IsPending(clock.GetUtcNow()) ? invitation : NotValid;
    }

    /// <summary>The caller saves.</summary>
    internal async Task JoinAsync(Invitation invitation, User user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        invitation.Accept(now);
        if (await organizations.FindMemberAsync(invitation.OrganizationId, user.Id, cancellationToken).ConfigureAwait(false) is null)
        {
            organizations.Add(OrganizationMember.Create(invitation.OrganizationId, user.Id, invitation.Role, now));
            foreach (var projectId in invitation.ProjectIds)
            {
                organizations.Add(ProjectMember.Create(invitation.OrganizationId, projectId, user.Id));
            }
        }

        user.SetDefaultOrganization(invitation.OrganizationId);
        audit.RecordFor(invitation.OrganizationId, "member.join", "user", user.Id, $"{user.Email} as {invitation.Role}");
    }

    private InvitationDto ToDto(Invitation i) => new(
        i.Id, i.Email, i.Role.ToString(),
        i.AcceptedAt is not null ? "Accepted" : i.RevokedAt is not null ? "Revoked" : i.IsPending(clock.GetUtcNow()) ? "Pending" : "Expired",
        i.CreatedAt, i.ExpiresAt);
}

public static class RoleRules
{
    public const string Expected = "Role must be Owner, Admin, Developer, Tester or Viewer.";

    public static bool TryParse(string? value, out OrganizationRole role) =>
        Enum.TryParse(value, ignoreCase: true, out role) && Enum.IsDefined(role) && !char.IsAsciiDigit(value![0]);

    /// <summary>Nobody can hand out more than they have, so only owners can make owners.</summary>
    public static bool MayAssign(OrganizationRole? actor, OrganizationRole role) => actor is { } own && role <= own;

    public static UserDto ToDto(this User user) => new(
        user.Id, user.Email, user.DisplayName, user.Status.ToString(), user.IsPlatformAdmin, user.CreatedAt, user.LastLoginAt);
}
