using System.Collections.Frozen;

namespace CrossLab.Domain.Identity;

public enum OrganizationRole
{
    Viewer = 0,
    Tester = 1,
    Developer = 2,
    Admin = 3,
    Owner = 4,
}

/// <summary>Everything an actor can be allowed to do inside an organization. API key scopes use the same names.</summary>
public static class Permissions
{
    public const string SessionsView = "sessions:view";
    public const string SessionsCreate = "sessions:create";

    /// <summary>Control, stop and add evidence to the sessions the actor owns.</summary>
    public const string SessionsControl = "sessions:control";

    /// <summary>The same for sessions owned by others in projects the actor can see.</summary>
    public const string SessionsControlAny = "sessions:control-any";

    /// <summary>Save and delete the organization's session templates. Using them needs only <c>sessions:create</c>.</summary>
    public const string TemplatesManage = "templates:manage";

    public const string RunsView = "runs:view";
    public const string RunsWrite = "runs:write";
    public const string NodesView = "nodes:view";
    public const string NodesManage = "nodes:manage";
    public const string ReservationsView = "reservations:view";
    public const string ReservationsCreate = "reservations:create";
    public const string ReservationsManage = "reservations:manage";
    public const string ProjectsView = "projects:view";
    public const string ProjectsManage = "projects:manage";
    public const string MembersView = "members:view";
    public const string MembersManage = "members:manage";
    public const string ApiKeysCreate = "apikeys:create";
    public const string ApiKeysManage = "apikeys:manage";
    public const string AuditView = "audit:view";
    public const string OrganizationManage = "organization:manage";

    /// <summary>Transfer ownership and appoint or remove owners.</summary>
    public const string OrganizationOwn = "organization:own";

    private static readonly string[] Viewer = [SessionsView, RunsView, NodesView, ReservationsView, ProjectsView, MembersView];

    private static readonly string[] Tester = [.. Viewer, SessionsCreate, SessionsControl, RunsWrite, ReservationsCreate];

    private static readonly string[] Developer = [.. Tester, SessionsControlAny, TemplatesManage, ApiKeysCreate];

    private static readonly string[] Admin =
        [.. Developer, NodesManage, ReservationsManage, ProjectsManage, MembersManage, ApiKeysManage, AuditView, OrganizationManage];

    private static readonly FrozenDictionary<OrganizationRole, FrozenSet<string>> ByRole =
        new Dictionary<OrganizationRole, FrozenSet<string>>
        {
            [OrganizationRole.Viewer] = Viewer.ToFrozenSet(StringComparer.Ordinal),
            [OrganizationRole.Tester] = Tester.ToFrozenSet(StringComparer.Ordinal),
            [OrganizationRole.Developer] = Developer.ToFrozenSet(StringComparer.Ordinal),
            [OrganizationRole.Admin] = Admin.ToFrozenSet(StringComparer.Ordinal),
            [OrganizationRole.Owner] = ((string[])[.. Admin, OrganizationOwn]).ToFrozenSet(StringComparer.Ordinal),
        }.ToFrozenDictionary();

    /// <summary>
    /// Scopes an API key may carry. Keys are for automation: they can never manage members, other keys or
    /// the organization, so a leaked key cannot be turned into lasting access.
    /// </summary>
    public static readonly FrozenSet<string> ApiKeyScopes = new[]
    {
        SessionsView, SessionsCreate, SessionsControl, SessionsControlAny, RunsView, RunsWrite,
        NodesView, NodesManage, ReservationsView, ReservationsCreate, ProjectsView, TemplatesManage,
    }.ToFrozenSet(StringComparer.Ordinal);

    public static FrozenSet<string> For(OrganizationRole role) => ByRole[role];

    /// <summary>Owners and admins see every project; other roles see the projects they were added to.</summary>
    public static bool SeesAllProjects(OrganizationRole role) => role >= OrganizationRole.Admin;
}
