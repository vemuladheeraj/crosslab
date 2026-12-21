using System.Collections.Frozen;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Identity;

/// <summary>
/// Who is acting in the current scope and what they may reach. Every query on tenant data is filtered by it
/// (see CrossLabDbContext), so it starts out closed: without an identity nothing is visible. Background work
/// and node traffic must ask for <see cref="UseSystem"/> explicitly.
/// </summary>
public sealed class AccessContext
{
    private FrozenSet<string> _permissions = FrozenSet<string>.Empty;

    /// <summary>The control plane itself: sees every organization. Never set for a user's request.</summary>
    public bool IsSystem { get; private set; }

    public Guid? UserId { get; private set; }

    public Guid? ApiKeyId { get; private set; }

    public Guid? AuthSessionId { get; private set; }

    public string ActorName { get; private set; } = "system";

    public bool IsPlatformAdmin { get; private set; }

    public Guid? OrganizationId { get; private set; }

    public OrganizationRole? Role { get; private set; }

    public bool AllProjects { get; private set; }

    public IReadOnlyList<Guid> ProjectIds { get; private set; } = [];

    public string? IpAddress { get; set; }

    public bool IsAuthenticated => UserId is not null;

    /// <summary>The organization of an actor who passed a permission check.</summary>
    public Guid RequiredOrganizationId =>
        OrganizationId ?? throw new InvalidOperationException("No organization is selected.");

    public IReadOnlyCollection<string> GrantedPermissions => _permissions;

    public void UseSystem()
    {
        if (IsAuthenticated)
        {
            throw new InvalidOperationException("A user's scope cannot become the system scope.");
        }

        IsSystem = true;
    }

    public void SignIn(User user, Guid? authSessionId, Guid? apiKeyId, string actorName)
    {
        ArgumentNullException.ThrowIfNull(user);
        IsSystem = false;
        UserId = user.Id;
        AuthSessionId = authSessionId;
        ApiKeyId = apiKeyId;
        ActorName = actorName;
        // A key is limited to its scopes, so it never carries installation-wide rights.
        IsPlatformAdmin = user.IsPlatformAdmin && apiKeyId is null;
    }

    public void EnterOrganization(
        Guid organizationId, OrganizationRole role, IEnumerable<string> permissions, bool allProjects, IReadOnlyList<Guid> projectIds)
    {
        OrganizationId = organizationId;
        Role = role;
        _permissions = permissions.ToFrozenSet(StringComparer.Ordinal);
        AllProjects = allProjects;
        ProjectIds = projectIds;
    }

    public bool Can(string permission) => _permissions.Contains(permission);

    public bool CanSeeProject(Guid projectId) => AllProjects || ProjectIds.Contains(projectId);

    /// <summary>Own sessions need <c>sessions:control</c>, other people's <c>sessions:control-any</c>.</summary>
    public bool CanControl(BrowserSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return IsSystem
            || Can(Permissions.SessionsControlAny)
            || (Can(Permissions.SessionsControl) && session.OwnerUserId is not null && session.OwnerUserId == UserId);
    }
}
