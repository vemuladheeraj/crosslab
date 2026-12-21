using System.Text.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.System;

namespace CrossLab.Cli;

/// <summary>Which commands exist. Dispatch and shell completion both read this one list.</summary>
internal sealed partial class CliApp
{
    /// <param name="Sub">Empty for commands without one, and for the default of a group.</param>
    /// <param name="Options">Offered by shell completion. Each command refuses options that it does not read.</param>
    internal sealed record Command(string Name, string Sub, string Options, Func<CliApp, CancellationToken, Task> Run);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["session"] = "sessions",
        ["run"] = "runs",
        ["node"] = "nodes",
        ["artifact"] = "artifacts",
        ["key"] = "keys",
        ["template"] = "templates",
        ["organizations"] = "orgs",
        ["organization"] = "orgs",
        ["org"] = "orgs",
        ["project"] = "projects",
        ["environments"] = "envs",
        ["environment"] = "envs",
        ["env"] = "envs",
        ["device"] = "devices",
        ["reservation"] = "reservations",
    };

    internal static readonly IReadOnlyList<Command> Commands =
    [
        new("setup", "", "profile directory stack domain internal-tls port api-port postgres-port http-port https-port email name organization password-stdin yes dry-run no-start", (a, ct) => a.SetupAsync(ct)),
        new("doctor", "", "directory", (a, ct) => a.DoctorAsync(ct)),
        new("upgrade", "", "directory out skip-backup yes", (a, ct) => a.UpgradeAsync(ct)),
        new("backup", "", "directory out", (a, ct) => a.BackupAsync(ct)),
        new("restore", "", "directory version yes", (a, ct) => a.RestoreAsync(ct)),
        new("support-bundle", "", "out", (a, ct) => a.SupportBundleAsync(ct)),
        new("version", "", "check", (a, ct) => a.VersionAsync(ct)),
        new("config", "show", "", (a, ct) => a.ShowConfigAsync(ct)),
        new("config", "set", "", (a, ct) => a.SetConfigAsync(ct)),
        new("completion", "", "", (a, ct) => a.CompletionAsync(ct)),
        new("login", "", "email password-stdin api-key-stdin ca-certificate", (a, ct) => a.LoginAsync(ct)),
        new("logout", "", "", (a, ct) => a.LogoutAsync(ct)),
        new("whoami", "", "", (a, ct) => a.WhoAmIAsync(ct)),
        new("status", "", "", (a, ct) => a.StatusAsync(ct)),
        new("orgs", "list", "", (a, ct) => a.OrganizationsAsync(ct)),
        new("orgs", "use", "", (a, ct) => a.UseOrganizationAsync(ct)),
        new("orgs", "create", "", (a, ct) => a.CreateOrganizationAsync(ct)),
        new("projects", "list", "", (a, ct) => a.ProjectsAsync(ct)),
        new("projects", "use", "", (a, ct) => a.UseProjectAsync(ct)),
        new("projects", "create", "description limit", (a, ct) => a.CreateProjectAsync(ct)),
        new("envs", "list", "", (a, ct) => a.EnvironmentsAsync(ct)),
        new("nodes", "list", "", (a, ct) => a.NodesAsync(ct)),
        new("nodes", "show", "", (a, ct) => a.NodeAsync(ct)),
        new("nodes", "diagnose", "", (a, ct) => a.DiagnoseNodesAsync(ct)),
        new("nodes", "pair", "", (a, ct) => a.PairNodeAsync(ct)),
        new("nodes", "drain", "", (a, ct) => a.ChangeNodeAsync("drain", ct)),
        new("nodes", "resume", "", (a, ct) => a.ChangeNodeAsync("undrain", ct)),
        new("devices", "list", "", (a, ct) => a.DevicesAsync(ct)),
        new("reservations", "list", "", (a, ct) => a.ReservationsAsync(ct)),
        new("reservations", "create", "node avd from hours note", (a, ct) => a.CreateReservationAsync(ct)),
        new("reservations", "cancel", "", (a, ct) => a.CancelReservationAsync(ct)),
        new("templates", "list", "", (a, ct) => a.TemplatesAsync(ct)),
        new("templates", "show", "", (a, ct) => a.TemplateAsync(ct)),
        new("templates", "save", "file", (a, ct) => a.SaveTemplateAsync(ct)),
        new("templates", "delete", "", (a, ct) => a.DeleteTemplateAsync(ct)),
        new("sessions", "list", "state engine run limit", (a, ct) => a.SessionsAsync(ct)),
        new("sessions", "show", "", (a, ct) => a.SessionAsync(ct)),
        new("sessions", "create", "template mode avd name tag network capture-network record-video screen locale time-zone cpu memory timeout run wait wait-timeout", (a, ct) => a.CreateSessionAsync(ct)),
        new("sessions", "wait", "timeout", (a, ct) => a.WaitSessionAsync(ct)),
        new("sessions", "stop", "", (a, ct) => a.StopSessionAsync(ct)),
        new("sessions", "events", "", (a, ct) => a.EventsAsync(ct)),
        new("exec", "", "template mode avd name tag network capture-network record-video screen locale time-zone cpu memory timeout wait-timeout run run-name branch commit results format evidence", (a, ct) => a.ExecAsync(ct)),
        new("artifacts", "list", "", (a, ct) => a.ArtifactsAsync(ct)),
        new("artifacts", "download", "out", (a, ct) => a.DownloadAsync(ct)),
        new("runs", "list", "status branch search limit", (a, ct) => a.RunsAsync(ct)),
        new("runs", "show", "", (a, ct) => a.RunAsync(ct)),
        new("runs", "create", "branch commit external-id tag", (a, ct) => a.CreateRunAsync(ct)),
        new("runs", "complete", "status summary", (a, ct) => a.CompleteRunAsync(ct)),
        new("runs", "import", "format", (a, ct) => a.ImportResultsAsync(ct)),
        new("runs", "results", "outcome category search limit", (a, ct) => a.ResultsAsync(ct)),
        new("runs", "compare", "", (a, ct) => a.CompareRunsAsync(ct)),
        new("keys", "list", "", (a, ct) => a.KeysAsync(ct)),
        new("keys", "create", "scope project days", (a, ct) => a.CreateKeyAsync(ct)),
        new("keys", "revoke", "", (a, ct) => a.RevokeKeyAsync(ct)),
    ];

    /// <summary>Resolves aliases, and "sessions &lt;id&gt;" to "sessions show &lt;id&gt;".</summary>
    internal static void Normalize(List<string> words)
    {
        words[0] = Aliases.GetValueOrDefault(words[0], words[0]);
        ImplyVerb(words);
    }

    /// <summary>What is wrong with a command line that the documentation shows; null if nothing is.</summary>
    internal static string? Check(IReadOnlyList<string> args)
    {
        var words = new List<string>();
        var options = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                words.Add(args[i]);
                continue;
            }

            var name = args[i][2..].Split('=')[0];
            options.Add(name);
            if (!Flags.Contains(name) && !args[i].Contains('=', StringComparison.Ordinal) && ++i >= args.Count)
            {
                return $"--{name} needs a value";
            }
        }

        if (words is ["help", ..])
        {
            return null;
        }

        Normalize(words);
        var command = Commands.FirstOrDefault(c => c.Name == words[0] && (c.Sub.Length == 0 || words.Count == 1 || c.Sub == words[1]));
        return command is null ? "no such command"
            : options.Find(o => o is not ("json" or "url") && !command.Options.Split(' ').Contains(o)) is { } unknown ? $"no option --{unknown}"
            : null;
    }

    private Task DispatchAsync(CancellationToken ct)
    {
        var words = _args.Words;
        if (words[0] == "__complete")
        {
            Complete([.. words.Skip(1)]);
            return Task.CompletedTask;
        }

        var group = Commands.Where(c => c.Name == words[0]).ToList();
        var command = group is [{ Sub: "" }] ? group[0]
            : words.Count == 1 ? group.FirstOrDefault()
            : group.Find(c => c.Sub == words[1]);
        if (command is not null)
        {
            return command.Run(this, ct);
        }

        throw new CliException(group.Count > 0
            ? $"'{words[0]}' has no '{words[1]}'. It has: {string.Join(", ", group.Select(c => c.Sub))}."
            : $"Unknown command '{words[0]}'. See 'crosslab help'.", 2);
    }

    // ----- Version, configuration and completion -----

    /// <summary>Asks GitHub for newer releases only with --check: the CLI contacts nobody else by itself.</summary>
    private async Task VersionAsync(CancellationToken ct)
    {
        var check = _args.Flag("check");
        var config = CliConfig.Load(environment.ConfigDirectory);
        var url = _args.Option("url") ?? environment.Variable("CROSSLAB_URL") ?? config.Url;
        _args.RejectUnknown();
        string? server = null, latest = null;
        if (check)
        {
            if (url is not null)
            {
                using var client = new CrossLabClient(environment, new CliConfig { CaCertificate = config.CaCertificate }, NormalizeUrl(url), apiKey: null);
                server = (await client.GetAsync<SystemInfoDto>(ApiRoutes.SystemInfo, ct).ConfigureAwait(false)).Version.Split('+')[0];
            }

            latest = await LatestReleaseAsync(ct).ConfigureAwait(false);
        }

        var newer = Version.TryParse(latest, out var last) && last > Version.Parse(OwnVersion);
        Print(new { version = OwnVersion, server, latest, updateAvailable = check && latest is not null ? newer : (bool?)null }, () =>
        {
            Out.WriteLine(OwnVersion);
            if (!check)
            {
                return;
            }

            if (server is not null)
            {
                Out.WriteLine($"Server: {server}{(Compatible(OwnVersion, server) ? string.Empty : ". Use the command of the same version.")}");
            }

            Out.WriteLine(latest is null ? "No published release was found."
                : newer ? $"Version {latest} is available: https://github.com/vemuladheeraj/crosslab/releases/latest"
                : "This is the latest release.");
        });
    }

    private async Task<string?> LatestReleaseAsync(CancellationToken ct)
    {
        using var http = CrossLabClient.CreateHttp(environment, new CliConfig());
        http.Timeout = TimeSpan.FromSeconds(15);
        using var response = await http.GetAsync(new Uri("https://api.github.com/repos/vemuladheeraj/crosslab/releases/latest"), ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return document.RootElement.TryGetProperty("tag_name", out var tag) ? tag.GetString()?.TrimStart('v') : null;
    }

    /// <summary>The same rule as in the SDKs: the same major version, and a server that is not older.</summary>
    internal static bool Compatible(string own, string server) =>
        !Version.TryParse(own.Split('+', '-')[0], out var a) || !Version.TryParse(server.Split('+', '-')[0], out var b)
        || (a.Major == b.Major && b.Minor >= a.Minor);

    private static readonly string[] Variables =
        ["CROSSLAB_URL", "CROSSLAB_API_KEY", "CROSSLAB_ORGANIZATION", "CROSSLAB_PROJECT", "CROSSLAB_CA_CERTIFICATE", "CROSSLAB_CONFIG_DIR"];

    private Task ShowConfigAsync(CancellationToken ct)
    {
        _args.RejectUnknown();
        var config = CliConfig.Load(environment.ConfigDirectory);
        var fromEnvironment = Variables.Where(v => !string.IsNullOrEmpty(environment.Variable(v))).ToList();
        var view = new
        {
            file = CliConfig.PathIn(environment.ConfigDirectory),
            url = config.Url,
            credential = config.CredentialKind,
            organizationId = config.OrganizationId,
            projectId = config.ProjectId,
            caCertificate = config.CaCertificate,
            environmentVariables = fromEnvironment,
        };
        Print(view, () => Facts(
            ("File", view.file), ("Server", view.url ?? "-"), ("Signed in with", view.credential switch { "apikey" => "an API key", "password" => "a password", _ => "nothing" }),
            ("Organization", view.organizationId?.ToString() ?? "default"), ("Project", view.projectId?.ToString() ?? "default"),
            ("Certificate authority", view.caCertificate ?? "the system's"), ("Overridden by", fromEnvironment.Count > 0 ? string.Join(", ", fromEnvironment) : "nothing")));
        return Task.CompletedTask;
    }

    private async Task SetConfigAsync(CancellationToken ct)
    {
        var name = _args.Word(2, "setting: url, ca-certificate, organization or project");
        var value = _args.Word(3, "value, or 'none'");
        switch (name)
        {
            case "organization":
                _args.Words.RemoveRange(0, _args.Words.Count);
                _args.Words.AddRange(["orgs", "use", value]);
                await UseOrganizationAsync(ct).ConfigureAwait(false);
                return;
            case "project":
                _args.Words.RemoveRange(0, _args.Words.Count);
                _args.Words.AddRange(["projects", "use", value]);
                await UseProjectAsync(ct).ConfigureAwait(false);
                return;
        }

        _args.RejectUnknown();
        var config = CliConfig.Load(environment.ConfigDirectory);
        switch (name)
        {
            case "url":
                // A credential must not be sent to another server than the one it was made for.
                var url = NormalizeUrl(value).AbsoluteUri;
                if (config.Url != url)
                {
                    config.ForgetCredentials();
                    (config.Url, config.OrganizationId, config.ProjectId) = (url, null, null);
                }

                break;
            case "ca-certificate":
                config.CaCertificate = value == "none" ? null
                    : File.Exists(value) ? Path.GetFullPath(value)
                    : throw new CliException($"There is no file {value}.", 2);
                break;
            default:
                throw new CliException($"There is no setting '{name}'. Use url, ca-certificate, organization or project.", 2);
        }

        config.Save(environment.ConfigDirectory);
        Print(new { name, value }, () => Out.WriteLine($"{name} is {value}.{(name == "url" && config.CredentialKind is null ? " Sign in with 'crosslab login'." : string.Empty)}"));
    }

    private Task CompletionAsync(CancellationToken ct)
    {
        var shell = _args.Word(1, "shell: powershell, bash, zsh or fish");
        _args.RejectUnknown();
        Out.Write(shell switch
        {
            "powershell" or "pwsh" => """
                # Add to $PROFILE:  crosslab completion powershell | Out-String | Invoke-Expression
                Register-ArgumentCompleter -Native -CommandName crosslab -ScriptBlock {
                    param($word, $ast, $position)
                    $words = @($ast.CommandElements | Select-Object -Skip 1 | Where-Object { $_.Extent.EndOffset -lt $position } | ForEach-Object { $_.Extent.Text })
                    crosslab __complete -- @words $(if ($word) { $word } else { '-' }) | ForEach-Object {
                        [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)
                    }
                }

                """,
            "bash" => """
                # Add to ~/.bashrc:  source <(crosslab completion bash)
                _crosslab() {
                    local word="${COMP_WORDS[COMP_CWORD]}"
                    mapfile -t COMPREPLY < <(crosslab __complete -- "${COMP_WORDS[@]:1:COMP_CWORD-1}" "${word:--}")
                }
                complete -o default -F _crosslab crosslab

                """,
            "zsh" => """
                # Add to ~/.zshrc after compinit:  source <(crosslab completion zsh)
                _crosslab() {
                    local -a found
                    found=("${(@f)$(crosslab __complete -- "${(@)words[2,CURRENT-1]}" "${words[CURRENT]:--}")}")
                    compadd -- $found
                }
                compdef _crosslab crosslab

                """,
            "fish" => """
                # Save as ~/.config/fish/completions/crosslab.fish
                complete -c crosslab -f -a '(set -l t (commandline -opc); set -l w (commandline -ct); crosslab __complete -- $t[2..-1] (test -n "$w"; and echo -- $w; or echo -))'

                """,
            _ => throw new CliException($"There is no completion for '{shell}'. Use powershell, bash, zsh or fish.", 2),
        });
        return Task.CompletedTask;
    }

    /// <summary>Prints what can follow. The last word is the unfinished one; "-" stands for an empty one.</summary>
    private void Complete(IReadOnlyList<string> words)
    {
        var unfinished = words.Count == 0 || words[^1] == "-" ? string.Empty : words[^1];
        var before = words.SkipLast(1).Where(w => !w.StartsWith('-')).ToList();
        IEnumerable<string> candidates;
        if (before.Count == 0)
        {
            candidates = Commands.Select(c => c.Name).Append("help").Distinct();
        }
        else
        {
            var name = Aliases.GetValueOrDefault(before[0], before[0]);
            var group = Commands.Where(c => c.Name == name).ToList();
            var chosen = group is [{ Sub: "" }] ? group[0] : before.Count > 1 ? group.Find(c => c.Sub == before[1]) : null;
            candidates = chosen is null
                ? group.Select(c => c.Sub)
                : $"{chosen.Options} json url".Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(o => "--" + o);
        }

        foreach (var candidate in candidates.Where(c => c.StartsWith(unfinished, StringComparison.Ordinal)))
        {
            Out.WriteLine(candidate);
        }
    }
}
