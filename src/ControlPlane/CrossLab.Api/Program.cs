using CrossLab.Api.Endpoints;
using CrossLab.Api.Gateway;
using CrossLab.Api.Hosting;
using CrossLab.Application;
using CrossLab.Infrastructure;
using CrossLab.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHostedService<NodeLivenessMonitor>();
builder.Services.AddHostedService<SessionCoordinatorService>();
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<GatewayForwarder>();
builder.Services.AddSingleton<ViewerTickets>();
builder.Services.AddHttpClient(nameof(WebDriverGateway), http => http.Timeout = TimeSpan.FromMinutes(2));
builder.Services.AddHttpClient(AndroidSessionEndpoints.HttpClientName, http => http.Timeout = TimeSpan.FromMinutes(3));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: false))
{
    await app.Services.InitializeDatabaseAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();
app.MapSystemEndpoints();
app.MapNodeEndpoints();
app.MapSessionEndpoints();
app.MapAndroidSessionEndpoints();
app.MapTestRunEndpoints();
app.MapWebDriverGateway();
app.MapPlaywrightGateway();

await app.RunAsync();

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
