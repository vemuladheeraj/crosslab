using CrossLab.Application.Abstractions;
using CrossLab.Domain.Identity;

namespace CrossLab.Application.Identity;

/// <summary>
/// Adds audit events to the current unit of work, so an action and its record are saved together or not at all.
/// </summary>
public sealed class AuditTrail(IAuditRepository events, AccessContext access, TimeProvider clock)
{
    public void Record(string action, string? targetType = null, object? targetId = null, string? detail = null) =>
        RecordFor(access.OrganizationId, action, targetType, targetId, detail);

    /// <summary>For actions on an organization other than the selected one, or on the installation.</summary>
    public void RecordFor(Guid? organizationId, string action, string? targetType = null, object? targetId = null, string? detail = null) =>
        events.Add(AuditEvent.Create(
            organizationId, clock.GetUtcNow(), access.UserId, access.ApiKeyId, access.ActorName,
            action, targetType, targetId?.ToString(), detail, access.IpAddress));
}
