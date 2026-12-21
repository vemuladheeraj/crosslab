using System.ComponentModel.DataAnnotations;

namespace CrossLab.NodeAgent.Runtime;

/// <summary>How the agent reaches the browser containers it starts.</summary>
public enum ContainerConnectivity
{
    /// <summary>The agent runs on the Docker host: container ports are published on 127.0.0.1.</summary>
    PublishedPort,

    /// <summary>The agent is itself a container: it joins each session network and publishes nothing.</summary>
    Network,
}

public sealed class RuntimeOptions
{
    public const string SectionName = "Agent:Runtime";

    public bool Enabled { get; set; } = true;

    /// <summary>Path or name of the Docker CLI.</summary>
    [Required(AllowEmptyStrings = false)]
    public string DockerCommand { get; set; } = "docker";

    /// <summary>Browsers this node offers when Docker can run Linux containers (Selenium).</summary>
    public List<string> Browsers { get; } = [];

    /// <summary>Playwright browsers this node offers when Docker can run Linux containers.</summary>
    public List<string> PlaywrightBrowsers { get; } = [];

    /// <summary>Only images starting with one of these are ever run.</summary>
    public List<string> AllowedImagePrefixes { get; } = [];

    /// <summary>Optional pinned ffmpeg video recorder sidecar image (e.g. selenium/video:ffmpeg-9.0.3-20261212).</summary>
    public string? VideoImage { get; set; }

    public ContainerConnectivity Connectivity { get; set; } = ContainerConnectivity.PublishedPort;

    /// <summary>This agent's own container, for <see cref="ContainerConnectivity.Network"/>. Defaults to the host name.</summary>
    public string? SelfContainer { get; set; }

    /// <summary>
    /// A filtering proxy container. When set, session networks have no route out and this proxy is the
    /// browser's only way to reach anything. Needs <see cref="ContainerConnectivity.Network"/>.
    /// </summary>
    public string? EgressProxyContainer { get; set; }

    [Range(128, 8192)]
    public int ShmSizeMb { get; set; } = 1024;

    [Range(256, 32768)]
    public int PidsLimit { get; set; } = 2048;

    /// <summary>All session containers are removed after this long without contact with the control plane.</summary>
    [Range(15, 3600)]
    public int ControlPlaneLeaseSeconds { get; set; } = 60;

    [Range(10, 1800)]
    public int ReadinessTimeoutSeconds { get; set; } = 120;
}

public sealed class GatewayOptions
{
    public const string SectionName = "Agent:Gateway";

    /// <summary>
    /// Where the session gateway listens. Loopback unless the control plane is on another host. With https:// the
    /// agent makes its own certificate, which the control plane pins; use that whenever it is not loopback.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string ListenUrl { get; set; } = "http://127.0.0.1:5090";

    /// <summary>The address the control plane uses. Defaults to <see cref="ListenUrl"/>.</summary>
    public string? AdvertisedUrl { get; set; }

    public string EffectiveUrl => string.IsNullOrWhiteSpace(AdvertisedUrl) ? ListenUrl : AdvertisedUrl;
}
