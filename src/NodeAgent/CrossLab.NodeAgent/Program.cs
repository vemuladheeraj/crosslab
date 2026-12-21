using CrossLab.NodeAgent;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Gateway;
using CrossLab.NodeAgent.Host;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using CrossLab.NodeAgent.State;
using System.Security.Authentication;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});

// Secrets can be files (Docker secrets): each file in this folder is a setting named after the file,
// e.g. Agent__RegistrationToken.
var secrets = builder.Configuration["SecretsDirectory"] ?? Path.Combine(Path.DirectorySeparatorChar + "run", "secrets");
if (Directory.Exists(secrets))
{
    builder.Configuration.AddKeyPerFile(secrets, optional: true);
}

// Lets the agent run as a Windows Service (no-op when started from a console or on Linux).
builder.Services.AddWindowsService(o => o.ServiceName = "CrossLab Node Agent");

builder.Services.AddOptions<AgentOptions>()
    .Bind(builder.Configuration.GetSection(AgentOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RuntimeOptions>()
    .Bind(builder.Configuration.GetSection(RuntimeOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(
        o => string.IsNullOrWhiteSpace(o.EgressProxyContainer) || o.Connectivity == ContainerConnectivity.Network,
        "Agent:Runtime:EgressProxyContainer needs Connectivity=Network: published ports do not work on internal networks.")
    .ValidateOnStart();
builder.Services.AddOptions<GatewayOptions>()
    .Bind(builder.Configuration.GetSection(GatewayOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<AndroidOptions>()
    .Bind(builder.Configuration.GetSection(AndroidOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.WebHost.UseUrls(
    builder.Configuration[$"{GatewayOptions.SectionName}:{nameof(GatewayOptions.ListenUrl)}"] ?? new GatewayOptions().ListenUrl);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    // HTTP/2 would turn WebSocket upgrades into CONNECT requests, which these routes do not take.
    kestrel.ConfigureEndpointDefaults(endpoint => endpoint.Protocols = HttpProtocols.Http1);
    kestrel.ConfigureHttpsDefaults(https =>
    {
        https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
        var certificate = kestrel.ApplicationServices.GetRequiredService<GatewayCertificate>();
        https.ServerCertificateSelector = (_, _) => certificate.Current;
    });
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<GatewayCertificate>();
builder.Services.AddSingleton<AgentStateStore>();
builder.Services.AddSingleton<AgentIdentity>();
builder.Services.AddSingleton<HostUsage>();
builder.Services.AddSingleton<HostInfoProvider>();
builder.Services.AddSingleton<IDockerCli, DockerCli>();
builder.Services.AddSingleton<IBrowserRuntime, DockerBrowserRuntime>();
builder.Services.AddSingleton<RuntimeCapabilities>();
builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
builder.Services.AddSingleton<IAndroidHostEnvironment, AndroidHostEnvironment>();
builder.Services.AddSingleton<IAndroidHostDiscovery, AndroidHostDiscoveryService>();
builder.Services.AddSingleton<IAppiumDiscoveryService, AppiumDiscoveryService>();
builder.Services.AddSingleton<IAppiumProcessStore, AppiumProcessStore>();
builder.Services.AddHttpClient<IAppiumStatusProbe, AppiumStatusProbe>(http => http.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IAppiumServerService, AppiumServerService>();
builder.Services.AddSingleton<IUiAutomator2PortStore, UiAutomator2PortStore>();
builder.Services.AddSingleton<UiAutomator2SystemPortAllocator>();
builder.Services.AddHttpClient<IAppiumSessionClient, AppiumSessionClient>(http => http.Timeout = TimeSpan.FromSeconds(120))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IAppiumSessionService, AppiumSessionService>();
builder.Services.AddHttpClient("appium-evidence", http => http.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IAndroidAppService, AndroidAppService>();
builder.Services.AddSingleton<IAndroidEvidenceService, AndroidEvidenceService>();
builder.Services.AddSingleton<AndroidCapabilities>();
builder.Services.AddSingleton<IAndroidDeviceControl, AndroidDeviceControl>();
builder.Services.AddSingleton<AndroidStreamService>();
builder.Services.AddSingleton<IAvdProfileService, AvdProfileService>();
builder.Services.AddSingleton<IEmulatorProcessLauncher, EmulatorProcessLauncher>();
builder.Services.AddSingleton<IEmulatorProcessStore, EmulatorProcessStore>();
builder.Services.AddSingleton<IEmulatorProcessService, EmulatorProcessService>();
builder.Services.AddSingleton<IAndroidDeviceService, AndroidDeviceService>();
builder.Services.AddSingleton<IEmulatorReadinessService, EmulatorReadinessService>();
builder.Services.AddSingleton<SessionSupervisor>();
builder.Services.AddSingleton<IHostProcessTable, HostProcessTable>();
builder.Services.AddSingleton<AndroidResourceReservations>();
builder.Services.AddSingleton<AndroidSessionSupervisor>();
builder.Services.AddHttpClient<IBrowserProbe, BrowserProbe>(http => http.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddHttpClient<ControlPlaneClient>((sp, http) =>
{
    var url = sp.GetRequiredService<IOptions<AgentOptions>>().Value.ControlPlaneUrl!;
    http.BaseAddress = url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
    http.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpForwarder();
builder.Services.AddHostedService<AgentWorker>();
builder.Services.AddHostedService<SessionSyncWorker>();
builder.Services.AddHostedService<AndroidDiscoveryWorker>();
builder.Services.AddHostedService<AppiumWorker>();
builder.Services.AddHostedService<AndroidSessionWorker>();

var app = builder.Build();
app.UseWebSockets();
app.MapSessionGateway();
await app.RunAsync();
