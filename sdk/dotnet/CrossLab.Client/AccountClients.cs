using CrossLab.Contracts;
using CrossLab.Contracts.Identity;

namespace CrossLab.Client;

/// <summary>Signing in as a person, and who is signed in. Programs should use an API key instead.</summary>
public sealed class AuthClient
{
    private readonly Transport _transport;

    internal AuthClient(Transport transport) => _transport = transport;

    /// <summary>
    /// Raised after the tokens were renewed. A refresh token works once, so a program that stores the sign-in must
    /// store the new one.
    /// </summary>
    public event EventHandler<SignInResponse>? SignInRenewed;

    /// <summary>Signs in with e-mail address and password. Later requests use and renew the sign-in by themselves.</summary>
    public async Task<SignInResponse> SignInAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        var signIn = await _transport.SendAnonymousAsync<SignInResponse>(
            HttpMethod.Post, $"{ApiRoutes.Auth}/login?tokens=true", new LoginRequest(email, password), cancellationToken).ConfigureAwait(false);
        Resume(signIn);
        return signIn;
    }

    /// <summary>Continues a sign-in that was stored earlier.</summary>
    public void Resume(SignInResponse signIn)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        _transport.SignIn = signIn;
        _transport.SignInChanged = renewed => SignInRenewed?.Invoke(this, renewed);
    }

    /// <summary>Ends the sign-in on the server and forgets its tokens.</summary>
    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        if (_transport.SignIn is { } signIn)
        {
            await _transport.SendAsync(HttpMethod.Post, $"{ApiRoutes.Auth}/logout", new RefreshRequest(signIn.RefreshToken), cancellationToken)
                .ConfigureAwait(false);
            _transport.SignIn = null;
        }
    }

    /// <summary>The person or the owner of the key, their organizations, and what the credential may do.</summary>
    public Task<CurrentUserDto> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", cancellationToken);
}

/// <summary>Organizations and their members.</summary>
public sealed class OrganizationsClient
{
    private readonly Transport _transport;

    internal OrganizationsClient(Transport transport) => _transport = transport;

    /// <summary>The organizations of the signed-in person.</summary>
    public async Task<IReadOnlyList<MembershipDto>> ListAsync(CancellationToken cancellationToken = default) =>
        (await _transport.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", cancellationToken).ConfigureAwait(false)).Organizations;

    /// <summary>The organization that requests act in.</summary>
    public Task<OrganizationDto> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<OrganizationDto>(ApiRoutes.Organization, cancellationToken);

    public Task<OrganizationDto> CreateAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<OrganizationDto>(HttpMethod.Post, ApiRoutes.Organizations, new CreateOrganizationRequest(name), cancellationToken);

    public Task<OrganizationDto> UpdateAsync(UpdateOrganizationRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<OrganizationDto>(HttpMethod.Put, ApiRoutes.Organization, request, cancellationToken);

    public Task<IReadOnlyList<MemberDto>> ListMembersAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<MemberDto>>($"{ApiRoutes.Organization}/members", cancellationToken);

    /// <summary>The link in the result lets the invited person join. Treat it like a password.</summary>
    public Task<CreateInvitationResponse> InviteAsync(CreateInvitationRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<CreateInvitationResponse>(HttpMethod.Post, $"{ApiRoutes.Organization}/invitations", request, cancellationToken);
}

public sealed class ProjectsClient
{
    private readonly Transport _transport;

    internal ProjectsClient(Transport transport) => _transport = transport;

    public Task<IReadOnlyList<ProjectDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<ProjectDto>>(ApiRoutes.Projects, cancellationToken);

    public Task<ProjectDto> CreateAsync(SaveProjectRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ProjectDto>(HttpMethod.Post, ApiRoutes.Projects, request, cancellationToken);

    /// <summary>Replaces name, description and limit. <see cref="SaveProjectRequest.Archived"/> takes the project out of use.</summary>
    public Task<ProjectDto> UpdateAsync(Guid id, SaveProjectRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ProjectDto>(HttpMethod.Put, $"{ApiRoutes.Projects}/{id}", request, cancellationToken);
}

/// <summary>API keys. A key cannot create other keys: this needs a person's sign-in.</summary>
public sealed class ApiKeysClient
{
    private readonly Transport _transport;

    internal ApiKeysClient(Transport transport) => _transport = transport;

    public Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<ApiKeyDto>>(ApiRoutes.ApiKeys, cancellationToken);

    /// <summary>The key itself is in the result, and only there.</summary>
    public Task<CreateApiKeyResponse> CreateAsync(CreateApiKeyRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<CreateApiKeyResponse>(HttpMethod.Post, ApiRoutes.ApiKeys, request, cancellationToken);

    public Task RevokeAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync(HttpMethod.Delete, $"{ApiRoutes.ApiKeys}/{id}", null, cancellationToken);
}
