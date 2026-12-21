using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;

namespace CrossLab.Application.Identity;

public sealed class ProjectService(
    IOrganizationRepository organizations,
    IUserRepository users,
    AuditTrail audit,
    AccessContext access,
    TimeProvider clock)
{
    /// <summary>Only projects the actor can see.</summary>
    public async Task<IReadOnlyList<ProjectDto>> ListAsync(CancellationToken cancellationToken) =>
        (await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false)).Select(ToDto).ToList();

    public async Task<Result<ProjectDto>> CreateAsync(SaveProjectRequest request, CancellationToken cancellationToken)
    {
        if (await ValidateAsync(request, null, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        var project = Project.Create(
            access.RequiredOrganizationId, request.Name, request.Description, request.MaxConcurrentSessions, clock.GetUtcNow());
        organizations.Add(project);
        audit.Record("project.create", "project", project.Id, project.Name);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(project);
    }

    public async Task<Result<ProjectDto>> UpdateAsync(Guid id, SaveProjectRequest request, CancellationToken cancellationToken)
    {
        if (await organizations.FindProjectAsync(id, cancellationToken).ConfigureAwait(false) is not { } project)
        {
            return Error.NotFound("The project");
        }

        if (await ValidateAsync(request, id, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        project.Update(request.Name, request.Description, request.MaxConcurrentSessions);
        project.SetArchived(request.Archived, clock.GetUtcNow());
        audit.Record("project.update", "project", project.Id, request.Archived ? "archived" : project.Name);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(project);
    }

    /// <summary>
    /// The project a new session or run belongs to: the requested one, or else the oldest open project the
    /// actor can see. An API key limited to a project sees only that one.
    /// </summary>
    public async Task<Result<Project>> ResolveAsync(Guid? requested, CancellationToken cancellationToken)
    {
        if (requested is { } id)
        {
            var project = await organizations.FindProjectAsync(id, cancellationToken).ConfigureAwait(false);
            return project is null ? Error.Invalid("projectId", "Unknown project.")
                : project.ArchivedAt is not null ? Error.Invalid("projectId", "This project is archived.")
                : project;
        }

        var first = (await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => p.ArchivedAt is null)
            .OrderBy(p => p.CreatedAt)
            .FirstOrDefault();
        return first is null ? Error.Invalid("projectId", "You have no open project. Ask an administrator to add you to one.") : first;
    }

    private async Task<Error?> ValidateAsync(SaveProjectRequest request, Guid? self, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > Project.MaxNameLength)
        {
            return Error.Invalid("name", $"Enter a name of at most {Project.MaxNameLength} characters.");
        }

        if (request.Description?.Trim().Length > Project.MaxDescriptionLength)
        {
            return Error.Invalid("description", $"Use at most {Project.MaxDescriptionLength} characters.");
        }

        if (request.MaxConcurrentSessions is < 1 or > 1000)
        {
            return Error.Invalid("maxConcurrentSessions", "Enter a limit between 1 and 1000, or leave it empty.");
        }

        var all = await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false);
        return all.Any(p => p.Id != self && string.Equals(p.Name, request.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            ? Error.Invalid("name", "A project with this name already exists.")
            : null;
    }

    private static ProjectDto ToDto(Project p) =>
        new(p.Id, p.Name, p.Description, p.MaxConcurrentSessions, p.CreatedAt, p.ArchivedAt);
}
