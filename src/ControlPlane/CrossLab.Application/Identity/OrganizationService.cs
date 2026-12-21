using System.Globalization;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;

namespace CrossLab.Application.Identity;

/// <summary>Organization settings. Membership lives in <see cref="MemberService"/>.</summary>
public sealed class OrganizationService(
    IOrganizationRepository organizations,
    IUserRepository users,
    AuditTrail audit,
    AccessContext access,
    TimeProvider clock)
{
    private const int MaxOrganizationsPerUser = 20;
    private const int MaxWarmPerEnvironment = 5;

    public async Task<CurrentUserDto> DescribeActorAsync(CancellationToken cancellationToken)
    {
        var user = await users.FindAsync(access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        var memberships = await organizations.ListForUserAsync(access.UserId.Value, cancellationToken).ConfigureAwait(false);
        return new CurrentUserDto(
            user!.ToDto(),
            memberships
                // An API key belongs to one organization and must not reveal the others.
                .Where(m => access.ApiKeyId is null || m.Organization.Id == access.OrganizationId)
                .Select(m => new MembershipDto(m.Organization.Id, m.Organization.Name, m.Member.Role.ToString()))
                .ToList(),
            access.OrganizationId,
            access.Role?.ToString(),
            access.GrantedPermissions.Order(StringComparer.Ordinal).ToList());
    }

    public async Task<Result<OrganizationDto>> CreateAsync(CreateOrganizationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsValidName(request.Name))
        {
            return Error.Invalid("name", $"Enter a name of at most {Organization.MaxNameLength} characters.");
        }

        var userId = access.UserId!.Value;
        if ((await organizations.ListForUserAsync(userId, cancellationToken).ConfigureAwait(false)).Count >= MaxOrganizationsPerUser)
        {
            return new Error(ErrorKind.LimitReached, $"You can belong to at most {MaxOrganizationsPerUser} organizations.");
        }

        var now = clock.GetUtcNow();
        var organization = Organization.Create(request.Name, now);
        organizations.Add(organization);
        organizations.Add(OrganizationMember.Create(organization.Id, userId, OrganizationRole.Owner, now));
        organizations.Add(Project.Create(organization.Id, "Default", null, null, now));
        audit.RecordFor(organization.Id, "organization.create", "organization", organization.Id, organization.Name);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(organization);
    }

    public async Task<OrganizationDto> GetAsync(CancellationToken cancellationToken) =>
        ToDto(await CurrentAsync(cancellationToken).ConfigureAwait(false));

    public async Task<Result<OrganizationDto>> UpdateAsync(
        UpdateOrganizationRequest request, IReadOnlyCollection<string> knownEnvironments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(knownEnvironments);
        if (!IsValidName(request.Name))
        {
            return Error.Invalid("name", $"Enter a name of at most {Organization.MaxNameLength} characters.");
        }

        if (request.MaxConcurrentSessions is < 1 or > 1000)
        {
            return Error.Invalid("maxConcurrentSessions", "Enter a limit between 1 and 1000, or leave it empty.");
        }

        if (request.RetentionDays is < 1 or > 3650)
        {
            return Error.Invalid("retentionDays", "Enter between 1 and 3650 days, or leave it empty.");
        }

        var warm = new List<string>();
        foreach (var entry in request.WarmPool ?? [])
        {
            if (!TryParseWarm(entry, out var environment, out var count)
                || knownEnvironments.FirstOrDefault(e => string.Equals(e, environment, StringComparison.OrdinalIgnoreCase)) is not { } known)
            {
                return Error.Invalid(
                    "warmPool", $"Use 'environment=count' with a known browser environment and a count from 1 to {MaxWarmPerEnvironment}.");
            }

            warm.Add($"{known}={count}");
        }

        var organization = await CurrentAsync(cancellationToken).ConfigureAwait(false);
        organization.Rename(request.Name);
        organization.Configure(request.MaxConcurrentSessions, request.RetentionDays, warm);
        audit.Record("organization.update", "organization", organization.Id);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(organization);
    }

    public static bool TryParseWarm(string? entry, out string environment, out int count)
    {
        var parts = entry?.Split('=', StringSplitOptions.TrimEntries) ?? [];
        environment = parts.Length == 2 ? parts[0] : string.Empty;
        count = 0;
        return environment.Length > 0
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out count)
            && count is >= 1 and <= MaxWarmPerEnvironment;
    }

    /// <summary>Makes another member owner and steps down to admin.</summary>
    public async Task<Result<Done>> TransferOwnershipAsync(TransferOwnershipRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var organizationId = access.RequiredOrganizationId;
        if (request.UserId == access.UserId)
        {
            return Error.Invalid("userId", "You already own this organization.");
        }

        var next = await organizations.FindMemberAsync(organizationId, request.UserId, cancellationToken).ConfigureAwait(false);
        var current = await organizations.FindMemberAsync(organizationId, access.UserId!.Value, cancellationToken).ConfigureAwait(false);
        if (next is null || current is null)
        {
            return Error.NotFound("The member");
        }

        next.ChangeRole(OrganizationRole.Owner);
        current.ChangeRole(OrganizationRole.Admin);
        audit.Record("organization.transfer", "user", request.UserId);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    private async Task<Organization> CurrentAsync(CancellationToken cancellationToken) =>
        await organizations.FindAsync(access.RequiredOrganizationId, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The selected organization no longer exists.");

    private static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= Organization.MaxNameLength;

    private static OrganizationDto ToDto(Organization o) =>
        new(o.Id, o.Name, o.MaxConcurrentSessions, o.RetentionDays, o.WarmPool, o.CreatedAt);
}
