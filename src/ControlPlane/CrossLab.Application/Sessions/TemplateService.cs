using System.Text.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Operations;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <summary>Named, versioned session definitions: the organization's own and the read-only ones of extensions.</summary>
public sealed class TemplateService(
    ITemplateRepository templates,
    ExtensionCatalogue extensions,
    AuditTrail audit,
    AccessContext access,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private const string OwnSource = "organization";
    private const int MaxDescription = 512;

    private static readonly Error NotFound = Error.NotFound("The template");

    public async Task<IReadOnlyList<TemplateDto>> ListAsync(CancellationToken cancellationToken)
    {
        var own = (await templates.ListLatestAsync(cancellationToken).ConfigureAwait(false)).Select(ToDto).ToList();
        return own
            .Concat(extensions.Templates.Values.Where(t => !own.Any(o => o.Name == t.Name)))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Newest first. Empty if there is no such template.</summary>
    public async Task<IReadOnlyList<TemplateDto>> ListVersionsAsync(string name, CancellationToken cancellationToken)
    {
        var own = await templates.ListVersionsAsync(name, cancellationToken).ConfigureAwait(false);
        return own.Count > 0 ? own.Select(ToDto).ToList()
            : extensions.Templates.TryGetValue(name, out var shared) ? [shared]
            : [];
    }

    /// <param name="reference"><c>name</c> or <c>name@version</c>.</param>
    public async Task<TemplateDto?> ResolveAsync(string reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var parts = reference.Trim().Split('@');
        var version = 0;
        if (parts.Length > 2 || !SessionTemplate.IsValidName(parts[0])
            || (parts.Length == 2 && (!int.TryParse(parts[1], System.Globalization.NumberStyles.None, null, out version) || version < 1)))
        {
            return null;
        }

        var versions = await ListVersionsAsync(parts[0], cancellationToken).ConfigureAwait(false);
        return versions.FirstOrDefault(v => parts.Length == 1 || v.Version == version);
    }

    /// <summary>Adds the next version. Saving what is already the newest version changes nothing.</summary>
    public async Task<Result<TemplateDto>> SaveAsync(string name, SaveTemplateRequest? request, CancellationToken cancellationToken)
    {
        if (!SessionTemplate.IsValidName(name))
        {
            return Error.Invalid("name", "Use lower-case letters, digits, '-', '.' and '_', starting with a letter, at most 64 characters.");
        }

        if (request is null)
        {
            return Error.Invalid("body", "A template definition is required.");
        }

        if (Validate(request, options.Value) is { } error)
        {
            return error;
        }

        var definition = Normalize(request);
        var json = JsonSerializer.Serialize(definition, JsonSerializerOptions.Web);
        if (json.Length > SessionTemplate.MaxDefinitionLength)
        {
            return Error.Invalid("body", "The template is too large.");
        }

        var versions = await templates.ListVersionsAsync(name, cancellationToken).ConfigureAwait(false);
        if (versions is [var newest, ..] && JsonSerializer.Serialize(Read(newest), JsonSerializerOptions.Web) == json)
        {
            return ToDto(newest);
        }

        var version = await templates.LastVersionAsync(name, cancellationToken).ConfigureAwait(false) + 1;
        var template = SessionTemplate.Create(access.RequiredOrganizationId, name, version, json, access.UserId, clock.GetUtcNow());
        templates.Add(template);
        audit.Record("template.save", "template", $"{name}@{version}");
        await templates.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(template);
    }

    /// <summary>Removes every version from use. The numbers are not reused if the name is saved again.</summary>
    public async Task<Result<Done>> DeleteAsync(string name, CancellationToken cancellationToken)
    {
        var versions = await templates.ListVersionsAsync(name, cancellationToken).ConfigureAwait(false);
        if (versions.Count == 0)
        {
            return extensions.Templates.ContainsKey(name)
                ? Error.Forbidden("This template comes from an extension of the installation and cannot be deleted here.")
                : NotFound;
        }

        foreach (var version in versions)
        {
            version.Archive(clock.GetUtcNow());
        }

        audit.Record("template.delete", "template", name);
        await templates.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    /// <summary>Also used for the templates of extensions, before they are offered to anybody.</summary>
    public static Error? Validate(SaveTemplateRequest request, SessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Description?.Length > MaxDescription)
        {
            return Error.Invalid("description", $"Use at most {MaxDescription} characters.");
        }

        var errors = new Dictionary<string, string[]>();
        SessionRequestRules.Check(SessionRequestRules.Apply(request, new CreateSessionRequest(string.Empty, string.Empty)), options, errors);
        return errors.Count == 0 ? null : Error.Invalid(errors.First().Key, string.Join(" ", errors.SelectMany(e => e.Value)));
    }

    private static SaveTemplateRequest Normalize(SaveTemplateRequest r) => r with
    {
#pragma warning disable CA1308 // Environment ids are lower case.
        EnvironmentId = r.EnvironmentId.Trim().ToLowerInvariant(),
#pragma warning restore CA1308
        Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim(),
        Settings = r.Settings is null || r.Settings.IsEmpty() ? null : r.Settings,
    };

    private static SaveTemplateRequest Read(SessionTemplate t) =>
        JsonSerializer.Deserialize<SaveTemplateRequest>(t.Definition, JsonSerializerOptions.Web)!;

    private static TemplateDto ToDto(SessionTemplate t) => new(t.Name, t.Version, OwnSource, Read(t), t.CreatedAt, t.CreatedBy);
}
