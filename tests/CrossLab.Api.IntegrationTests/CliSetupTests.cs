using CrossLab.Cli;
using CrossLab.Cli.Setup;

namespace CrossLab.Api.IntegrationTests;

/// <summary>"crosslab setup" with a scripted Docker. The API behind the address is the real one, in memory.</summary>
public sealed class CliSetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "crosslab-setup-" + Guid.NewGuid().ToString("N"));
    private readonly FakeMachine _machine = new();

    private string Install => Path.Combine(_root, "install");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_clean_installation_gets_random_secrets_and_its_first_account()
    {
        await using var api = new CrossLabApiFactory();
        var (code, output, error) = await RunAsync(api, "a long test password", "setup", "--directory", Install, "--email", "first@example.test", "--password-stdin", "--yes");
        Assert.True(code == 0, error);
        Assert.Contains("Open http://localhost:8080/", output, StringComparison.Ordinal);

        var env = new EnvFile(Path.Combine(Install, ".env"));
        Assert.Equal(64, env.Get("POSTGRES_PASSWORD")!.Length);
        Assert.NotEqual(env.Get("POSTGRES_PASSWORD"), env.Get("CROSSLAB_REGISTRATION_TOKEN"));
        Assert.Matches("^[0-9]{8}:.{44}$", env.Get("CROSSLAB_ARTIFACT_KEY"));
        Assert.Equal("docker-compose.yml:deploy/compose.release.yml", env.Get("COMPOSE_FILE"));
        Assert.True(File.Exists(Path.Combine(Install, "deploy", "Caddyfile")));
        Assert.Contains(_machine.Commands, c => c.EndsWith("up --detach --remove-orphans", StringComparison.Ordinal));

        // Signed in, and no secret was printed.
        Assert.Equal("password", CliConfig.Load(_root).CredentialKind);
        foreach (var secret in new[] { env.Get("POSTGRES_PASSWORD"), env.Get("CROSSLAB_SETUP_TOKEN"), "a long test password" })
        {
            Assert.DoesNotContain(secret!, output + error, StringComparison.Ordinal);
        }

        // Again: nothing is reset.
        var before = await File.ReadAllTextAsync(Path.Combine(Install, ".env"));
        _machine.Volumes.Add("crosslab_postgres-data");
        _machine.UsedPorts.UnionWith([8080, 5080, 5432]);
        _machine.Running = true;
        var again = await RunAsync(api, null, "setup", "--directory", Install);
        Assert.True(again.Code == 0, again.Error);
        Assert.Equal(before, await File.ReadAllTextAsync(Path.Combine(Install, ".env")));
        Assert.Equal(1, (await RunAsync(api, null, "setup", "--directory", Install, "--profile", "single-node")).Code);
    }

    [Fact]
    public async Task Missing_and_unsuitable_dependencies_stop_setup_before_it_changes_anything()
    {
        foreach (var (change, expected) in new (Action<FakeMachine>, string)[]
        {
            (m => m.DockerInstalled = false, "Docker is not installed"),
            (m => m.DockerInfo = null, "does not answer"),
            (m => m.DockerInfo = """{"ServerVersion":"29","OSType":"windows"}""", "Linux containers"),
            (m => m.DockerInfo = """{"ServerVersion":"29","OSType":"linux","MemTotal":1000000000,"NCPU":2}""", "of memory"),
            (m => m.ComposeVersion = "2.17.3", "too old"),
            (m => m.DiskMb = 2000, "disk space"),
            (m => m.Volumes.Add("crosslab_postgres-data"), "data of another CrossLab installation"),
            (m => m.Containers.Add("crosslab-egress-proxy"), "exists already"),
        })
        {
            var machine = new FakeMachine();
            change(machine);
            var (code, _, error) = await RunAsync(null, null, machine, "setup", "--directory", Install, "--yes");
            Assert.Equal(1, code);
            Assert.Contains(expected, error, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Install));
            Assert.DoesNotContain(machine.Commands, c => c.Contains(" up ", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Busy_ports_are_replaced_locally_and_refused_on_a_server()
    {
        _machine.UsedPorts.UnionWith([8080, 8081, 443]);
        Assert.Equal(0, (await RunAsync(null, null, "setup", "--directory", Install, "--no-start")).Code);
        Assert.Equal("8082", new EnvFile(Path.Combine(Install, ".env")).Get("CROSSLAB_DASHBOARD_PORT"));

        var other = Path.Combine(_root, "server");
        var (code, _, error) = await RunAsync(null, null, "setup", "--directory", other, "--profile", "single-node", "--stack", "two", "--no-start");
        Assert.Equal(1, code);
        Assert.Contains("Port 443 for HTTPS is in use", error, StringComparison.Ordinal);
        Assert.Equal(1, (await RunAsync(null, null, "setup", "--directory", other, "--port", "8080")).Code);
        Assert.False(Directory.Exists(other));
    }

    [Fact]
    public async Task Servers_get_secret_files_https_and_a_free_network()
    {
        _machine.Subnets = "172.17.0.0/16 172.30.250.0/24 172.30.248.0/22";
        var (code, _, error) = await RunAsync(null, null,
            "setup", "--directory", Install, "--profile", "multi-node", "--domain", "lab.internal", "--stack", "lab", "--https-port", "8443", "--no-start");
        Assert.True(code == 0, error);
        var env = new EnvFile(Path.Combine(Install, ".env"));
        Assert.Equal("docker-compose.yml:deploy/compose.production.yml:deploy/compose.no-local-node.yml:deploy/compose.release.yml", env.Get("COMPOSE_FILE"));
        Assert.Equal("https://lab.internal:8443/", env.Get("CROSSLAB_PUBLIC_URL"));
        Assert.Equal("tls internal", env.Get("CROSSLAB_TLS"));
        Assert.Equal("172.30.247.0/24", env.Get("CROSSLAB_SUBNET"));
        Assert.Equal("lab-egress-proxy", env.Get("CROSSLAB_EGRESS_NAME"));
        Assert.Null(env.Get("POSTGRES_PASSWORD"));
        var secrets = Path.Combine(Install, "deploy", "secrets");
        Assert.Equal(6, Directory.GetFiles(secrets).Length);
        Assert.EndsWith(await File.ReadAllTextAsync(Path.Combine(secrets, "postgres_password")), await File.ReadAllTextAsync(Path.Combine(secrets, "connection_string")), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(secrets));
        }
    }

    [Theory]
    [InlineData("--profile", "huge")]
    [InlineData("--stack", "Not Allowed")]
    [InlineData("--profile", "production")]
    [InlineData("--profile", "production", "--domain", "localhost")]
    [InlineData("--profile", "production", "--domain", "10.0.0.5")]
    [InlineData("--profile", "single-node", "--domain", "https://lab.example")]
    [InlineData("--email", "someone")]
    [InlineData("--email", "a@example.test")]
    [InlineData("--colour", "red")]
    public async Task Invalid_configuration_changes_nothing(params string[] options)
    {
        Assert.Equal(2, (await RunAsync(null, null, ["setup", "--directory", Install, "--yes", .. options])).Code);
        Assert.False(Directory.Exists(Install));
    }

    [Fact]
    public async Task A_dry_run_and_a_failed_start_are_explained()
    {
        Assert.Contains("Nothing was changed", (await RunAsync(null, null, "setup", "--directory", Install, "--dry-run")).Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Install));
        _machine.UpError = "manifest for crosslab-api:9 not found";
        var (code, _, error) = await RunAsync(null, null, "setup", "--directory", Install);
        Assert.Equal(1, code);
        Assert.Contains("manifest for crosslab-api:9 not found", error, StringComparison.Ordinal);
        Assert.Contains("Run the same command again", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_upgrade_backs_up_first_and_sets_the_new_version()
    {
        await using var api = new CrossLabApiFactory();
        Assert.Equal(0, (await RunAsync(null, null, "setup", "--directory", Install, "--no-start")).Code);
        var path = Path.Combine(Install, ".env");
        var env = new EnvFile(path);
        env.Set("CROSSLAB_VERSION", "0.1.0");
        env.Save();
        await File.AppendAllTextAsync(Path.Combine(Install, "docker-compose.yml"), "# mine");

        Assert.Equal(1, (await RunAsync(api, null, "upgrade", "--directory", Install)).Code); // Nobody said yes.
        Assert.Equal("0.1.0", new EnvFile(path).Get("CROSSLAB_VERSION"));

        var (code, output, error) = await RunAsync(api, null, "upgrade", "--directory", Install, "--yes");
        Assert.True(code == 0, error);
        Assert.NotEqual("0.1.0", new EnvFile(path).Get("CROSSLAB_VERSION"));
        Assert.EndsWith("# mine", await File.ReadAllTextAsync(Path.Combine(Install, "docker-compose.yml.previous")), StringComparison.Ordinal);
        var commands = _machine.Commands;
        Assert.True(commands.FindIndex(c => c.Contains("pg_dump", StringComparison.Ordinal)) < commands.FindLastIndex(c => c.Contains(" up ", StringComparison.Ordinal)));

        var backup = Directory.GetDirectories(Path.Combine(Install, "backups")).Single();
        await File.AppendAllTextAsync(Path.Combine(backup, "crosslab.dump"), "x");
        Assert.Contains("damaged", (await RunAsync(api, null, "restore", backup, "--directory", Install, "--yes")).Error, StringComparison.Ordinal);
        Assert.DoesNotContain(commands, c => c.Contains("dropdb", StringComparison.Ordinal));

        env = new EnvFile(path);
        env.Set("CROSSLAB_VERSION", "99.0.0");
        env.Save();
        Assert.Contains("newer than this command", (await RunAsync(api, null, "upgrade", "--directory", Install, "--yes")).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upgrading_a_checkout_gives_the_stack_its_own_proxy_and_a_failure_shows_the_reason_and_the_way_back()
    {
        Directory.CreateDirectory(Path.Combine(Install, "deploy", "docker"));
        await File.WriteAllTextAsync(Path.Combine(Install, "deploy", "docker", "api.Dockerfile"), "FROM scratch");
        await File.WriteAllTextAsync(Path.Combine(Install, "docker-compose.yml"), "services: {}");
        await File.WriteAllTextAsync(Path.Combine(Install, ".env"), "COMPOSE_PROJECT_NAME=lab\n");
        _machine.UpError = "Conflict. The container name is already in use";

        var (code, _, error) = await RunAsync(null, null, "upgrade", "--directory", Install, "--yes");

        Assert.Equal(1, code);
        Assert.Equal("lab-egress-proxy", new EnvFile(Path.Combine(Install, ".env")).Get("CROSSLAB_EGRESS_NAME"));
        Assert.Contains("Conflict.", error, StringComparison.Ordinal);
        Assert.DoesNotContain("#2 DONE", error, StringComparison.Ordinal);
        Assert.Contains("check out the previous source", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_restore_gives_the_evidence_back_to_the_user_of_the_api()
    {
        await using var api = new CrossLabApiFactory();
        Assert.Equal(0, (await RunAsync(null, null, "setup", "--directory", Install, "--no-start")).Code);
        Assert.Equal(0, (await RunAsync(api, null, "backup", "--directory", Install)).Code);
        var backup = Directory.GetDirectories(Path.Combine(Install, "backups")).Single();
        Directory.CreateDirectory(Path.Combine(backup, "artifacts"));

        var (code, _, error) = await RunAsync(api, null, "restore", backup, "--directory", Install, "--yes");

        Assert.True(code == 0, error);
        // The API's container drops every capability, so changing the owner inside it fails.
        Assert.Contains(_machine.Commands, c => c.Contains("--cap-add CHOWN", StringComparison.Ordinal) && c.Contains("chown -R", StringComparison.Ordinal));
        Assert.DoesNotContain(_machine.Commands, c => c.Contains("exec", StringComparison.Ordinal) && c.Contains("chown", StringComparison.Ordinal));
    }

    [Fact]
    public void Env_files_keep_comments_and_other_values()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, ".env");
        File.WriteAllText(path, "# mine\nA=1\nB=\nC='x y'\n");
        var env = new EnvFile(path);
        env.Default("A", "2");
        env.Default("B", "3");
        env.Set("D", "4");
        env.Save();
        Assert.Equal("# mine\nA=1\nB=3\nC='x y'\nD=4\n", File.ReadAllText(path));
        Assert.Equal("x y", env.Get("C"));
    }

    private Task<(int Code, string Output, string Error)> RunAsync(CrossLabApiFactory? api, string? input, params string[] args) =>
        RunAsync(api, input, _machine, args);

    private async Task<(int Code, string Output, string Error)> RunAsync(CrossLabApiFactory? api, string? input, FakeMachine machine, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var environment = new CliEnvironment(output, error, new StringReader(input ?? string.Empty), false, _ => null, _root, api is null ? null : new LateHandler(api))
        {
            Machine = machine,
            WorkingDirectory = Path.GetTempPath(),
            Pause = TimeSpan.FromMilliseconds(1),
        };
        machine.OnUp = envPath => api?.InstallationToken = new EnvFile(envPath).Get("CROSSLAB_SETUP_TOKEN");
        var code = await new CliApp(environment).RunAsync(args, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>Starts the API at the first request, as Docker would, when its settings are known.</summary>
    private sealed class LateHandler(CrossLabApiFactory api) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            InnerHandler ??= api.Server.CreateHandler();
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class FakeMachine : IMachine
    {
        public bool DockerInstalled { get; set; } = true;

        public string? DockerInfo { get; set; } = """{"ServerVersion":"29.1","OSType":"linux","MemTotal":16000000000,"NCPU":8}""";

        public string ComposeVersion { get; set; } = "v2.40.1";

        public long DiskMb { get; set; } = 100_000;

        public string Subnets { get; set; } = string.Empty;

        public string? UpError { get; set; }

        public bool Running { get; set; }

        public HashSet<string> Volumes { get; } = [];

        public HashSet<string> Containers { get; } = [];

        public HashSet<int> UsedPorts { get; } = [];

        public List<string> Commands { get; } = [];

        public Action<string>? OnUp { get; set; }

        public Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> arguments, string? directory, Action<string>? line, CancellationToken cancellationToken)
        {
            Commands.Add($"{program} {string.Join(' ', arguments)}");
            return Task.FromResult(Answer(arguments));
        }

        private ProcessResult Answer(IReadOnlyList<string> a)
        {
            static ProcessResult Ok(string output = "") => new(0, output, string.Empty);
            static ProcessResult No(string error = "") => new(1, "#1 DONE\n#2 DONE", error);
            if (!DockerInstalled)
            {
                return new ProcessResult(-1, string.Empty, "not found");
            }

            if (a[0] == "compose" && a.Contains("up"))
            {
                OnUp?.Invoke(a[a.ToList().IndexOf("--env-file") + 1]);
                return UpError is null ? Ok() : No(UpError);
            }

            if (a[0] == "compose" && a.Contains("cp") && a[^2].StartsWith("postgres:", StringComparison.Ordinal))
            {
                File.WriteAllText(a[^1], "dump");
            }

            return (a[0], a[1]) switch
            {
                ("info", _) => DockerInfo is null ? No("cannot connect") : Ok(DockerInfo),
                ("compose", "version") => Ok(ComposeVersion),
                ("compose", _) when a.Contains("ps") => Ok(Running ? "abc" : ""),
                ("volume", _) => Volumes.Contains(a[2]) ? Ok() : No(),
                ("container", _) => Containers.Contains(a[2]) ? Ok() : No(),
                ("network", "ls") => Ok("n1"),
                ("network", _) => Ok(Subnets),
                _ => Ok(),
            };
        }

        public Task<int> RunHereAsync(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> variables, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public bool IsPortFree(int port) => !UsedPorts.Contains(port);

        public long? FreeDiskMb(string path) => DiskMb;
    }
}
