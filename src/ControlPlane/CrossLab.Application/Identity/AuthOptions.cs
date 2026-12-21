using System.ComponentModel.DataAnnotations;

namespace CrossLab.Application.Identity;

public enum RegistrationMode
{
    /// <summary>New accounts need an invitation.</summary>
    InviteOnly,

    /// <summary>Anybody who can reach the API may create an account and their own organization.</summary>
    Open,
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public RegistrationMode Registration { get; set; } = RegistrationMode.InviteOnly;

    /// <summary>
    /// Required to create the very first account, so that nobody else can claim a fresh installation.
    /// If empty, the API generates one at startup and writes it to its log until an account exists.
    /// </summary>
    public string? SetupToken { get; set; }

    [Range(1, 1440)]
    public int AccessTokenMinutes { get; set; } = 15;

    /// <summary>A sign-in ends after this long without use.</summary>
    [Range(1, 365)]
    public int RefreshTokenDays { get; set; } = 14;

    /// <summary>A sign-in ends after this long even if it is used every day.</summary>
    [Range(1, 365)]
    public int MaxSessionDays { get; set; } = 30;

    [Range(5, 1440)]
    public int PasswordResetMinutes { get; set; } = 60;

    [Range(1, 60)]
    public int InvitationDays { get; set; } = 7;

    [Range(8, 128)]
    public int MinPasswordLength { get; set; } = 12;

    /// <summary>Base URL of the dashboard, used in invitation and reset links.</summary>
    [Required]
    public Uri DashboardUrl { get; set; } = new("http://localhost:8080/");

    /// <summary>
    /// Sends cookies over HTTPS only. Null decides per request from its scheme, so a plain-HTTP laptop works
    /// and an HTTPS deployment is still safe. The production configuration sets it to true.
    /// </summary>
    public bool? SecureCookies { get; set; }
}

public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    /// <summary>Finished sessions, their events and empty test runs are deleted after this long.</summary>
    [Range(1, 3650)]
    public int SessionDays { get; set; } = 90;

    [Range(30, 3650)]
    public int AuditDays { get; set; } = 365;
}
