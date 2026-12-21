namespace CrossLab.Domain.Sessions;

/// <summary>
/// One version of a named way to start a session. A version never changes, so a session's record of the template
/// it came from stays true. Saving the name again adds the next version.
/// </summary>
public sealed class SessionTemplate
{
    public const int MaxNameLength = 64;
    public const int MaxDefinitionLength = 8000;

    private SessionTemplate()
    {
        Name = string.Empty;
        Definition = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Name { get; private set; }

    public int Version { get; private set; }

    /// <summary>The validated request as JSON.</summary>
    public string Definition { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    /// <summary>Set on every version when the template is deleted. Sessions keep the name they were started with.</summary>
    public DateTimeOffset? ArchivedAt { get; private set; }

    public static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= MaxNameLength }
        && char.IsAsciiLetterLower(name[0])
        && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.' or '_');

    public static SessionTemplate Create(
        Guid organizationId, string name, int version, string definition, Guid? createdBy, DateTimeOffset now)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException("The name is not valid.", nameof(name));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(definition.Length, MaxDefinitionLength);
        return new SessionTemplate
        {
            Id = Guid.CreateVersion7(now),
            OrganizationId = organizationId,
            Name = name,
            Version = version,
            Definition = definition,
            CreatedBy = createdBy,
            CreatedAt = now,
        };
    }

    public void Archive(DateTimeOffset now) => ArchivedAt ??= now;
}
