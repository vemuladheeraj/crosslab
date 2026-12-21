using CrossLab.Application.Abstractions;
using CrossLab.Infrastructure.Artifacts;
using CrossLab.Infrastructure.Gateway;
using CrossLab.Infrastructure.Identity;
using CrossLab.Infrastructure.Persistence;
using CrossLab.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "CrossLab";
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. See README > Configuration.");

        services.AddDbContext<CrossLabDbContext>(options => options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history")));

        services.AddScoped<INodeRepository, NodeRepository>();
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOrganizationRepository, OrganizationRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();
        services.AddScoped<IReservationRepository, ReservationRepository>();
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.Configure<MailOptions>(configuration.GetSection(MailOptions.SectionName));
        services.AddSingleton<SmtpMailSender>();
        services.AddSingleton<IMailSender>(p => p.GetRequiredService<SmtpMailSender>());
        services.AddHostedService(p => p.GetRequiredService<SmtpMailSender>());
        services.AddSingleton<LocalArtifactStore>();
        services.AddSingleton<IArtifactStore>(p => p.GetRequiredService<LocalArtifactStore>());
        services.AddHostedService<ArtifactEncryptionWorker>();
        services.AddSingleton<NodeConnections>();
        services.AddSingleton<INodeGateway, HttpNodeGateway>();

        services.AddHealthChecks()
            .AddDbContextCheck<CrossLabDbContext>("database", tags: [ReadinessTag]);

        return services;
    }
}
