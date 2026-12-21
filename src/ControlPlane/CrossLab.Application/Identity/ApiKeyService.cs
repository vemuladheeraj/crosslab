using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Identity;
using CrossLab.Domain.Identity;

namespace CrossLab.Application.Identity;

/// <summary>Keys look like <c>clk_&lt;prefix&gt;_&lt;secret&gt;</c>: the prefix finds the key, the secret proves it.</summary>
public sealed class ApiKeyService(
    IOrganizationRepository organizations,
    IUserRepository users,
    AuditTrail audit,
    AccessContext access,
    TimeProvider clock)
{
    public const string Scheme = "clk_";
    private const int PrefixLength = 12;
    private const int MaxActiveKeys = 200;

    /// <summary>Last use is accurate to the minute, so a busy key does not write on every request.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await organizations.ListApiKeysAsync(cancellationToken).ConfigureAwait(false);
        return all.Where(MayManage).Select(ToDto).ToList();
    }

    public async Task<Result<CreateApiKeyResponse>> CreateAsync(CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > ApiKey.MaxNameLength)
        {
            return Error.Invalid("name", $"Enter a name of at most {ApiKey.MaxNameLength} characters.");
        }

        var scopes = request.Scopes ?? [];
        if (scopes.Count == 0 || scopes.Any(s => s is null || !Permissions.ApiKeyScopes.Contains(s)))
        {
            return Error.Invalid("scopes", $"Choose from: {string.Join(", ", Permissions.ApiKeyScopes.Order(StringComparer.Ordinal))}.");
        }

        if (scopes.FirstOrDefault(s => !access.Can(s)) is { } excess)
        {
            return Error.Forbidden($"You cannot create a key with '{excess}', which you do not have yourself.");
        }

        if (request.ExpiresInDays is < 1 or > 3650)
        {
            return Error.Invalid("expiresInDays", "Enter between 1 and 3650 days, or leave it empty.");
        }

        if (request.ProjectId is { } projectId
            && await organizations.FindProjectAsync(projectId, cancellationToken).ConfigureAwait(false) is null)
        {
            return Error.Invalid("projectId", "Unknown project.");
        }

        var now = clock.GetUtcNow();
        var existing = await organizations.ListApiKeysAsync(cancellationToken).ConfigureAwait(false);
        if (existing.Count(k => k.IsActive(now)) >= MaxActiveKeys)
        {
            return new Error(ErrorKind.LimitReached, "Too many active API keys. Revoke unused ones first.");
        }

        var prefix = RandomNumberGenerator.GetHexString(PrefixLength, lowercase: true);
        var secret = NodeSecrets.Generate();
        var key = ApiKey.Create(
            access.RequiredOrganizationId, request.ProjectId, access.UserId!.Value, request.Name, prefix,
            NodeSecrets.Hash(secret), scopes, request.ExpiresInDays is { } days ? now.AddDays(days) : null, now);
        organizations.Add(key);
        audit.Record("apikey.create", "apikey", key.Id, $"{key.Name}: {string.Join(' ', key.Scopes)}");
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CreateApiKeyResponse(ToDto(key), $"{Scheme}{prefix}_{secret}");
    }

    public async Task<Result<Done>> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        var key = await organizations.FindApiKeyAsync(id, cancellationToken).ConfigureAwait(false);
        if (key is null || !MayManage(key))
        {
            return Error.NotFound("The API key");
        }

        key.Revoke(clock.GetUtcNow());
        audit.Record("apikey.revoke", "apikey", id, key.Name);
        await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    public async Task<ApiKey?> AuthenticateAsync(string presented, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(presented);
        var body = presented.StartsWith(Scheme, StringComparison.Ordinal) ? presented[Scheme.Length..] : string.Empty;
        if (body.Length < PrefixLength + 2 || body[PrefixLength] != '_')
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var key = await organizations.FindApiKeyByPrefixAsync(body[..PrefixLength], cancellationToken).ConfigureAwait(false);
        if (key is null || !key.IsActive(now) || !NodeSecrets.Verify(body[(PrefixLength + 1)..], key.SecretHash))
        {
            return null;
        }

        if (key.LastUsedAt is null || now - key.LastUsedAt > TouchInterval)
        {
            await organizations.TouchApiKeyAsync(key.Id, now, cancellationToken).ConfigureAwait(false);
        }

        return key;
    }

    private bool MayManage(ApiKey key) => access.Can(Permissions.ApiKeysManage) || key.CreatedBy == access.UserId;

    private ApiKeyDto ToDto(ApiKey k) => new(
        k.Id, k.Name, $"{Scheme}{k.Prefix}", k.Scopes, k.ProjectId, k.CreatedBy, k.CreatedAt, k.ExpiresAt, k.LastUsedAt,
        k.RevokedAt is not null ? "Revoked" : k.IsActive(clock.GetUtcNow()) ? "Active" : "Expired");
}
