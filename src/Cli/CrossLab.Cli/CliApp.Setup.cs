using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrossLab.Cli.Setup;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.System;

namespace CrossLab.Cli;

/// <summary>Installing, upgrading, backing up and restoring a CrossLab stack on this computer.</summary>
internal sealed partial class CliApp
{
    private const string Local = "local";
    private const string SingleNode = "single-node";
    private const string MultiNode = "multi-node";
    private const string Production = "production";

    private static readonly string[] Profiles = [Local, SingleNode, MultiNode, Production];

    private Docker Docker => new(environment.Machine);

    private async Task SetupAsync(CancellationToken ct)
    {
        var at = LocateForSetup(_args.Option("directory"));
        var env = new EnvFile(at.EnvPath);
        var interactive = !_args.Flag("yes") && environment.InputIsTerminal && !_json;
        var (dryRun, noStart) = (_args.Flag("dry-run"), _args.Flag("no-start"));

        // What to install. A second run continues the first one and cannot turn it into something else.
        var known = env.Get("CROSSLAB_PROFILE");
        var profile = _args.Option("profile") ?? known
            ?? (interactive ? environment.Ask($"What are you installing? {string.Join(", ", Profiles)}", Local)! : Local);
        if (!Profiles.Contains(profile))
        {
            throw new CliException($"--profile must be one of {string.Join(", ", Profiles)}.", 2);
        }

        if (known is not null && known != profile)
        {
            throw new CliException($"{at.Directory} is set up as '{known}'. Use another --directory for a '{profile}' installation.");
        }

        var stack = _args.Option("stack") ?? env.Get("COMPOSE_PROJECT_NAME") ?? "crosslab";
        if (!StackName().IsMatch(stack))
        {
            throw new CliException("--stack must be lower-case letters, digits, '-' and '_'.", 2);
        }

        if (env.Get("COMPOSE_PROJECT_NAME") is { } current && current != stack)
        {
            throw new CliException($"{at.Directory} is set up as stack '{current}'. Use another --directory for '{stack}'.");
        }

        var isLocal = profile == Local;
        string? domain = null;
        var internalTls = false;
        if (!isLocal)
        {
            domain = _args.Option("domain") ?? env.Get("CROSSLAB_DOMAIN")
                ?? (interactive ? environment.Ask("Host name that people and nodes will use", profile == SingleNode ? "localhost" : null)
                    : profile == SingleNode ? "localhost" : null);
            if (domain is null || !HostName().IsMatch(domain))
            {
                throw new CliException("Give the host name with --domain, for example --domain crosslab.example.com.", 2);
            }

            var isPublicName = domain.Contains('.', StringComparison.Ordinal) && !domain.EndsWith(".local", StringComparison.Ordinal)
                && !domain.EndsWith(".internal", StringComparison.Ordinal) && !System.Net.IPAddress.TryParse(domain, out _);
            internalTls = _args.Flag("internal-tls") || env.Get("CROSSLAB_TLS") == "tls internal" || !isPublicName;
            if (profile == Production && internalTls)
            {
                throw new CliException(
                    "The production profile needs a public DNS name, because it gets a public certificate. "
                    + "Use --profile single-node or multi-node for a private name with a certificate of its own authority.", 2);
            }
        }

        // The computer.
        Note("Checking this computer...");
        var checks = await Docker.CheckAsync(ct).ConfigureAwait(false);
        checks.Add(Docker.CheckDisk(at.Directory));
        var dockerWorks = checks.All(c => c.Status != DiagnosticStatus.Error || c.Id is "local.disk" or "local.memory");
        var volume = $"{stack}_postgres-data";
        var hasData = dockerWorks && await Docker.VolumeExistsAsync(volume, ct).ConfigureAwait(false);
        var running = hasData && env.Existed
            && (await Docker.ComposeAsync(at, ["ps", "--quiet"], null, ct).ConfigureAwait(false)).Output.Trim().Length > 0;
        var hasPassword = isLocal ? env.Existed : at.ReadSecret("postgres_password") is not null;
        if (hasData && !hasPassword)
        {
            checks.Add(Docker.Check("data", DiagnosticStatus.Error,
                $"Docker has data of another CrossLab installation called '{stack}' (volume {volume}), but its settings are not in {at.Directory}.",
                "Run setup in that installation's folder, or choose another name with --stack. Setup never deletes data."));
        }

        var ports = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (option, variable, standard, what) in isLocal
            ? new[] { ("port", "CROSSLAB_DASHBOARD_PORT", 8080, "dashboard"), ("api-port", "CROSSLAB_API_PORT", 5080, "API"), ("postgres-port", "POSTGRES_PORT", 5432, "PostgreSQL") }
            : [("http-port", "CROSSLAB_HTTP_PORT", 80, "HTTP"), ("https-port", "CROSSLAB_HTTPS_PORT", 443, "HTTPS")])
        {
            var wanted = _args.Number(option);
            var port = wanted ?? env.Number(variable) ?? standard;
            if (!running && !environment.Machine.IsPortFree(port))
            {
                // Locally any port will do. A server's address is fixed, so a person has to decide.
                var free = Enumerable.Range(port + 1, 200).First(p => environment.Machine.IsPortFree(p) && !ports.ContainsValue(p));
                if (wanted is null && isLocal)
                {
                    checks.Add(Docker.Check($"port-{port}", DiagnosticStatus.Warning, $"Port {port} is in use. The {what} gets port {free} instead."));
                    port = free;
                }
                else
                {
                    checks.Add(Docker.Check($"port-{port}", DiagnosticStatus.Error, $"Port {port} for {what} is in use.",
                        $"Stop the program that uses it, or choose another port, for example --{option} {free}."));
                }
            }

            ports[variable] = port;
        }

        var egress = env.Get("CROSSLAB_EGRESS_NAME") ?? (stack == "crosslab" ? "crosslab-egress-proxy" : $"{stack}-egress-proxy");
        if (dockerWorks && !running && !hasData && await Docker.ContainerExistsAsync(egress, ct).ConfigureAwait(false))
        {
            checks.Add(Docker.Check("egress", DiagnosticStatus.Error, $"A container called {egress} exists already.", "Another CrossLab stack uses it. Choose another name with --stack."));
        }

        if (!_json)
        {
            PrintChecks(checks);
        }

        if (checks.Any(c => c.Status == DiagnosticStatus.Error))
        {
            throw new CliException("This computer is not ready. Nothing was changed. Solve the problems above and run setup again."
                + (_json ? " " + string.Join(" ", checks.Where(c => c.Status == DiagnosticStatus.Error).Select(c => $"{c.Summary} {c.Action}")) : string.Empty));
        }

        var suffix = isLocal || ports["CROSSLAB_HTTPS_PORT"] == 443 ? string.Empty : $":{ports["CROSSLAB_HTTPS_PORT"]}";
        var url = isLocal ? $"http://localhost:{ports["CROSSLAB_DASHBOARD_PORT"]}/" : $"https://{domain}{suffix}/";

        // The first account. Asked before the long part, so that nobody has to wait for the question.
        var (email, password, name, organization) = ReadAccount(interactive);
        _args.RejectUnknown();
        Note(string.Empty);
        Note($"Folder:   {at.Directory}{(at.IsCheckout ? " (images are built from the source)" : string.Empty)}");
        Note($"Profile:  {profile}, stack '{stack}'");
        Note($"Address:  {url}{(internalTls ? " (certificate of a private authority)" : string.Empty)}");
        if (dryRun)
        {
            Print(new { directory = at.Directory, profile, stack, url, checks }, () => Out.WriteLine("Nothing was changed, because of --dry-run."));
            return;
        }

        if (interactive && !environment.Confirm("Install now?"))
        {
            throw new CliException("Nothing was changed.");
        }

        // Settings. Values that are already there win, so running setup again repairs and never resets.
        if (!at.IsCheckout)
        {
            Directory.CreateDirectory(at.Directory);
            foreach (var file in at.WriteFiles())
            {
                Note($"A changed file was replaced. The old one is {file}.");
            }
        }

        if (!env.Existed)
        {
            env.Comment("Written by 'crosslab setup'. Contains secrets: keep it private and out of version control.");
        }

        env.Default("CROSSLAB_PROFILE", profile);
        env.Default("COMPOSE_PROJECT_NAME", stack);
        env.Default("COMPOSE_PATH_SEPARATOR", ":");
        env.Default("COMPOSE_FILE", string.Join(':', ComposeFiles(profile, at.IsCheckout)));
        if (!at.IsCheckout)
        {
            env.Default("CROSSLAB_VERSION", OwnVersion);
        }

        if (stack != "crosslab")
        {
            env.Default("CROSSLAB_EGRESS_NAME", egress);
            env.Default("CROSSLAB_NODE_NAME", $"{stack}-node");
        }

        foreach (var (variable, port) in ports)
        {
            env.Set(variable, port.ToString(CultureInfo.InvariantCulture));
        }

        if (isLocal)
        {
            if (!hasData)
            {
                env.Default("POSTGRES_PASSWORD", Installation.NewSecret());
                env.Default("CROSSLAB_REGISTRATION_TOKEN", Installation.NewSecret());
                env.Default("CROSSLAB_SETUP_TOKEN", Installation.NewSecret());
                env.Default("CROSSLAB_ARTIFACT_KEY", Installation.NewArtifactKey());
            }
        }
        else
        {
            env.Default("CROSSLAB_DOMAIN", domain!);
            env.Default("CROSSLAB_ALLOWED_HOSTS", $"{domain};api");
            env.Set("CROSSLAB_PUBLIC_URL", url);
            if (internalTls)
            {
                env.Default("CROSSLAB_TLS", "tls internal");
            }

            if (env.Get("CROSSLAB_SUBNET") is null)
            {
                env.Set("CROSSLAB_SUBNET", await Docker.FreeSubnetAsync(ct).ConfigureAwait(false));
            }

            at.CreateSecrets();
        }

        env.Save();
        Note("Settings and random secrets are written.");
        if (noStart)
        {
            Print(new { directory = at.Directory, profile, stack, url, started = false },
                () => Out.WriteLine($"Start it with 'docker compose up -d' in {at.Directory}."));
            return;
        }

        Note(at.IsCheckout ? "Building and starting. The first time takes several minutes..." : "Downloading and starting. This can take a few minutes...");
        await StartAsync(at, ct).ConfigureAwait(false);
        var ca = internalTls ? await SaveAuthorityAsync(at, ct).ConfigureAwait(false) : null;
        await WaitUntilReadyAsync(url, ca, ct).ConfigureAwait(false);
        Note("CrossLab is running.");

        // The first account, and this CLI's sign-in with it.
        var config = new CliConfig { Url = url, CaCertificate = ca };
        using var client = new CrossLabClient(environment, config, new Uri(url), apiKey: null);
        var status = await client.GetAsync<AuthStatusDto>($"{ApiRoutes.Auth}/status", ct).ConfigureAwait(false);
        var setupToken = isLocal ? env.Get("CROSSLAB_SETUP_TOKEN") : at.ReadSecret("setup_token");
        string? node = null;
        var loggedIn = false;
        if (status.SetupRequired && email is not null)
        {
            var request = new RegisterRequest(email, password!, name!, setupToken, OrganizationName: organization);
            await client.PostAsync<SignInResponse>($"{ApiRoutes.Auth}/register", request, ct).ConfigureAwait(false);
            var signedIn = await client.LoginAsync(email, password!, ct).ConfigureAwait(false);
            (config.CredentialKind, config.Secret, config.AccessToken, config.AccessExpiresAt) =
                ("password", signedIn.RefreshToken, signedIn.AccessToken, signedIn.AccessExpiresAt);
            Note($"The first account is {email}.");
            var saved = CliConfig.Load(environment.ConfigDirectory);
            if (saved.CredentialKind is null || saved.Url == url)
            {
                config.Save(environment.ConfigDirectory);
                loggedIn = true;
            }

            if (profile != MultiNode)
            {
                Note("Waiting for the node on this computer...");
                node = await WaitForNodeAsync(client, ct).ConfigureAwait(false);
            }
        }

        Print(new { directory = at.Directory, profile, stack, url, started = true, accountCreated = status.SetupRequired && email is not null, node, loggedIn, caCertificate = ca }, () =>
        {
            Out.WriteLine();
            Out.WriteLine($"Open {url}");
            if (status.SetupRequired && email is null)
            {
                Out.WriteLine("Create the first account there. It asks for the setup token, which is "
                    + (isLocal ? $"CROSSLAB_SETUP_TOKEN in {at.EnvPath}" : $"in {Path.Combine(at.SecretsDirectory, "setup_token")}") + ".");
            }

            if (ca is not null)
            {
                Out.WriteLine($"Browsers warn until this computer trusts the installation's authority: {ca}");
            }

            if (node is not null)
            {
                Out.WriteLine($"The node '{node}' is online. Its first session downloads the browser's image.");
            }

            if (profile == MultiNode)
            {
                Out.WriteLine("Add nodes with 'crosslab nodes pair' or on the Nodes page.");
            }

            if (!isLocal)
            {
                Out.WriteLine($"Copy {at.SecretsDirectory} to a safe place. Evidence cannot be read without its artifact_key.");
            }

            Out.WriteLine(loggedIn ? "Try: crosslab sessions create chrome --wait" : $"Sign in with: crosslab login --url {url}");
        });
    }

    private async Task UpgradeAsync(CancellationToken ct)
    {
        var at = LocateExisting();
        var env = new EnvFile(at.EnvPath);
        var output = _args.Option("out") ?? Path.Combine(at.Directory, "backups");
        var skipBackup = _args.Flag("skip-backup");
        var yes = _args.Flag("yes");
        _args.RejectUnknown();
        var from = at.IsCheckout ? "the running version" : env.Get("CROSSLAB_VERSION") ?? "an unknown version";
        if (!at.IsCheckout && Version.TryParse(from, out var old) && Version.TryParse(OwnVersion, out var own) && own < old)
        {
            throw new CliException($"The installation has {from}, which is newer than this command ({OwnVersion}). Update the command first.");
        }

        Note($"Upgrading {at.Directory} from {from} to {(at.IsCheckout ? "the checked-out source" : OwnVersion)}.");
        if (!yes && !environment.Confirm("CrossLab is unavailable for a short time, and running sessions end. Continue?"))
        {
            throw new CliException("Nothing was changed. Use --yes to upgrade without being asked.");
        }

        var backup = skipBackup ? null : await BackUpAsync(at, output, ct).ConfigureAwait(false);
        if (!at.IsCheckout)
        {
            foreach (var file in at.WriteFiles())
            {
                Note($"A changed file was replaced. The old one is {file}.");
            }

            env.Set("CROSSLAB_VERSION", OwnVersion);
            env.Save();
        }
        else if (env.Get("COMPOSE_PROJECT_NAME") is { } stack and not "crosslab" && env.Get("CROSSLAB_EGRESS_NAME") is null)
        {
            // Older versions had one name for all installations on a machine.
            env.Set("CROSSLAB_EGRESS_NAME", $"{stack}-egress-proxy");
            env.Save();
        }

        var (url, ca) = AddressOf(at, env);
        try
        {
            await StartAsync(at, ct).ConfigureAwait(false);
            await WaitUntilReadyAsync(url, ca, ct).ConfigureAwait(false);
        }
        catch (CliException ex)
        {
            throw new CliException($"{ex.Message}\nTo go back, " + (at.IsCheckout
                ? $"check out the previous source and run 'crosslab restore {backup ?? "<backup>"}'."
                : $"use the previous version of this command: 'crosslab restore {backup ?? "<backup>"} --version {from}'."));
        }

        using var client = new CrossLabClient(environment, new CliConfig { CaCertificate = ca }, new Uri(url), apiKey: null);
        var status = await client.GetAsync<AuthStatusDto>($"{ApiRoutes.Auth}/status", ct).ConfigureAwait(false);
        Print(new { directory = at.Directory, url, version = at.IsCheckout ? null : OwnVersion, backup, setupRequired = status.SetupRequired }, () =>
        {
            Out.WriteLine($"CrossLab is running at {url}.");
            Out.WriteLine("Agents on other hosts keep working. Update them when it suits you: the new version may offer more on updated nodes.");
        });
    }

    private async Task BackupAsync(CancellationToken ct)
    {
        var at = LocateExisting();
        var output = _args.Option("out") ?? Path.Combine(at.Directory, "backups");
        _args.RejectUnknown();
        var folder = await BackUpAsync(at, output, ct).ConfigureAwait(false);
        Print(new { backup = folder }, () => Out.WriteLine($"Backup: {folder}\nThe key that decrypts the evidence is not in it. Keep that key somewhere else."));
    }

    /// <summary>The same layout as scripts/backup.ps1, so that either can restore the other's.</summary>
    private async Task<string> BackUpAsync(Installation at, string output, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetFullPath(output), $"crosslab-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}");
        CreatePrivateDirectory(folder);
        var dump = Path.Combine(folder, "crosslab.dump");
        Note("Backing up the database...");
        await RequireAsync(at, "The database could not be backed up", ct, "exec", "-T", "postgres", "pg_dump", "-U", "crosslab", "-d", "crosslab", "--format=custom", "--file=/tmp/crosslab.dump").ConfigureAwait(false);
        await RequireAsync(at, "The database backup could not be copied", ct, "cp", "postgres:/tmp/crosslab.dump", dump).ConfigureAwait(false);
        await RequireAsync(at, "The copy in the database container could not be removed", ct, "exec", "-T", "postgres", "rm", "-f", "/tmp/crosslab.dump").ConfigureAwait(false);
        Note("Copying the evidence files...");
        await RequireAsync(at, "The evidence files could not be copied", ct, "cp", "api:/var/lib/crosslab-artifacts", Path.Combine(folder, "artifacts")).ConfigureAwait(false);
        var manifest = new
        {
            createdAt = DateTimeOffset.UtcNow,
            project = new EnvFile(at.EnvPath).Get("COMPOSE_PROJECT_NAME") ?? "crosslab",
            databaseBytes = new FileInfo(dump).Length,
            databaseSha256 = await HashAsync(dump, ct).ConfigureAwait(false),
            artifacts = true,
        };
        await File.WriteAllTextAsync(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest, Indented), ct).ConfigureAwait(false);
        return folder;
    }

    private async Task RestoreAsync(CancellationToken ct)
    {
        var folder = Path.GetFullPath(_args.Word(1, "backup folder"));
        var at = LocateExisting();
        var env = new EnvFile(at.EnvPath);
        var version = _args.Option("version");
        var yes = _args.Flag("yes");
        _args.RejectUnknown();
        if (version is not null && (at.IsCheckout || !Version.TryParse(version, out _)))
        {
            throw new CliException(at.IsCheckout ? "In a checkout, check out the version with git instead of --version." : "--version must look like 0.2.0.", 2);
        }

        var dump = Path.Combine(folder, "crosslab.dump");
        var manifest = Path.Combine(folder, "manifest.json");
        if (!File.Exists(dump) || !File.Exists(manifest))
        {
            throw new CliException($"{folder} is not a CrossLab backup.", 2);
        }

        using (var document = JsonDocument.Parse(await File.ReadAllTextAsync(manifest, ct).ConfigureAwait(false)))
        {
            if (document.RootElement.GetProperty("databaseSha256").GetString() != await HashAsync(dump, ct).ConfigureAwait(false))
            {
                throw new CliException("The backup is damaged: its database does not match the manifest. Nothing was changed.");
            }
        }

        if (!yes && !environment.Confirm($"This replaces everything in {at.Directory} that was recorded after the backup. Continue?"))
        {
            throw new CliException("Nothing was changed. Use --yes to restore without being asked.");
        }

        const string failed = "The backup could not be restored; the current data is unchanged";
        string[] psql = ["exec", "-T", "postgres"];
        await RequireAsync(at, "The database did not start", ct, "up", "--detach", "--wait", "postgres").ConfigureAwait(false);
        Note("Restoring the database...");
        await RequireAsync(at, failed, ct, "cp", dump, "postgres:/tmp/crosslab.dump").ConfigureAwait(false);
        await RequireAsync(at, failed, ct, [.. psql, "dropdb", "-U", "crosslab", "--if-exists", "--force", "crosslab_restore"]).ConfigureAwait(false);
        await RequireAsync(at, failed, ct, [.. psql, "createdb", "-U", "crosslab", "crosslab_restore"]).ConfigureAwait(false);
        await RequireAsync(at, failed, ct, [.. psql, "pg_restore", "-U", "crosslab", "-d", "crosslab_restore", "--no-owner", "--exit-on-error", "/tmp/crosslab.dump"]).ConfigureAwait(false);
        await Docker.ComposeAsync(at, ["stop", "node-agent", "api"], null, ct).ConfigureAwait(false);
        await RequireAsync(at, failed, ct, [.. psql, "dropdb", "-U", "crosslab", "--force", "crosslab"]).ConfigureAwait(false);
        await RequireAsync(at, "The restored database could not take its place. It is called crosslab_restore", ct,
            [.. psql, "psql", "-U", "crosslab", "-d", "postgres", "-q", "-c", "ALTER DATABASE crosslab_restore RENAME TO crosslab"]).ConfigureAwait(false);
        await RequireAsync(at, "The copy in the database container could not be removed", ct, [.. psql, "rm", "-f", "/tmp/crosslab.dump"]).ConfigureAwait(false);
        if (version is not null)
        {
            env.Set("CROSSLAB_VERSION", version);
            env.Save();
        }

        await StartAsync(at, ct).ConfigureAwait(false);
        if (Directory.Exists(Path.Combine(folder, "artifacts")))
        {
            Note("Restoring the evidence files...");
            const string evidence = "The evidence files could not be restored. Run the restore again";
            // The API's own container has no rights beyond its user's, not even for root. A short-lived one gets the two that this needs.
            string[] asRoot = ["run", "--rm", "--no-deps", "-T", "-u", "0", "--cap-add", "CHOWN", "--cap-add", "DAC_OVERRIDE", "--entrypoint", "sh", "api", "-c"];
            await RequireAsync(at, evidence, ct, [.. asRoot, "find /var/lib/crosslab-artifacts -mindepth 1 -delete"]).ConfigureAwait(false);
            await RequireAsync(at, evidence, ct, "cp", Path.Combine(folder, "artifacts") + "/.", "api:/var/lib/crosslab-artifacts").ConfigureAwait(false);
            await RequireAsync(at, evidence, ct, [.. asRoot, "chown -R \"$APP_UID\" /var/lib/crosslab-artifacts"]).ConfigureAwait(false);
        }

        var (url, ca) = AddressOf(at, env);
        await WaitUntilReadyAsync(url, ca, ct).ConfigureAwait(false);
        Print(new { restored = folder, url }, () => Out.WriteLine($"The backup is restored. CrossLab is running at {url}."));
    }

    // ----- Parts -----

    private static string OwnVersion => typeof(CliApp).Assembly.GetName().Version!.ToString(3);

    private Installation LocateForSetup(string? directory)
    {
        if (directory is not null)
        {
            return new Installation(directory);
        }

        return Installation.Find(environment.WorkingDirectory) ?? new Installation(Path.Combine(environment.WorkingDirectory, "crosslab"));
    }

    private Installation LocateExisting()
    {
        var at = _args.Option("directory") is { } directory ? new Installation(directory) : Installation.Find(environment.WorkingDirectory);
        return at is { Exists: true } && File.Exists(at.EnvPath)
            ? at
            : throw new CliException("No CrossLab installation here. Run this in its folder or give --directory.", 5);
    }

    private static IEnumerable<string> ComposeFiles(string profile, bool checkout)
    {
        yield return "docker-compose.yml";
        if (profile != Local)
        {
            yield return "deploy/compose.production.yml";
        }

        if (profile == MultiNode)
        {
            yield return "deploy/compose.no-local-node.yml";
        }

        if (!checkout)
        {
            yield return "deploy/compose.release.yml";
        }
    }

    private static (string Url, string? Ca) AddressOf(Installation at, EnvFile env)
    {
        var ca = Path.Combine(at.Directory, "deploy", "ca.crt");
        return (env.Get("CROSSLAB_PUBLIC_URL")
                ?? (env.Get("CROSSLAB_DOMAIN") is { } domain ? $"https://{domain}/" : $"http://localhost:{env.Number("CROSSLAB_DASHBOARD_PORT") ?? 8080}/"),
            env.Get("CROSSLAB_TLS") == "tls internal" && File.Exists(ca) ? ca : null);
    }

    private (string? Email, string? Password, string? Name, string? Organization) ReadAccount(bool interactive)
    {
        var email = _args.Option("email");
        var (name, organization, fromStdin) = (_args.Option("name"), _args.Option("organization"), _args.Flag("password-stdin"));
        if (email is null && interactive)
        {
            email = environment.Ask("E-mail address of the first account (empty: create it in the browser)", null);
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return default;
        }

        if (!email.Contains('@', StringComparison.Ordinal))
        {
            throw new CliException($"'{email}' is not an e-mail address.", 2);
        }

        if (interactive)
        {
            name ??= environment.Ask("Your name", email.Split('@')[0]);
            organization ??= environment.Ask("Name of your organization or team", "CrossLab");
        }

        string? password;
        if (fromStdin)
        {
            password = environment.Input.ReadLine();
        }
        else if (interactive)
        {
            password = environment.ReadSecret("Password (at least 12 characters): ");
            if (environment.ReadSecret("Again: ") != password)
            {
                throw new CliException("The passwords differ. Nothing was changed.", 2);
            }
        }
        else
        {
            throw new CliException("Give the password of the first account on standard input with --password-stdin.", 2);
        }

        return password is { Length: >= 12 }
            ? (email, password, name ?? email.Split('@')[0], organization)
            : throw new CliException("The password needs at least 12 characters. Nothing was changed.", 2);
    }

    private async Task StartAsync(Installation at, CancellationToken ct)
    {
        string[] arguments = at.IsCheckout ? ["up", "--detach", "--build", "--remove-orphans"] : ["up", "--detach", "--remove-orphans"];
        var last = DateTimeOffset.UtcNow;
        var result = await Docker.ComposeAsync(at, arguments, _json ? null : line =>
        {
            // Docker prints a line for every layer. One now and then shows that it still works.
            if (line.Trim() is { Length: > 0 } text && DateTimeOffset.UtcNow - last > TimeSpan.FromSeconds(10))
            {
                last = DateTimeOffset.UtcNow;
                Note("  " + (text.Length > 110 ? text[..110] : text));
            }
        }, ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new CliException($"Docker could not start CrossLab:\n{Tail(result)}\nThe settings are kept. Run the same command again to continue.");
        }
    }

    private async Task RequireAsync(Installation at, string problem, CancellationToken ct, params string[] arguments)
    {
        var result = await Docker.ComposeAsync(at, arguments, null, ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new CliException($"{problem}:\n{Tail(result)}");
        }
    }

    private static string Tail(ProcessResult result) =>
        // Docker writes what went wrong to the error stream, and the long output of a build to the other.
        string.Join('\n', (result.Error.Trim() is { Length: > 0 } error ? error : result.Output.Trim()).Split('\n').TakeLast(12)).Trim();

    /// <summary>Copies the certificate of Caddy's own authority, so that this CLI can check the server's.</summary>
    private async Task<string> SaveAuthorityAsync(Installation at, CancellationToken ct)
    {
        var target = Path.Combine(at.Directory, "deploy", "ca.crt");
        for (var attempt = 0; ; attempt++)
        {
            var result = await Docker.ComposeAsync(at, ["cp", "caddy:/data/caddy/pki/authorities/local/root.crt", target], null, ct).ConfigureAwait(false);
            if (result.Succeeded)
            {
                return target;
            }

            if (attempt == 30)
            {
                throw new CliException($"Caddy made no certificate:\n{Tail(result)}");
            }

            await Task.Delay(environment.Pause, ct).ConfigureAwait(false);
        }
    }

    private async Task WaitUntilReadyAsync(string url, string? ca, CancellationToken ct)
    {
        using var http = CrossLabClient.CreateHttp(environment, new CliConfig { CaCertificate = ca });
        http.Timeout = TimeSpan.FromSeconds(10);
        var last = "no answer";
        for (var attempt = 0; attempt < 150; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(new Uri(new Uri(url), "health/ready"), ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                last = $"status {(int)response.StatusCode}";
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                last = ex.InnerException?.Message ?? ex.Message;
            }

            await Task.Delay(environment.Pause, ct).ConfigureAwait(false);
        }

        throw new CliException($"CrossLab was started but is not ready at {url} ({last}). Look at 'docker compose logs api' and 'crosslab doctor'.");
    }

    private async Task<string?> WaitForNodeAsync(CrossLabClient client, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 45; attempt++)
        {
            var nodes = await client.GetAsync<List<NodeDto>>(ApiRoutes.Nodes, ct).ConfigureAwait(false);
            if (nodes.Find(n => n.Status == "Online") is { } node)
            {
                return node.Name;
            }

            await Task.Delay(environment.Pause, ct).ConfigureAwait(false);
        }

        environment.Error.WriteLine("The node on this computer has not reported yet. Look at 'docker compose logs node-agent'.");
        return null;
    }

    private static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static async Task<string> HashAsync(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
    }

    /// <summary>Progress for people. Goes to standard error, so that standard output holds only the result.</summary>
    private void Note(string text)
    {
        if (!_json)
        {
            environment.Error.WriteLine(text);
        }
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_-]{0,40}\z")]
    private static partial Regex StackName();

    [GeneratedRegex(@"\A[a-z0-9]([a-z0-9.-]{0,250}[a-z0-9])?\z")]
    private static partial Regex HostName();
}
