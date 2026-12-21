using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;

namespace CrossLab.Application.Identity;

/// <summary>Who belongs to the selected organization, in which role, and which projects they see.</summary>
public sealed class MemberService(
    IOrganizationRepository organizations,
    IUserRepository users,
    AuditTrail audit,
    AccessContext access,
    TimeProvider clock)
{
    private static readonly Error LastOwner = Error.Conflict("An organization needs at least one owner. Transfer ownership first.");

    public async Task<IReadOnlyList<MemberDto>> ListAsync(CancellationToken cancellationToken)
    {
        var organizationId = access.RequiredOrganizationId;
        var members = await organizations.ListMembersAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var projects = (await organizations.ListProjectMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .Where(p => access.CanSeeProject(p.ProjectId))
            .ToLookup(p => p.UserId, p => p.ProjectId);
        return members
            .Select(m => new MemberDto(
                m.User.Id, m.User.Email, m.User.DisplayName, m.Member.Role.ToString(), m.User.Status.ToString(),
                m.Member.JoinedAt, m.User.LastLoginAt, projects[m.User.Id].ToList()))
            .ToList();
    }

    public async Task<Result<Done>> ChangeRoleAsync(Guid userId, ChangeRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!RoleRules.TryParse(request.Role, out var role))
        {
            return Error.Invalid("role", RoleRules.Expected);
        }

        var found = await FindManageableAsync(userId, cancellationToken).ConfigureAwait(false);
        if (found.Value is not { } member)
        {
            return found.Error!;
        }

        if (!RoleRules.MayAssign(access.Role, role))
        {
            return Error.Forbidden("You cannot give somebody a higher role than your own.");
        }

        if (member.Role == OrganizationRole.Owner && role != OrganizationRole.Owner
            && await IsLastOwnerAsync(cancellationToken).ConfigureAwait(false))
        {
            return LastOwner;
        }

        audit.Record("member.role", "user", userId, $"{member.Role} to {role}");
        member.ChangeRole(role);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    /// <summary>Members may leave by themselves; removing others needs <c>members:manage</c>.</summary>
    public async Task<Result<Done>> RemoveAsync(Guid userId, CancellationToken cancellationToken)
    {
        var organizationId = access.RequiredOrganizationId;
        var leaving = userId == access.UserId;
        OrganizationMember? member;
        if (leaving)
        {
            member = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        }
        else if (!access.Can(Permissions.MembersManage))
        {
            return Error.Forbidden("You are not allowed to remove members.");
        }
        else
        {
            var found = await FindManageableAsync(userId, cancellationToken).ConfigureAwait(false);
            if (found.Error is not null)
            {
                return found.Error;
            }

            member = found.Value;
        }

        if (member!.Role == OrganizationRole.Owner && await IsLastOwnerAsync(cancellationToken).ConfigureAwait(false))
        {
            return LastOwner;
        }

        organizations.Remove(member);
        foreach (var project in (await organizations.ListProjectMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .Where(p => p.UserId == userId))
        {
            organizations.Remove(project);
        }

        // Keys stop working without the membership; revoking them also says so in the list.
        var now = clock.GetUtcNow();
        foreach (var key in (await organizations.ListApiKeysAsync(cancellationToken).ConfigureAwait(false)).Where(k => k.CreatedBy == userId))
        {
            key.Revoke(now);
        }

        if (await users.FindAsync(userId, cancellationToken).ConfigureAwait(false) is { } user && user.DefaultOrganizationId == organizationId)
        {
            var others = await organizations.ListForUserAsync(userId, cancellationToken).ConfigureAwait(false);
            user.SetDefaultOrganization(others.Select(o => o.Organization.Id).Where(id => id != organizationId).Cast<Guid?>().FirstOrDefault());
        }

        audit.Record(leaving ? "member.leave" : "member.remove", "user", userId);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    public async Task<Result<Done>> SetProjectsAsync(Guid userId, SetMemberProjectsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindManageableAsync(userId, cancellationToken).ConfigureAwait(false);
        if (found.Error is not null)
        {
            return found.Error;
        }

        var organizationId = access.RequiredOrganizationId;
        var wanted = (request.ProjectIds ?? []).ToHashSet();
        var known = (await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false)).Select(p => p.Id).ToHashSet();
        if (!wanted.IsSubsetOf(known))
        {
            return Error.Invalid("projectIds", "Unknown project.");
        }

        var existing = (await organizations.ListProjectMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .Where(p => p.UserId == userId)
            .ToList();
        foreach (var gone in existing.Where(p => !wanted.Contains(p.ProjectId)))
        {
            organizations.Remove(gone);
        }

        foreach (var added in wanted.Where(id => existing.All(p => p.ProjectId != id)))
        {
            organizations.Add(ProjectMember.Create(organizationId, added, userId));
        }

        audit.Record("member.projects", "user", userId, $"{wanted.Count} project(s)");
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    private async Task<Result<OrganizationMember>> FindManageableAsync(Guid userId, CancellationToken cancellationToken)
    {
        var member = await organizations.FindMemberAsync(access.RequiredOrganizationId, userId, cancellationToken).ConfigureAwait(false);
        return member is null ? Error.NotFound("The member")
            : member.Role > access.Role ? Error.Forbidden("You cannot change somebody with a higher role than your own.")
            : member;
    }

    private async Task<bool> IsLastOwnerAsync(CancellationToken cancellationToken) =>
        (await organizations.ListMembersAsync(access.RequiredOrganizationId, cancellationToken).ConfigureAwait(false))
            .Count(m => m.Member.Role == OrganizationRole.Owner) <= 1;
}
