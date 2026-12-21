using CrossLab.Api.Access;
using CrossLab.Api.Hosting;
using CrossLab.Application;
using CrossLab.Application.Identity;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;

namespace CrossLab.Api.Endpoints;

/// <summary>Accounts and sign-in.</summary>
internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var open = app.MapGroup(ApiRoutes.Auth).WithTags("Authentication").Allow(AccessKind.Public);
        open.MapGet("/status", async (AuthService auth, CancellationToken ct) => TypedResults.Ok(await auth.GetStatusAsync(ct)))
            .WithName("GetAuthStatus");

        var guarded = open.MapGroup(string.Empty).RequireRateLimiting(RateLimits.Credentials);
        guarded.MapPost("/register", async (
                RegisterRequest request, bool? tokens, AuthService auth, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
                Respond(await auth.RegisterAsync(request, Client(http), ct), tokens, cookies, http))
            .WithName("Register").Produces<SignInResponse>();
        guarded.MapPost("/login", async (
                LoginRequest request, bool? tokens, AuthService auth, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
                Respond(await auth.LoginAsync(request, Client(http), ct), tokens, cookies, http))
            .WithName("Login").Produces<SignInResponse>();
        guarded.MapPost("/password/forgot", async (ForgotPasswordRequest request, PasswordService passwords, CancellationToken ct) =>
            {
                await passwords.RequestResetAsync(request, ct);
                return TypedResults.Accepted((string?)null);
            })
            .WithName("ForgotPassword");
        guarded.MapPost("/password/reset", async (ResetPasswordRequest request, PasswordService passwords, CancellationToken ct) =>
                (await passwords.ResetAsync(request, ct)).ToHttp())
            .WithName("ResetPassword");
        guarded.MapPost("/invitations/preview", async (InvitationTokenRequest request, InvitationService invitations, CancellationToken ct) =>
                (await invitations.PreviewAsync(request.Token, ct)).ToHttp())
            .WithName("PreviewInvitation");

        open.MapPost("/refresh", async (
                RefreshRequest? request, bool? tokens, AuthService auth, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
                Respond(
                    await auth.RefreshAsync(request?.RefreshToken ?? http.Request.Cookies[AuthCookies.Refresh], ct), tokens, cookies, http))
            .WithName("RefreshSession").Produces<SignInResponse>();
        open.MapPost("/logout", async (RefreshRequest? request, AuthService auth, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
            {
                await auth.LogoutAsync(
                    AccessMiddleware.ReadBearer(http) ?? http.Request.Cookies[AuthCookies.Access],
                    request?.RefreshToken ?? http.Request.Cookies[AuthCookies.Refresh],
                    ct);
                cookies.Clear(http);
                return TypedResults.NoContent();
            })
            .WithName("Logout");

        app.MapGet($"{ApiRoutes.Auth}/me", async (OrganizationService organizations, CancellationToken ct) =>
                TypedResults.Ok(await organizations.DescribeActorAsync(ct)))
            .WithName("GetCurrentUser").WithTags("Authentication").Allow(AccessKind.SignedIn);

        var own = app.MapGroup(ApiRoutes.Auth).WithTags("Authentication").Allow(AccessKind.Person);
        own.MapPatch("/me", async (UpdateProfileRequest request, AuthService auth, CancellationToken ct) =>
            (await auth.UpdateProfileAsync(request, ct)).ToHttp()).WithName("UpdateProfile");
        own.MapPost("/password", async (ChangePasswordRequest request, PasswordService passwords, CancellationToken ct) =>
                (await passwords.ChangeAsync(request, ct)).ToHttp())
            .WithName("ChangePassword").RequireRateLimiting(RateLimits.Credentials);
        own.MapGet("/sessions", async (AuthService auth, CancellationToken ct) => TypedResults.Ok(await auth.ListSessionsAsync(ct)))
            .WithName("ListSignIns");
        own.MapDelete("/sessions/{id:guid}", async (Guid id, AuthService auth, CancellationToken ct) =>
            (await auth.RevokeSessionAsync(id, ct)).ToHttp()).WithName("RevokeSignIn");
        own.MapPost("/invitations/accept", async (InvitationTokenRequest request, InvitationService invitations, CancellationToken ct) =>
            (await invitations.AcceptAsync(request.Token, ct)).ToHttp()).WithName("AcceptInvitation");

        var admin = app.MapGroup(ApiRoutes.Users).WithTags("Accounts").Allow(AccessKind.PlatformAdmin);
        admin.MapGet("/", async (UserAdminService users, CancellationToken ct) => TypedResults.Ok(await users.ListAsync(ct)))
            .WithName("ListUsers");
        admin.MapPut("/{id:guid}/status", async (Guid id, SetUserStatusRequest request, UserAdminService users, CancellationToken ct) =>
            (await users.SetStatusAsync(id, request, ct)).ToHttp()).WithName("SetUserStatus");
        admin.MapPost("/{id:guid}/reset-link", async (Guid id, UserAdminService users, CancellationToken ct) =>
            (await users.CreateResetLinkAsync(id, ct)).ToHttp()).WithName("CreatePasswordResetLink");
        return app;
    }

    private static ClientInfo Client(HttpContext http) =>
        new(http.Request.Headers.UserAgent.ToString(), http.Connection.RemoteIpAddress?.ToString());

    private static IResult Respond(Result<SignIn> result, bool? tokens, AuthCookies cookies, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (result.Value is not { } signIn)
        {
            return result.Error!.ToHttp();
        }

        var inBody = tokens == true;
        if (!inBody)
        {
            cookies.Write(http, signIn);
        }

        return TypedResults.Ok(new SignInResponse(
            signIn.User.ToDto(), signIn.Session.AccessExpiresAt, signIn.Session.RefreshExpiresAt,
            inBody ? signIn.AccessToken : null, inBody ? signIn.RefreshToken : null));
    }
}
