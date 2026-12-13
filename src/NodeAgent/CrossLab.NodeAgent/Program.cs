using CrossLab.NodeAgent;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Host;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

// Lets the agent run as a Windows Service (no-op when started from a console or on Linux).
builder.Services.AddWindowsService(o => o.ServiceName = "CrossLab Node Agent");

builder.Services.AddOptions<AgentOptions>()
    .Bind(builder.Configuration.GetSection(AgentOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<AgentStateStore>();
builder.Services.AddSingleton<HostInfoProvider>();
builder.Services.AddHttpClient<ControlPlaneClient>((sp, http) =>
{
    var url = sp.GetRequiredService<IOptions<AgentOptions>>().Value.ControlPlaneUrl!;
    http.BaseAddress = url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
    http.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHostedService<AgentWorker>();

await builder.Build().RunAsync();
