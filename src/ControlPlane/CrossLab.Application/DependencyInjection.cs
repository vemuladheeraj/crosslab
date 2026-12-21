using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NodeOptions>()
            .Bind(configuration.GetSection(NodeOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                o => o.RegistrationToken.Length is 0 or >= 16,
                "Nodes:RegistrationToken must have at least 16 characters, or be empty to allow only pairing codes.")
            .ValidateOnStart();

        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => string.IsNullOrEmpty(o.SetupToken) || o.SetupToken.Length >= 16, "Auth:SetupToken must have at least 16 characters.")
            .ValidateOnStart();
        services.AddOptions<RetentionOptions>()
            .Bind(configuration.GetSection(RetentionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ExtensionOptions>().Bind(configuration.GetSection(ExtensionOptions.SectionName));
        services.AddSingleton<ExtensionCatalogue>();

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection(SessionOptions.SectionName))
            .PostConfigure<ExtensionCatalogue>((options, extensions) => extensions.ApplyTo(options))
            .ValidateDataAnnotations()
            .Validate(
                o => o.Environments.Values.All(e => e.Browser.Length > 0
                    && e.Image.Contains(':', StringComparison.Ordinal)
                    && !e.Image.EndsWith(":latest", StringComparison.Ordinal)
                    && Enum.TryParse<Domain.Sessions.SessionEngine>(e.Engine, ignoreCase: true, out _)),
                "Every environment needs a browser name, a valid engine (Selenium or Playwright), and a pinned image tag (not 'latest').")
            .ValidateOnStart();
        services.AddOptions<ArtifactOptions>()
            .Bind(configuration.GetSection(ArtifactOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ArtifactService>();
        services.AddScoped<SessionService>();
        services.AddScoped<TemplateService>();
        services.AddScoped<TestRunService>();
        services.AddScoped<TestResultService>();
        services.AddScoped<DiagnosticsService>();
        services.AddScoped<SupportBundleService>();
        services.AddScoped<SessionCoordinator>();
        services.AddScoped<NodeSessionSyncService>();
        services.AddScoped<NodeService>();
        services.AddScoped<NodeAdminService>();
        services.AddScoped<WarmPool>();
        services.AddScoped<ReservationService>();
        services.AddScoped<FleetService>();
        services.AddScoped<RetentionService>();

        services.AddScoped<AccessContext>();
        services.AddScoped<AccessResolver>();
        services.AddScoped<AuditTrail>();
        services.AddSingleton<SetupGate>();
        services.AddScoped<AuthService>();
        services.AddScoped<PasswordService>();
        services.AddScoped<InvitationService>();
        services.AddScoped<OrganizationService>();
        services.AddScoped<MemberService>();
        services.AddScoped<ProjectService>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<UserAdminService>();
        return services;
    }
}
