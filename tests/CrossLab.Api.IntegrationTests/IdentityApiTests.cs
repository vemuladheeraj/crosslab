using System.Net;
using System.Net.Http.Json;
using CrossLab.Api.Access;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Sessions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

public sealed class IdentityApiTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _anonymous;

    public IdentityApiTests() => _anonymous = _factory.CreateAnonymousClient();

    public void Dispose()
    {
        _anonymous.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public void Every_endpoint_says_who_may_call_it()
    {
        var open = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<AccessRule>() is null)
            .Select(e => e.DisplayName);
        Assert.Empty(open);
    }

    [Theory]
    [InlineData("GET", "api/v1/sessions")]
    [InlineData("POST", "api/v1/sessions")]
    [InlineData("GET", "api/v1/nodes")]
    [InlineData("GET", "api/v1/runs")]
    [InlineData("GET", "api/v1/artifacts")]
    [InlineData("GET", "api/v1/audit")]
    [InlineData("GET", "api/v1/auth/me")]
    [InlineData("GET", "api/v1/users")]
    [InlineData("GET", "api/v1/organization/members")]
    public async Task Anonymous_requests_are_refused(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        await _anonymous.SendAsync(request).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task First_account_needs_the_setup_token_and_becomes_administrator()
    {
        Assert.True((await _anonymous.GetJsonAsync<AuthStatusDto>($"{ApiRoutes.Auth}/status")).SetupRequired);
        await RegisterAsync("thief@example.test", "guess").ExpectAsync(HttpStatusCode.Forbidden);

        var owner = await RegisterAsync("first@example.test", CrossLabApiFactory.SetupToken).ReadAsync<SignInResponse>();
        Assert.True(owner.User.IsPlatformAdmin);
        Assert.False((await _anonymous.GetJsonAsync<AuthStatusDto>($"{ApiRoutes.Auth}/status")).SetupRequired);

        // The setup token is worth nothing afterwards.
        var second = await RegisterAsync("second@example.test", CrossLabApiFactory.SetupToken).ReadAsync<SignInResponse>();
        Assert.False(second.User.IsPlatformAdmin);
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account_without_revealing_it()
    {
        using var owner = _factory.CreateClient();
        string? answer = null;
        for (var i = 0; i < 5; i++)
        {
            using var response = await LoginAsync(CrossLabApiFactory.OwnerEmail, "wrong password 1");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            answer = WithoutTrace(await response.Content.ReadAsStringAsync());
        }

        using var locked = await LoginAsync(CrossLabApiFactory.OwnerEmail, CrossLabApiFactory.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(answer, WithoutTrace(await locked.Content.ReadAsStringAsync()));
        using var unknown = await LoginAsync("nobody@example.test", "wrong password 1");
        Assert.Equal(answer, WithoutTrace(await unknown.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Browser_sign_in_uses_hidden_cookies_and_requires_the_csrf_header()
    {
        using (_factory.CreateClient())
        {
        }

        using var login = await _anonymous.PostAsJsonAsync(
            $"{ApiRoutes.Auth}/login", new LoginRequest(CrossLabApiFactory.OwnerEmail, CrossLabApiFactory.Password));
        login.EnsureSuccessStatusCode();
        var signIn = (await login.Content.ReadFromJsonAsync<SignInResponse>())!;
        Assert.Null(signIn.AccessToken);
        Assert.Null(signIn.RefreshToken);
        var cookies = login.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, cookies.Count);
        Assert.All(cookies, c =>
        {
            Assert.Contains("httponly", c, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", c, StringComparison.OrdinalIgnoreCase);
        });

        var cookie = cookies.First(c => c.StartsWith(AuthCookies.Access, StringComparison.Ordinal)).Split(';')[0];
        await SendWithCookieAsync(HttpMethod.Get, $"{ApiRoutes.Auth}/me", cookie, csrf: false).ExpectAsync(HttpStatusCode.OK);
        await SendWithCookieAsync(HttpMethod.Post, ApiRoutes.Projects, cookie, csrf: false, new SaveProjectRequest("a"))
            .ExpectAsync(HttpStatusCode.Forbidden);
        await SendWithCookieAsync(HttpMethod.Post, ApiRoutes.Projects, cookie, csrf: true, new SaveProjectRequest("a"))
            .ExpectAsync(HttpStatusCode.OK);
        await SendWithCookieAsync(HttpMethod.Post, $"{ApiRoutes.Auth}/logout", cookie, csrf: true).ExpectAsync(HttpStatusCode.NoContent);
        await SendWithCookieAsync(HttpMethod.Get, $"{ApiRoutes.Auth}/me", cookie, csrf: false).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_rotates_tokens()
    {
        var first = await RegisterAsync("first@example.test", CrossLabApiFactory.SetupToken).ReadAsync<SignInResponse>();
        var second = await RefreshAsync(first.RefreshToken!).ReadAsync<SignInResponse>();
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);

        using var old = _factory.CreateClientFor(first.AccessToken!);
        await old.GetAsync($"{ApiRoutes.Auth}/me".Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
        using var current = _factory.CreateClientFor(second.AccessToken!);
        await current.GetAsync($"{ApiRoutes.Auth}/me".Relative()).ExpectAsync(HttpStatusCode.OK);

        // Straight after a refresh this is most likely a second tab, so it is told to retry.
        await RefreshAsync(first.RefreshToken!).ExpectAsync(HttpStatusCode.Conflict);
        await RefreshAsync("made-up").ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Password_change_and_reset_end_other_sign_ins()
    {
        using var owner = _factory.CreateClient();
        var (client, user) = await _factory.AddMemberAsync("Developer");
        using var _ = client;
        var other = await LoginTokensAsync(user.Email, CrossLabApiFactory.Password);
        using var otherClient = _factory.CreateClientFor(other.AccessToken!);

        await client.PostAsJsonAsync($"{ApiRoutes.Auth}/password", new ChangePasswordRequest("wrong one entirely", "another good phrase"))
            .ExpectAsync(HttpStatusCode.BadRequest);
        await client.PostAsJsonAsync($"{ApiRoutes.Auth}/password", new ChangePasswordRequest(CrossLabApiFactory.Password, "short"))
            .ExpectAsync(HttpStatusCode.BadRequest);
        await client.PostAsJsonAsync($"{ApiRoutes.Auth}/password", new ChangePasswordRequest(CrossLabApiFactory.Password, "another good phrase"))
            .ExpectAsync(HttpStatusCode.NoContent);
        await otherClient.GetAsync($"{ApiRoutes.Auth}/me".Relative()).ExpectAsync(HttpStatusCode.Unauthorized);

        var link = await owner.PostAsync($"{ApiRoutes.Users}/{user.Id}/reset-link".Relative(), null).ReadAsync<SecretLinkDto>();
        var token = link.Url.Split('/')[^1];
        await ResetAsync(token).ExpectAsync(HttpStatusCode.NoContent);
        using (var reused = await ResetAsync(token))
        {
            Assert.False(reused.IsSuccessStatusCode);
        }

        await client.GetAsync($"{ApiRoutes.Auth}/me".Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
        await LoginAsync(user.Email, "after the reset link").ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Forgotten_password_answers_the_same_for_everybody()
    {
        using var owner = _factory.CreateClient();
        await _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/password/forgot", new ForgotPasswordRequest(CrossLabApiFactory.OwnerEmail))
            .ExpectAsync(HttpStatusCode.Accepted);
        await _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/password/forgot", new ForgotPasswordRequest("nobody@example.test"))
            .ExpectAsync(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Disabled_account_loses_access_at_once()
    {
        using var owner = _factory.CreateClient();
        var (client, user) = await _factory.AddMemberAsync("Tester");
        using var _ = client;
        await client.GetAsync(ApiRoutes.Sessions.Relative()).ExpectAsync(HttpStatusCode.OK);

        await owner.PutAsJsonAsync($"{ApiRoutes.Users}/{user.Id}/status", new SetUserStatusRequest("Disabled")).ReadAsync<UserDto>();
        await client.GetAsync(ApiRoutes.Sessions.Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
        await LoginAsync(user.Email, CrossLabApiFactory.Password).ExpectAsync(HttpStatusCode.Forbidden);
        await client.GetAsync(ApiRoutes.Users.Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Invitation_is_for_one_address_and_one_use()
    {
        using var owner = _factory.CreateClient();
        var created = await owner.PostAsJsonAsync(
            $"{ApiRoutes.Organization}/invitations", new CreateInvitationRequest("guest@example.test", "Tester")).ReadAsync<CreateInvitationResponse>();
        var token = created.Link.Url.Split('/')[^1];
        var preview = await _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/invitations/preview", new InvitationTokenRequest(token))
            .ReadAsync<InvitationPreviewDto>();
        Assert.Equal(("Default", "Tester", false), (preview.OrganizationName, preview.Role, preview.HasAccount));

        using (var wrong = await RegisterAsync("somebody-else@example.test", null, token))
        {
            Assert.False(wrong.IsSuccessStatusCode);
        }

        await RegisterAsync("guest@example.test", null, token).ExpectAsync(HttpStatusCode.OK);
        var (outsider, _) = await _factory.AddOutsiderAsync();
        using (outsider)
        using (var again = await outsider.PostAsJsonAsync($"{ApiRoutes.Auth}/invitations/accept", new InvitationTokenRequest(token)))
        {
            Assert.False(again.IsSuccessStatusCode);
        }
    }

    [Fact]
    public async Task Roles_decide_what_members_may_do()
    {
        using var owner = _factory.CreateClient();
        var project = (await owner.GetJsonAsync<List<ProjectDto>>(ApiRoutes.Projects))[0];
        var (viewer, _) = await _factory.AddMemberAsync("Viewer", [project.Id]);
        var (tester, _) = await _factory.AddMemberAsync("Tester", [project.Id]);
        var (developer, _) = await _factory.AddMemberAsync("Developer", [project.Id]);
        var (admin, adminUser) = await _factory.AddMemberAsync("Admin");
        using var a = viewer;
        using var b = tester;
        using var c = developer;
        using var d = admin;

        await viewer.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated")).ExpectAsync(HttpStatusCode.Forbidden);
        var session = await tester.CreateSessionAsync(project.Id);
        Assert.Contains(await viewer.GetJsonAsync<List<SessionDto>>(ApiRoutes.Sessions), s => s.Id == session.Id);
        await viewer.StopSessionAsync(session.Id).ExpectAsync(HttpStatusCode.Forbidden);

        // A tester controls only their own sessions, a developer those of the whole project.
        var ownersSession = await owner.CreateSessionAsync(project.Id);
        await tester.StopSessionAsync(ownersSession.Id).ExpectAsync(HttpStatusCode.Forbidden);
        await developer.StopSessionAsync(ownersSession.Id).ExpectAsync(HttpStatusCode.OK);
        await tester.StopSessionAsync(session.Id).ExpectAsync(HttpStatusCode.OK);

        await developer.PostAsJsonAsync(ApiRoutes.Projects, new SaveProjectRequest("x")).ExpectAsync(HttpStatusCode.Forbidden);
        await developer.GetAsync(ApiRoutes.Audit.Relative()).ExpectAsync(HttpStatusCode.Forbidden);
        await admin.GetAsync(ApiRoutes.Audit.Relative()).ExpectAsync(HttpStatusCode.OK);
        await admin.GetAsync(ApiRoutes.Users.Relative()).ExpectAsync(HttpStatusCode.Forbidden);

        // An admin cannot appoint owners, and nobody can make the organization ownerless.
        await admin.PutAsJsonAsync($"{ApiRoutes.Organization}/members/{adminUser.Id}/role", new ChangeRoleRequest("Owner"))
            .ExpectAsync(HttpStatusCode.Forbidden);
        var me = await owner.GetJsonAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me");
        await owner.DeletePathAsync($"{ApiRoutes.Organization}/members/{me.User.Id}").ExpectAsync(HttpStatusCode.Conflict);

        await owner.PostAsJsonAsync($"{ApiRoutes.Organization}/transfer", new TransferOwnershipRequest(adminUser.Id))
            .ExpectAsync(HttpStatusCode.NoContent);
        Assert.Equal("Owner", (await admin.GetJsonAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me")).Role);
        Assert.Equal("Admin", (await owner.GetJsonAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me")).Role);
    }

    [Fact]
    public async Task Removed_member_loses_access_at_once()
    {
        using var owner = _factory.CreateClient();
        var (client, user) = await _factory.AddMemberAsync("Admin");
        using var _ = client;
        var me = await client.GetJsonAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me");
        await owner.DeletePathAsync($"{ApiRoutes.Organization}/members/{user.Id}").ExpectAsync(HttpStatusCode.NoContent);
        await client.GetAsync($"{ApiRoutes.Sessions}?org={me.OrganizationId}".Relative()).ExpectAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Api_keys_have_only_their_scopes_and_stop_working_when_revoked()
    {
        using var owner = _factory.CreateClient();
        var project = await owner.CreateProjectAsync("ci");
        await owner.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("bad", ["members:manage"])).ExpectAsync(HttpStatusCode.BadRequest);
        var created = await owner.PostAsJsonAsync(
            ApiRoutes.ApiKeys, new CreateApiKeyRequest("ci", ["sessions:view", "sessions:create"], project.Id, 30)).ReadAsync<CreateApiKeyResponse>();
        Assert.DoesNotContain(created.Key, await owner.GetStringAsync(ApiRoutes.ApiKeys.Relative()), StringComparison.Ordinal);

        using var ci = _factory.CreateClientFor(created.Key);
        var session = await ci.CreateSessionAsync();
        Assert.Equal(project.Id, session.ProjectId);
        var elsewhere = await owner.CreateSessionAsync();
        Assert.NotEqual(project.Id, elsewhere.ProjectId);
        Assert.DoesNotContain(await ci.GetJsonAsync<List<SessionDto>>(ApiRoutes.Sessions), s => s.Id == elsewhere.Id);
        await ci.StopSessionAsync(session.Id).ExpectAsync(HttpStatusCode.Forbidden);
        await ci.GetAsync($"{ApiRoutes.Organization}/members".Relative()).ExpectAsync(HttpStatusCode.Forbidden);
        await ci.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("child", ["sessions:view"])).ExpectAsync(HttpStatusCode.Forbidden);
        await ci.PostAsJsonAsync(ApiRoutes.Organizations, new CreateOrganizationRequest("mine")).ExpectAsync(HttpStatusCode.Forbidden);

        await owner.DeletePathAsync($"{ApiRoutes.ApiKeys}/{created.ApiKey.Id}").ExpectAsync(HttpStatusCode.NoContent);
        await ci.GetAsync(ApiRoutes.Sessions.Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Api_key_shrinks_with_its_creators_role()
    {
        using var owner = _factory.CreateClient();
        var project = (await owner.GetJsonAsync<List<ProjectDto>>(ApiRoutes.Projects))[0];
        var (developer, user) = await _factory.AddMemberAsync("Developer", [project.Id]);
        using var _ = developer;
        var key = (await developer.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("k", ["sessions:view", "sessions:create"]))
            .ReadAsync<CreateApiKeyResponse>()).Key;
        using var client = _factory.CreateClientFor(key);
        await client.CreateSessionAsync(project.Id);

        await owner.PutAsJsonAsync($"{ApiRoutes.Organization}/members/{user.Id}/role", new ChangeRoleRequest("Viewer"))
            .ExpectAsync(HttpStatusCode.NoContent);
        await client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated")).ExpectAsync(HttpStatusCode.Forbidden);
        await client.GetAsync(ApiRoutes.Sessions.Relative()).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sensitive_actions_are_audited_without_secrets()
    {
        using var owner = _factory.CreateClient();
        var key = await owner.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("audited", ["sessions:view"])).ReadAsync<CreateApiKeyResponse>();
        var session = await owner.CreateSessionAsync();
        await owner.StopSessionAsync(session.Id).ExpectAsync(HttpStatusCode.OK);

        var json = await owner.GetStringAsync(ApiRoutes.Audit.Relative());
        Assert.DoesNotContain(key.Key, json, StringComparison.Ordinal);
        Assert.DoesNotContain(CrossLabApiFactory.Password, json, StringComparison.Ordinal);
        var events = await owner.GetJsonAsync<List<AuditEventDto>>(ApiRoutes.Audit);
        Assert.Contains(events, e => e.TargetId == key.ApiKey.Id.ToString());
        Assert.Contains(events, e => e.TargetId == session.Id.ToString());
        Assert.All(events, e => Assert.NotEmpty(e.Actor));
    }

    [Fact]
    public async Task Wrong_method_is_not_reported_as_a_missing_right()
    {
        using var owner = _factory.CreateClient();
        await owner.DeletePathAsync(ApiRoutes.Sessions).ExpectAsync(HttpStatusCode.MethodNotAllowed);
        await owner.GetAsync("api/v1/nothing".Relative()).ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Answers_carry_security_headers()
    {
        using var response = await _anonymous.GetAsync("health/live".Relative());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    private static string WithoutTrace(string json) => json.Split("\"traceId\"")[0];

    private Task<HttpResponseMessage> RegisterAsync(string email, string? setup, string? invitation = null) =>
        _anonymous.PostAsJsonAsync(
            $"{ApiRoutes.Auth}/register?tokens=true", new RegisterRequest(email, CrossLabApiFactory.Password, "Somebody", setup, invitation));

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/login?tokens=true", new LoginRequest(email, password));

    private Task<SignInResponse> LoginTokensAsync(string email, string password) => LoginAsync(email, password).ReadAsync<SignInResponse>();

    private Task<HttpResponseMessage> RefreshAsync(string token) =>
        _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/refresh?tokens=true", new RefreshRequest(token));

    private Task<HttpResponseMessage> ResetAsync(string token) =>
        _anonymous.PostAsJsonAsync($"{ApiRoutes.Auth}/password/reset", new ResetPasswordRequest(token, "after the reset link"));

    private async Task<HttpResponseMessage> SendWithCookieAsync(HttpMethod method, string path, string cookie, bool csrf, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", cookie);
        if (csrf)
        {
            request.Headers.Add(CrossLabHeaders.Csrf, "1");
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _anonymous.SendAsync(request);
    }
}
