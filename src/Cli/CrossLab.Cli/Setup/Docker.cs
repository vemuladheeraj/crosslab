using System.Globalization;
using System.Text.Json;
using CrossLab.Contracts.Operations;

namespace CrossLab.Cli.Setup;

/// <summary>Docker and Compose, called through their command line, which every installation needs anyway.</summary>
internal sealed class Docker(IMachine machine)
{
    public static readonly Version MinimumCompose = new(2, 24);

    /// <summary>Checks Docker, Compose and the resources that Docker may use.</summary>
    public async Task<List<DiagnosticCheckDto>> CheckAsync(CancellationToken ct)
    {
        var checks = new List<DiagnosticCheckDto>();
        var info = await machine.RunAsync("docker", ["info", "--format", "{{json .}}"], null, null, ct).ConfigureAwait(false);
        if (info.ExitCode == -1)
        {
            checks.Add(Check("docker", DiagnosticStatus.Error, "Docker is not installed.",
                OperatingSystem.IsLinux()
                    ? "Install Docker Engine with the Compose plugin: https://docs.docker.com/engine/install/"
                    : "Install Docker Desktop: https://docs.docker.com/desktop/"));
            return checks;
        }

        if (!info.Succeeded || !TryRead(info.Output, out var system) || Text(system, "ServerVersion") is not { Length: > 0 } version)
        {
            checks.Add(Check("docker", DiagnosticStatus.Error, "Docker is installed but does not answer.",
                OperatingSystem.IsLinux()
                    ? "Start it with 'sudo systemctl start docker', and add yourself to the docker group if the socket refuses you."
                    : "Start Docker Desktop and wait until it says that it is running."));
            return checks;
        }

        if (Text(system, "OSType") is { } type && type != "linux")
        {
            checks.Add(Check("docker", DiagnosticStatus.Error, $"Docker runs {type} containers.", "Switch Docker Desktop to Linux containers."));
            return checks;
        }

        var memory = Number(system, "MemTotal") / 1024 / 1024;
        checks.Add(Check("docker", DiagnosticStatus.Ok, $"Docker {version} is running."));
        checks.Add(memory switch
        {
            0 => Check("memory", DiagnosticStatus.Warning, "Docker does not say how much memory it has."),
            < 1900 => Check("memory", DiagnosticStatus.Error, $"Docker has only {Gb(memory)} of memory.", "Give it at least 4 GB. Each browser session uses 2 GB."),
            < 3900 => Check("memory", DiagnosticStatus.Warning, $"Docker has {Gb(memory)} of memory: enough for one browser at a time.", "Give it 8 GB or more for parallel sessions."),
            _ => Check("memory", DiagnosticStatus.Ok, $"Docker has {Gb(memory)} of memory and {Number(system, "NCPU")} CPUs."),
        });

        var compose = await machine.RunAsync("docker", ["compose", "version", "--short"], null, null, ct).ConfigureAwait(false);
        var text = compose.Output.Trim().TrimStart('v');
        checks.Add(compose.Succeeded && Version.TryParse(text.Split('-', '+')[0], out var number)
            ? number >= MinimumCompose
                ? Check("compose", DiagnosticStatus.Ok, $"Docker Compose {text} is installed.")
                : Check("compose", DiagnosticStatus.Error, $"Docker Compose {text} is too old.", $"Update to {MinimumCompose} or newer.")
            : Check("compose", DiagnosticStatus.Error, "Docker Compose is missing.", "Install the Compose plugin: https://docs.docker.com/compose/install/"));
        return checks;
    }

    public DiagnosticCheckDto CheckDisk(string directory) => machine.FreeDiskMb(directory) switch
    {
        null => Check("disk", DiagnosticStatus.Warning, "The free disk space is unknown."),
        < 6 * 1024 and var free => Check("disk", DiagnosticStatus.Error, $"Only {Gb(free)} of disk space is free.", "Free at least 6 GB. The browser images need most of it."),
        < 15 * 1024 and var free => Check("disk", DiagnosticStatus.Warning, $"{Gb(free)} of disk space is free.", "All browser images together need about 15 GB."),
        var free => Check("disk", DiagnosticStatus.Ok, $"{Gb(free.Value)} of disk space is free."),
    };

    public async Task<bool> VolumeExistsAsync(string name, CancellationToken ct) =>
        (await machine.RunAsync("docker", ["volume", "inspect", name], null, null, ct).ConfigureAwait(false)).Succeeded;

    public async Task<bool> ContainerExistsAsync(string name, CancellationToken ct) =>
        (await machine.RunAsync("docker", ["container", "inspect", name], null, null, ct).ConfigureAwait(false)).Succeeded;

    /// <summary>The first network 172.30.x.0/24 that no other Docker network uses.</summary>
    public async Task<string> FreeSubnetAsync(CancellationToken ct)
    {
        var ids = await machine.RunAsync("docker", ["network", "ls", "--quiet"], null, null, ct).ConfigureAwait(false);
        var used = string.Empty;
        if (ids.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } networks)
        {
            used = (await machine.RunAsync(
                "docker", ["network", "inspect", "--format", "{{range .IPAM.Config}}{{.Subnet}} {{end}}", .. networks], null, null, ct).ConfigureAwait(false)).Output;
        }

        var taken = used.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => System.Net.IPNetwork.TryParse(s, out var network) ? network : default)
            .ToList();
        for (var third = 250; third > 0; third--)
        {
            var candidate = System.Net.IPNetwork.Parse($"172.30.{third}.0/24");
            if (!taken.Any(t => t.Contains(candidate.BaseAddress) || candidate.Contains(t.BaseAddress)))
            {
                return candidate.ToString();
            }
        }

        throw new CliException("Every network 172.30.x.0/24 is in use. Set CROSSLAB_SUBNET in .env to a free one.");
    }

    /// <summary>Compose reads the project name, files and settings from the installation's .env.</summary>
    public Task<ProcessResult> ComposeAsync(Installation at, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken ct) =>
        machine.RunAsync("docker", ["compose", "--project-directory", at.Directory, "--env-file", at.EnvPath, .. ComposeFiles(at), .. arguments], at.Directory, line, ct);

    /// <summary>Named explicitly: COMPOSE_FILE from the caller's environment must not lead to another installation.</summary>
    private static IEnumerable<string> ComposeFiles(Installation at)
    {
        var env = new EnvFile(at.EnvPath);
        yield return "--project-name";
        yield return env.Get("COMPOSE_PROJECT_NAME") ?? "crosslab";
        foreach (var file in (env.Get("COMPOSE_FILE") ?? "docker-compose.yml").Split([';', ':'], StringSplitOptions.RemoveEmptyEntries))
        {
            yield return "--file";
            yield return Path.Combine([at.Directory, .. file.Split('/')]);
        }
    }

    public static DiagnosticCheckDto Check(string id, string status, string summary, string? action = null) =>
        new("local." + id, "This computer", null, status, summary, action);

    private static string Gb(long mb) => string.Create(CultureInfo.InvariantCulture, $"{mb / 1024.0:0.#} GB");

    private static bool TryRead(string json, out JsonElement element)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            element = document.RootElement.Clone();
            return element.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            element = default;
            return false;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : 0;
}
