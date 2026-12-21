namespace CrossLab.Contracts.Identity;

/// <param name="SetupToken">Needed only for the first account of an installation.</param>
/// <param name="InvitationToken">Needed when registration is by invitation.</param>
/// <param name="OrganizationName">Names the organization created for the account when it joins by itself.</param>
public sealed record RegisterRequest(
    string Email,
    string Password,
    string DisplayName,
    string? SetupToken = null,
    string? InvitationToken = null,
    string? OrganizationName = null);

public sealed record LoginRequest(string Email, string Password);

/// <param name="RefreshToken">For clients without cookies. Browsers send it as a cookie.</param>
public sealed record RefreshRequest(string? RefreshToken = null);

/// <summary>
/// Tokens are included only for clients that ask for them with <c>?tokens=true</c>. Browsers receive
/// HttpOnly cookies and see only the times.
/// </summary>
public sealed record SignInResponse(
    UserDto User,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt,
    string? AccessToken = null,
    string? RefreshToken = null);

public sealed record UserDto(
    Guid Id,
    string Email,
    string DisplayName,
    string Status,
    bool IsPlatformAdmin,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt);

/// <summary>The signed-in actor, their organizations, and what they may do in the selected one.</summary>
public sealed record CurrentUserDto(
    UserDto User,
    IReadOnlyList<MembershipDto> Organizations,
    Guid? OrganizationId,
    string? Role,
    IReadOnlyList<string> Permissions);

public sealed record MembershipDto(Guid OrganizationId, string Name, string Role);

/// <summary>What the sign-in page needs to know before anybody is signed in.</summary>
public sealed record AuthStatusDto(bool SetupRequired, string Registration, int MinPasswordLength);

public sealed record UpdateProfileRequest(string? DisplayName = null, Guid? DefaultOrganizationId = null);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

public sealed record AuthSessionDto(
    Guid Id, string? Client, string? IpAddress, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, DateTimeOffset ExpiresAt, bool IsCurrent);

/// <summary>Contains a secret. Shown once, to the person who created it.</summary>
public sealed record SecretLinkDto(string Url, DateTimeOffset ExpiresAt, bool Emailed);

public sealed record SetUserStatusRequest(string Status);

public sealed record CreateOrganizationRequest(string Name);

public sealed record OrganizationDto(
    Guid Id, string Name, int? MaxConcurrentSessions, int? RetentionDays, IReadOnlyList<string> WarmPool, DateTimeOffset CreatedAt);

public sealed record UpdateOrganizationRequest(
    string Name, int? MaxConcurrentSessions = null, int? RetentionDays = null, IReadOnlyList<string>? WarmPool = null);

public sealed record MemberDto(
    Guid UserId, string Email, string DisplayName, string Role, string Status, DateTimeOffset JoinedAt,
    DateTimeOffset? LastLoginAt, IReadOnlyList<Guid> ProjectIds);

public sealed record ChangeRoleRequest(string Role);

public sealed record SetMemberProjectsRequest(IReadOnlyList<Guid> ProjectIds);

public sealed record TransferOwnershipRequest(Guid UserId);

public sealed record CreateInvitationRequest(string Email, string Role, IReadOnlyList<Guid>? ProjectIds = null);

public sealed record InvitationDto(
    Guid Id, string Email, string Role, string Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record CreateInvitationResponse(InvitationDto Invitation, SecretLinkDto Link);

/// <summary>An invitation token, sent in the body so that it never appears in a URL or log.</summary>
public sealed record InvitationTokenRequest(string Token);

/// <summary>Enough for the invited person to decide, shown only to holders of the invitation link.</summary>
public sealed record InvitationPreviewDto(string OrganizationName, string Email, string Role, DateTimeOffset ExpiresAt, bool HasAccount);

public sealed record ProjectDto(
    Guid Id, string Name, string? Description, int? MaxConcurrentSessions, DateTimeOffset CreatedAt, DateTimeOffset? ArchivedAt);

public sealed record SaveProjectRequest(
    string Name, string? Description = null, int? MaxConcurrentSessions = null, bool Archived = false);

public sealed record CreateApiKeyRequest(
    string Name, IReadOnlyList<string> Scopes, Guid? ProjectId = null, int? ExpiresInDays = null);

public sealed record ApiKeyDto(
    Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, Guid? ProjectId, Guid CreatedBy,
    DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? LastUsedAt, string Status);

/// <summary><see cref="Key"/> is shown only here.</summary>
public sealed record CreateApiKeyResponse(ApiKeyDto ApiKey, string Key);

public sealed record AuditEventDto(
    Guid Id, DateTimeOffset At, string Actor, bool ViaApiKey, string Action,
    string? TargetType, string? TargetId, string? Detail, string? IpAddress);
