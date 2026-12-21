using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Sessions;
using CrossLab.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>
/// Hosts the real API in-process. It uses an in-memory database, or a new PostgreSQL database per test when
/// CROSSLAB_TEST_POSTGRES holds a connection string for a disposable server, which also tests the migrations.
/// </summary>
public sealed class CrossLabApiFactory : WebApplicationFactory<Program>
{
    private readonly string _artifacts = Path.Combine(Path.GetTempPath(), $"crosslab-tests-{Guid.NewGuid():N}");
    public const string SetupToken = "integration-test-setup-token";
    public const string Password = "correct horse battery";
    public const string OwnerEmail = "owner@example.test";
    private readonly Lock _ownerLock = new();
    private SignInResponse? _owner;
    private bool _dropped;
    public const string RegistrationToken = "integration-test-registration-token";
    private static readonly string? Postgres = Environment.GetEnvironmentVariable("CROSSLAB_TEST_POSTGRES");
    private readonly string _databaseName = $"crosslab-tests-{Guid.NewGuid()}";

    /// <summary>Replaces <see cref="SetupToken"/>. Has to be set before the first request.</summary>
    public string? InstallationToken { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CrossLab", Postgres is null ? "Host=unused" : $"{Postgres};Database={_databaseName};Maximum Pool Size=10");
        builder.UseSetting("Nodes:RegistrationToken", RegistrationToken);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Sessions:CoordinatorEnabled", "false");
        builder.UseSetting("Artifacts:Directory", _artifacts);
        builder.UseSetting("Auth:SetupToken", InstallationToken ?? SetupToken);
        builder.UseSetting("Auth:Registration", "Open");
        builder.UseSetting("RateLimits:CredentialsPerMinute", "1000");

        builder.ConfigureTestServices(services =>
        {
            if (Postgres is null)
            {
                services.RemoveAll<DbContextOptions<CrossLabDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CrossLabDbContext>>();
                services.AddDbContext<CrossLabDbContext>(o => o.UseInMemoryDatabase(_databaseName));
            }

            services.RemoveAll<INodeGateway>();
            services.AddSingleton<INodeGateway, FakeNodeGateway>();
        });
    }

    /// <summary>
    /// <see cref="WebApplicationFactory{T}.CreateClient()"/> returns the owner of the default organization, who
    /// is also the first account and so the administrator of the installation.
    /// </summary>
    protected override void ConfigureClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Owner().AccessToken);
    }

    public HttpClient CreateAnonymousClient() => new(Server.CreateHandler()) { BaseAddress = new Uri("http://localhost/") };

    public HttpClient CreateClientFor(string credential)
    {
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return client;
    }

    /// <summary>Invites and registers a new member of the owner's organization.</summary>
    public async Task<(HttpClient Client, UserDto User)> AddMemberAsync(string role, IReadOnlyList<Guid>? projects = null)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test";
        using var owner = CreateClient();
        using var invited = await owner.PostAsJsonAsync(
            $"{ApiRoutes.Organization}/invitations", new CreateInvitationRequest(email, role, projects));
        invited.EnsureSuccessStatusCode();
        var link = (await invited.Content.ReadFromJsonAsync<CreateInvitationResponse>())!.Link.Url;
        return await RegisterAsync(email, invitation: link.Split('/')[^1]);
    }

    /// <summary>Registers somebody who shares no organization with the owner.</summary>
    public Task<(HttpClient Client, UserDto User)> AddOutsiderAsync()
    {
        _ = Owner();
        return RegisterAsync($"outsider-{Guid.NewGuid():N}@example.test", invitation: null);
    }

    private async Task<(HttpClient Client, UserDto User)> RegisterAsync(string email, string? invitation)
    {
        using var anonymous = CreateAnonymousClient();
        using var response = await anonymous.PostAsJsonAsync(
            $"{ApiRoutes.Auth}/register?tokens=true", new RegisterRequest(email, Password, "Test person", InvitationToken: invitation));
        response.EnsureSuccessStatusCode();
        var signIn = (await response.Content.ReadFromJsonAsync<SignInResponse>())!;
        return (CreateClientFor(signIn.AccessToken!), signIn.User);
    }

    private SignInResponse Owner()
    {
        lock (_ownerLock)
        {
            // ConfigureClient is synchronous, and the in-process server never needs this thread.
            return _owner ??= Task.Run(async () =>
            {
                using var anonymous = CreateAnonymousClient();
                using var response = await anonymous.PostAsJsonAsync(
                    $"{ApiRoutes.Auth}/register?tokens=true", new RegisterRequest(OwnerEmail, Password, "Owner", SetupToken));
                response.EnsureSuccessStatusCode();
                return (await response.Content.ReadFromJsonAsync<SignInResponse>())!;
            }).GetAwaiter().GetResult();
        }
    }

    /// <summary>The base class stops the server before it calls <see cref="Dispose(bool)"/>, which is too late for the database.</summary>
    public override async ValueTask DisposeAsync()
    {
        DropDatabase();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private void DropDatabase()
    {
        if (!_dropped && Postgres is not null)
        {
            _dropped = true; // Disposing runs more than once.
            using var scope = Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<CrossLabDbContext>().Database.EnsureDeleted();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DropDatabase();
        }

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

        public Task<IReadOnlyList<DownloadedFile>> GetDownloadsAsync(
            GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DownloadedFile>>([]);

        public Task<byte[]?> GetPerformanceLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>(null);

        public Task<bool> SetNetworkProfileAsync(
            GatewayTarget target, string webDriverSessionId, NetworkProfile? profile, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
