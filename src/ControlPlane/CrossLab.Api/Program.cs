using CrossLab.Api.Access;
using CrossLab.Api.Endpoints;
using CrossLab.Api.Gateway;
using CrossLab.Api.Hosting;
using CrossLab.Api.Mcp;
using CrossLab.Application;
using CrossLab.Infrastructure;
using CrossLab.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Secrets can be files instead of environment variables (Docker or Kubernetes secrets): each file in this
// folder is a setting named after the file, e.g. ConnectionStrings__CrossLab or Auth__SetupToken.
var secrets = builder.Configuration["SecretsDirectory"] ?? Path.Combine(Path.DirectorySeparatorChar + "run", "secrets");
if (Directory.Exists(secrets))
{
    builder.Configuration.AddKeyPerFile(secrets, optional: true);
}

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHostedService<SetupTokenAnnouncer>();
builder.Services.AddHostedService<NodeLivenessMonitor>();
builder.Services.AddHostedService<SessionCoordinatorService>();
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<GatewayForwarder>();
builder.Services.AddSingleton<ViewerTickets>();
builder.Services.AddSingleton<AuthCookies>();
builder.Services.AddCrossLabRateLimits(builder.Configuration);
builder.Services.AddExceptionHandler<ConflictExceptionHandler>();
builder.Services.AddProblemDetails();

// Client addresses drive sign-in throttling and the audit trail, so they are taken from a proxy's headers
// only if that proxy's network is configured as trusted.
var trustedNetworks = builder.Configuration.GetSection("Proxy:TrustedNetworks").Get<string[]>() ?? [];
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = trustedNetworks.Length == 0
        ? ForwardedHeaders.None
        : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = builder.Configuration.GetValue("Proxy:ForwardLimit", 1);
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var network in trustedNetworks)
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});
builder.Services.AddCrossLabOpenApi();
builder.Services.AddCrossLabMcp();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<AccessMiddleware>();

if (app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: false))
{
    await app.Services.InitializeDatabaseAsync();
}

// Signed-in people and keys only, so that an installation does not describe itself to everybody.
app.MapOpenApi().Allow(app.Environment.IsDevelopment() ? AccessKind.Public : AccessKind.SignedIn);

app.MapHealthEndpoints();
app.MapMetricsEndpoints();
app.MapSystemEndpoints();
app.MapAuthEndpoints();
app.MapOrganizationEndpoints();
app.MapNodeEndpoints();
app.MapSessionEndpoints();
app.MapAndroidSessionEndpoints();
app.MapTestRunEndpoints();
app.MapOperationsEndpoints();
app.MapWebDriverGateway();
app.MapPlaywrightGateway();
app.MapCrossLabMcp();

await app.RunAsync();

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
