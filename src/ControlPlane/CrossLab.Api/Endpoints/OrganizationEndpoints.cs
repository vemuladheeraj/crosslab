using CrossLab.Api.Access;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Operations;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;
using SessionOptions = CrossLab.Application.Sessions.SessionOptions;

namespace CrossLab.Api.Endpoints;

/// <summary>The selected organization: members, projects, keys, reservations, audit trail and overview.</summary>
internal static class OrganizationEndpoints
{
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(ApiRoutes.Organizations, async (CreateOrganizationRequest request, OrganizationService organizations, CancellationToken ct) =>
                (await organizations.CreateAsync(request, ct)).ToHttp())
            .WithName("CreateOrganization").WithTags("Organization").Allow(AccessKind.Person);

        MapOrganization(app.MapGroup(ApiRoutes.Organization).WithTags("Organization"));
        MapProjects(app.MapGroup(ApiRoutes.Projects).WithTags("Projects"));
        MapKeys(app.MapGroup(ApiRoutes.ApiKeys).WithTags("API keys"));
        MapReservations(app.MapGroup(ApiRoutes.Reservations).WithTags("Reservations"));

        app.MapGet(ApiRoutes.Audit, async (
                IAuditRepository events, string? action = null, DateTimeOffset? before = null, int limit = 100, CancellationToken ct = default) =>
            {
                var rows = await events.ListAsync(action, before?.ToUniversalTime(), Math.Clamp(limit, 1, 500), ct);
                return TypedResults.Ok(rows.Select(e => new AuditEventDto(
                    e.Id, e.At, e.ActorName, e.ApiKeyId is not null, e.Action, e.TargetType, e.TargetId, e.Detail, e.IpAddress)));
            })
            .WithName("ListAuditEvents").WithTags("Audit").Require(Permissions.AuditView);
        app.MapGet(ApiRoutes.Overview, async (FleetService fleet, CancellationToken ct) => TypedResults.Ok(await fleet.GetOverviewAsync(ct)))
            .WithName("GetOverview").WithTags("Operations").Require(Permissions.SessionsView);
        app.MapGet(ApiRoutes.Devices, async (FleetService fleet, CancellationToken ct) => TypedResults.Ok(await fleet.ListDevicesAsync(ct)))
            .WithName("ListDevices").WithTags("Android").Require(Permissions.SessionsView);
        app.MapGet(ApiRoutes.Artifacts, async (
                ArtifactService artifacts, string? kind = null, Guid? projectId = null, DateTimeOffset? before = null, int limit = 50,
                CancellationToken ct = default) =>
                TypedResults.Ok(await artifacts.ListRecentAsync(kind, projectId, before?.ToUniversalTime(), limit, ct)))
            .WithName("ListArtifacts").WithTags("Artifacts").Require(Permissions.SessionsView);
        return app;
    }

    private static void MapOrganization(RouteGroupBuilder group)
    {
        group.MapGet("/", async (OrganizationService organizations, CancellationToken ct) => TypedResults.Ok(await organizations.GetAsync(ct)))
            .WithName("GetOrganization").Require(Permissions.ProjectsView);
        group.MapPut("/", async (
                UpdateOrganizationRequest request, OrganizationService organizations, IOptions<SessionOptions> options, CancellationToken ct) =>
                (await organizations.UpdateAsync(request, options.Value.Environments.Keys, ct)).ToHttp())
            .WithName("UpdateOrganization").Require(Permissions.OrganizationManage);
        group.MapPost("/transfer", async (TransferOwnershipRequest request, OrganizationService organizations, CancellationToken ct) =>
                (await organizations.TransferOwnershipAsync(request, ct)).ToHttp())
            .WithName("TransferOwnership").Require(Permissions.OrganizationOwn);

        group.MapGet("/members", async (MemberService members, CancellationToken ct) => TypedResults.Ok(await members.ListAsync(ct)))
            .WithName("ListMembers").Require(Permissions.MembersView);
        group.MapPut("/members/{userId:guid}/role", async (Guid userId, ChangeRoleRequest request, MemberService members, CancellationToken ct) =>
                (await members.ChangeRoleAsync(userId, request, ct)).ToHttp())
            .WithName("ChangeMemberRole").Require(Permissions.MembersManage);
        group.MapPut("/members/{userId:guid}/projects", async (
                Guid userId, SetMemberProjectsRequest request, MemberService members, CancellationToken ct) =>
                (await members.SetProjectsAsync(userId, request, ct)).ToHttp())
            .WithName("SetMemberProjects").Require(Permissions.MembersManage);

        // Leaving needs no more than membership; the service checks the right to remove others.
        group.MapDelete("/members/{userId:guid}", async (Guid userId, MemberService members, CancellationToken ct) =>
                (await members.RemoveAsync(userId, ct)).ToHttp())
            .WithName("RemoveMember").Require(Permissions.MembersView);

        group.MapGet("/invitations", async (InvitationService invitations, CancellationToken ct) => TypedResults.Ok(await invitations.ListAsync(ct)))
            .WithName("ListInvitations").Require(Permissions.MembersManage);
        group.MapPost("/invitations", async (CreateInvitationRequest request, InvitationService invitations, CancellationToken ct) =>
                (await invitations.CreateAsync(request, ct)).ToHttp())
            .WithName("CreateInvitation").Require(Permissions.MembersManage);
        group.MapDelete("/invitations/{id:guid}", async (Guid id, InvitationService invitations, CancellationToken ct) =>
                (await invitations.RevokeAsync(id, ct)).ToHttp())
            .WithName("RevokeInvitation").Require(Permissions.MembersManage);
    }

    private static void MapProjects(RouteGroupBuilder group)
    {
        group.MapGet("/", async (ProjectService projects, CancellationToken ct) => TypedResults.Ok(await projects.ListAsync(ct)))
            .WithName("ListProjects").Require(Permissions.ProjectsView);
        group.MapPost("/", async (SaveProjectRequest request, ProjectService projects, CancellationToken ct) =>
                (await projects.CreateAsync(request, ct)).ToHttp())
            .WithName("CreateProject").Require(Permissions.ProjectsManage);
        group.MapPut("/{id:guid}", async (Guid id, SaveProjectRequest request, ProjectService projects, CancellationToken ct) =>
                (await projects.UpdateAsync(id, request, ct)).ToHttp())
            .WithName("UpdateProject").Require(Permissions.ProjectsManage);
    }

    private static void MapKeys(RouteGroupBuilder group)
    {
        group.MapGet("/", async (ApiKeyService keys, CancellationToken ct) => TypedResults.Ok(await keys.ListAsync(ct)))
            .WithName("ListApiKeys").Require(Permissions.ApiKeysCreate);
        group.MapPost("/", async (CreateApiKeyRequest request, ApiKeyService keys, CancellationToken ct) =>
                (await keys.CreateAsync(request, ct)).ToHttp())
            .WithName("CreateApiKey").Require(Permissions.ApiKeysCreate);
        group.MapDelete("/{id:guid}", async (Guid id, ApiKeyService keys, CancellationToken ct) =>
                (await keys.RevokeAsync(id, ct)).ToHttp())
            .WithName("RevokeApiKey").Require(Permissions.ApiKeysCreate);
    }

    private static void MapReservations(RouteGroupBuilder group)
    {
        group.MapGet("/", async (ReservationService reservations, CancellationToken ct) => TypedResults.Ok(await reservations.ListAsync(ct)))
            .WithName("ListReservations").Require(Permissions.ReservationsView);
        group.MapPost("/", async (CreateReservationRequest request, ReservationService reservations, CancellationToken ct) =>
                (await reservations.CreateAsync(request, ct)).ToHttp())
            .WithName("CreateReservation").Require(Permissions.ReservationsCreate);
        group.MapDelete("/{id:guid}", async (Guid id, ReservationService reservations, CancellationToken ct) =>
                (await reservations.CancelAsync(id, ct)).ToHttp())
            .WithName("CancelReservation").Require(Permissions.ReservationsCreate);
    }
}
