using CrossLab.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Hosts the real API in-process with an in-memory database instead of PostgreSQL.</summary>
public sealed class CrossLabApiFactory : WebApplicationFactory<Program>
{
    public const string RegistrationToken = "integration-test-registration-token";
    private readonly string _databaseName = $"crosslab-tests-{Guid.NewGuid()}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CrossLab", "Host=unused");
        builder.UseSetting("Nodes:RegistrationToken", RegistrationToken);
        builder.UseSetting("Database:MigrateOnStartup", "true");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<CrossLabDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<CrossLabDbContext>>();
            services.AddDbContext<CrossLabDbContext>(o => o.UseInMemoryDatabase(_databaseName));
        });
    }
}
