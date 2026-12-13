using CrossLab.Application.Abstractions;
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
    private readonly string _artifacts = Path.Combine(Path.GetTempPath(), $"crosslab-tests-{Guid.NewGuid():N}");
    public const string RegistrationToken = "integration-test-registration-token";
    private readonly string _databaseName = $"crosslab-tests-{Guid.NewGuid()}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CrossLab", "Host=unused");
        builder.UseSetting("Nodes:RegistrationToken", RegistrationToken);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Sessions:CoordinatorEnabled", "false");
        builder.UseSetting("Artifacts:Directory", _artifacts);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<CrossLabDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<CrossLabDbContext>>();
            services.AddDbContext<CrossLabDbContext>(o => o.UseInMemoryDatabase(_databaseName));
            services.RemoveAll<INodeGateway>();
            services.AddSingleton<INodeGateway, FakeNodeGateway>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_artifacts))
        {
            Directory.Delete(_artifacts, recursive: true);
        }
    }

    private sealed class FakeNodeGateway : INodeGateway
    {
        public Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47]);

        public Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>(null);
    }
}
