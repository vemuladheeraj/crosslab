using CrossLab.Application.Abstractions;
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

        services.AddHealthChecks()
            .AddDbContextCheck<CrossLabDbContext>("database", tags: [ReadinessTag]);

        return services;
    }
}
