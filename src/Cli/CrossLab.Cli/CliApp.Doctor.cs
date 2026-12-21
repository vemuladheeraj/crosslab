using CrossLab.Cli.Setup;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.System;

namespace CrossLab.Cli;

/// <summary>Finding out what is wrong: this computer, the connection, and the server's own checks.</summary>
internal sealed partial class CliApp
{
    private const string Connection = "Connection";

    private async Task DoctorAsync(CancellationToken ct)
    {
        var directory = _args.Option("directory");
        var config = CliConfig.Load(environment.ConfigDirectory);
        var url = _args.Option("url") ?? environment.Variable("CROSSLAB_URL") ?? config.Url;
        _args.RejectUnknown();
        var checks = new List<DiagnosticCheckDto>();
        var at = directory is null ? Installation.Find(environment.WorkingDirectory) : new Installation(directory);
        if (at is { Exists: true } && File.Exists(at.EnvPath))
        {
            checks.AddRange(await CheckInstallationAsync(at, ct).ConfigureAwait(false));
            url ??= AddressOf(at, new EnvFile(at.EnvPath)).Url;
        }
        else if (directory is not null)
        {
            throw new CliException($"There is no CrossLab installation in {at!.Directory}.", 5);
        }

        if (url is not null)
        {
            checks.AddRange(await CheckServerAsync(NormalizeUrl(url), config, ct).ConfigureAwait(false));
        }

        if (checks.Count == 0)
        {
            checks.Add(new("cli.config", Connection, null, DiagnosticStatus.Warning, "No server is configured, and no installation is in this folder.",
                "Run 'crosslab setup' to install CrossLab here, or 'crosslab login --url <server>'."));
        }

        var status = checks.Exists(c => c.Status == DiagnosticStatus.Error) ? DiagnosticStatus.Error
            : checks.Exists(c => c.Status == DiagnosticStatus.Warning) ? DiagnosticStatus.Warning : DiagnosticStatus.Ok;
        Print(new { status, version = OwnVersion, checks }, () =>
        {
            PrintChecks(checks);
            var (errors, warnings) = (checks.Count(c => c.Status == DiagnosticStatus.Error), checks.Count(c => c.Status == DiagnosticStatus.Warning));
            environment.Error.WriteLine(errors + warnings == 0 ? "No problems found." : $"{errors} errors, {warnings} warnings.");
        });
        _exitCode = status == DiagnosticStatus.Error ? 1 : 0;
    }

    private async Task<List<DiagnosticCheckDto>> CheckInstallationAsync(Installation at, CancellationToken ct)
    {
        var checks = await Docker.CheckAsync(ct).ConfigureAwait(false);
        checks.Add(Docker.CheckDisk(at.Directory));
        if (checks.Exists(c => c.Id is "local.docker" or "local.compose" && c.Status == DiagnosticStatus.Error))
        {
            return checks;
        }

        var env = new EnvFile(at.EnvPath);
        var valid = await Docker.ComposeAsync(at, ["config", "--quiet"], null, ct).ConfigureAwait(false);
        checks.Add(valid.Succeeded
            ? Docker.Check("config", DiagnosticStatus.Ok, "The Compose files and .env are valid.")
            : Docker.Check("config", DiagnosticStatus.Error, $"The settings are not valid: {Tail(valid)}", $"Correct .env in {at.Directory}, or run 'crosslab setup' there."));
        var isPublic = env.Get("CROSSLAB_DOMAIN") is not null;
        if (!isPublic && (env.Get("POSTGRES_PASSWORD") is null or "crosslab" || env.Get("CROSSLAB_REGISTRATION_TOKEN") is null or "dev-registration-token-change-me"))
        {
            checks.Add(Docker.Check("secrets", DiagnosticStatus.Warning, "The installation uses the published development passwords.",
                "Fine on your own computer. Install with 'crosslab setup' anywhere else."));
        }

        if (!valid.Succeeded)
        {
            return checks;
        }

        var states = await Docker.ComposeAsync(at, ["ps", "--all", "--format", "{{.Service}}\t{{.State}}\t{{.Health}}"], null, ct).ConfigureAwait(false);
        var services = states.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('\t')).ToList();
        var stopped = services.Where(s => s.Length > 1 && (s[1] != "running" || s.ElementAtOrDefault(2) == "unhealthy")).Select(s => s[0]).ToList();
        checks.Add(services.Count == 0
            ? Docker.Check("services", DiagnosticStatus.Error, "CrossLab is not running.", $"Run 'docker compose up -d' in {at.Directory}.")
            : stopped.Count > 0
                ? Docker.Check("services", DiagnosticStatus.Error, $"Not running: {string.Join(", ", stopped)}.", $"Look at 'docker compose logs {stopped[0]}' in {at.Directory}.")
                : Docker.Check("services", DiagnosticStatus.Ok, $"All {services.Count} services are running."));
        return checks;
    }

    private async Task<List<DiagnosticCheckDto>> CheckServerAsync(Uri url, CliConfig config, CancellationToken ct)
    {
        var checks = new List<DiagnosticCheckDto>();
        var anonymous = new CliConfig { CaCertificate = config.CaCertificate };
        SystemInfoDto info;
        using (var client = new CrossLabClient(environment, anonymous, url, apiKey: null))
        {
            try
            {
                var before = DateTimeOffset.UtcNow;
                info = await client.GetAsync<SystemInfoDto>(ApiRoutes.SystemInfo, ct).ConfigureAwait(false);
                checks.Add(Server("reachable", DiagnosticStatus.Ok, $"{url.GetLeftPart(UriPartial.Authority)} answers after {(DateTimeOffset.UtcNow - before).TotalMilliseconds:0} ms."));
            }
            catch (Exception ex) when (ex is HttpRequestException or CliException or System.Text.Json.JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                checks.Add(Server("reachable", DiagnosticStatus.Error, $"{url.GetLeftPart(UriPartial.Authority)} does not answer as CrossLab: {ex.InnerException?.Message ?? ex.Message}",
                    "Check the address, the network and any proxy in between. For a private certificate authority use 'crosslab login --ca-certificate <file>'."));
                return checks;
            }
        }

        checks.Add(Compatible(OwnVersion, info.Version)
            ? Server("version", DiagnosticStatus.Ok, $"The server has version {info.Version.Split('+')[0]}, this command {OwnVersion}.")
            : Server("version", DiagnosticStatus.Warning, $"The server has version {info.Version.Split('+')[0]}, this command {OwnVersion}.", "Use the command of the same version."));
        if ((info.ServerTime - DateTimeOffset.UtcNow).Duration() > TimeSpan.FromMinutes(2))
        {
            checks.Add(Server("clock", DiagnosticStatus.Warning, "The clocks of this computer and the server differ by more than two minutes.", "Synchronize both with a time server."));
        }

        if (config.CredentialKind is null && string.IsNullOrEmpty(environment.Variable("CROSSLAB_API_KEY")))
        {
            checks.Add(Server("sign-in", DiagnosticStatus.Warning, "Not signed in, so the server's own checks are left out.", "Run 'crosslab login'."));
            return checks;
        }

        try
        {
            using var client = Connect();
            var me = await client.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", ct).ConfigureAwait(false);
            checks.Add(Server("sign-in", DiagnosticStatus.Ok, $"Signed in as {me.User.Email} with {me.Permissions.Count} permissions."));
            checks.AddRange((await client.GetAsync<DiagnosticsDto>(ApiRoutes.Diagnostics, ct).ConfigureAwait(false)).Checks);
        }
        catch (CliException ex) when (ex.ExitCode is 3)
        {
            checks.Add(Server("sign-in", DiagnosticStatus.Error, "The credential is not accepted.", "Run 'crosslab login' again, or create a new API key."));
        }
        catch (CliException ex) when (ex.ExitCode is 4)
        {
            checks.Add(Server("permission", DiagnosticStatus.Warning, "This credential may not see the nodes, so their checks are left out.", "Use one with the permission nodes:view."));
        }

        return checks;
    }

    private async Task SupportBundleAsync(CancellationToken ct)
    {
        var file = _args.Option("out") ?? $"crosslab-support-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.zip";
        using var client = Connect();
        var size = await client.DownloadAsync(ApiRoutes.SupportBundle, file, ct).ConfigureAwait(false);
        Print(new { file = Path.GetFullPath(file), bytes = size }, () => Out.WriteLine(
            $"{file}  {Size(size)}\nIt contains versions, node states and recent failures, but no passwords, keys, addresses of sessions or evidence. Read it before you share it."));
    }

    private static DiagnosticCheckDto Server(string id, string status, string summary, string? action = null) =>
        new("connection." + id, Connection, null, status, summary, action);

    private void PrintChecks(IReadOnlyList<DiagnosticCheckDto> checks)
    {
        foreach (var check in checks.Where(c => c.Status != DiagnosticStatus.Off))
        {
            var mark = check.Status switch { DiagnosticStatus.Ok => "ok     ", DiagnosticStatus.Warning => "warning", _ => "ERROR  " };
            environment.Error.WriteLine($"  {mark}  {(check.Subject is null ? string.Empty : check.Subject + ": ")}{check.Summary}");
            if (check.Action is not null && check.Status != DiagnosticStatus.Ok)
            {
                environment.Error.WriteLine($"           {check.Action}");
            }
        }
    }
}
