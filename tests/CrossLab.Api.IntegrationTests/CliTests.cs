using System.Net.Http.Json;
using System.Text.Json;
using CrossLab.Cli;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>The real CLI against the real API, in memory.</summary>
public sealed class CliTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly string _config = Path.Combine(Path.GetTempPath(), "crosslab-cli-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _variables = [];

    public void Dispose()
    {
        _factory.Dispose();
        if (Directory.Exists(_config))
        {
            Directory.Delete(_config, recursive: true);
        }
    }

    [Fact]
    public async Task People_sign_in_with_a_password_and_drive_sessions_and_runs()
    {
        _ = _factory.CreateClient(); // Creates the owner account.
        Assert.Equal(0, (await RunAsync(CrossLabApiFactory.Password, "login", "--url", "http://localhost", "--email", CrossLabApiFactory.OwnerEmail, "--password-stdin")).Code);
        var saved = await File.ReadAllTextAsync(CliConfig.PathIn(_config));
        Assert.DoesNotContain(CrossLabApiFactory.Password, saved, StringComparison.Ordinal);
        Assert.DoesNotContain("\"secret\"", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("\"accessToken\"", saved, StringComparison.Ordinal);
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("dpapi:", saved, StringComparison.Ordinal);
        }

        var (code, output, _) = await RunAsync(null, "whoami");
        Assert.Equal(0, code);
        Assert.Contains(CrossLabApiFactory.OwnerEmail, output, StringComparison.Ordinal);

        var created = Json<CreateSessionResponse>((await RunAsync(null, "sessions", "create", "chrome", "--name", "checkout", "--tag", "smoke", "--json")).Output);
        Assert.Equal("checkout", created.Session.TestName);
        Assert.Contains(created.Session.Id.ToString(), (await RunAsync(null, "sessions", "list")).Output, StringComparison.Ordinal);
        Assert.Equal("Cancelled", Json<SessionDto>((await RunAsync(null, "sessions", "stop", created.Session.Id.ToString(), "--json")).Output).State);
        Assert.Contains("Stop", (await RunAsync(null, "sessions", "events", created.Session.Id.ToString())).Output, StringComparison.Ordinal);
        Assert.Contains("no artifacts", (await RunAsync(null, "artifacts", "download", created.Session.Id.ToString(), "--out", Path.Combine(_config, "files"))).Output, StringComparison.Ordinal);

        var run = (await RunAsync(null, "runs", "create", "nightly", "--branch", "main")).Output.Trim();
        Assert.True(Guid.TryParse(run, out _));
        Assert.Contains("is completed", (await RunAsync(null, "runs", "complete", run, "--status", "Completed")).Output, StringComparison.Ordinal);

        // A password sign-in survives an expired access token by refreshing it.
        var config = CliConfig.Load(_config);
        config.AccessExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        config.Save(_config);
        Assert.Equal(0, (await RunAsync(null, "envs")).Code);
        Assert.True(CliConfig.Load(_config).AccessExpiresAt > DateTimeOffset.UtcNow);

        Assert.Equal(0, (await RunAsync(null, "logout")).Code);
        Assert.Equal(3, (await RunAsync(null, "sessions")).Code);
    }

    [Fact]
    public async Task Ci_jobs_use_an_api_key_from_the_environment_until_it_is_revoked()
    {
        _ = _factory.CreateClient();
        Assert.Equal(0, (await RunAsync(CrossLabApiFactory.Password, "login", "--url", "http://localhost", "--email", CrossLabApiFactory.OwnerEmail, "--password-stdin")).Code);
        var key = (await RunAsync(null, "keys", "create", "ci", "--scope", "sessions:create", "--scope", "sessions:view", "--days", "30")).Output.Trim();
        Assert.StartsWith("clk_", key, StringComparison.Ordinal);
        var keyId = Json<List<ApiKeyDto>>((await RunAsync(null, "keys", "--json")).Output).Single().Id;

        Directory.Delete(_config, recursive: true);
        _variables["CROSSLAB_URL"] = "http://localhost";
        _variables["CROSSLAB_API_KEY"] = key;
        Assert.Equal(0, (await RunAsync(null, "sessions", "create", "firefox")).Code);

        // The key can do only what its scopes allow.
        var refused = await RunAsync(null, "runs", "create", "x");
        Assert.Equal(4, refused.Code);
        Assert.Contains("Not allowed", refused.Error, StringComparison.Ordinal);

        _variables.Clear();
        await RunAsync(CrossLabApiFactory.Password, "login", "--url", "http://localhost", "--email", CrossLabApiFactory.OwnerEmail, "--password-stdin");
        Assert.Equal(0, (await RunAsync(null, "keys", "revoke", keyId.ToString())).Code);
        _variables["CROSSLAB_API_KEY"] = key;
        Assert.Equal(3, (await RunAsync(null, "sessions")).Code);
    }

    [Fact]
    public async Task Keys_log_in_from_standard_input_and_mistakes_have_clear_exit_codes()
    {
        using var owner = _factory.CreateClient();
        var key = (await owner.PostAsJsonAsync(
            Contracts.ApiRoutes.ApiKeys, new CreateApiKeyRequest("laptop", ["sessions:view", "nodes:view"])).ReadAsync<CreateApiKeyResponse>()).Key;
        Assert.Equal(0, (await RunAsync(key, "login", "--url", "http://localhost", "--api-key-stdin")).Code);
        if (OperatingSystem.IsWindows())
        {
            var file = await File.ReadAllTextAsync(CliConfig.PathIn(_config));
            Assert.DoesNotContain(key, file, StringComparison.Ordinal);
        }

        Assert.Equal(0, (await RunAsync(null, "nodes", "diagnose")).Code);
        Assert.Equal(2, (await RunAsync(null, "sessions", "--colour", "red")).Code);
        Assert.Equal(2, (await RunAsync(null, "launch", "rockets")).Code);
        Assert.Equal(2, (await RunAsync(null, "sessions", "show", "not-a-guid")).Code);
        Assert.Equal(5, (await RunAsync(null, "sessions", "show", Guid.NewGuid().ToString())).Code);
        Assert.Equal(2, (await RunAsync("not-a-key", "login", "--url", "http://localhost", "--api-key-stdin")).Code);
    }

    [Theory]
    [InlineData("sessions 0f8fad5b-d9cb-469f-a165-70867728950e", "sessions show 0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("artifacts 0f8fad5b-d9cb-469f-a165-70867728950e", "artifacts list 0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("sessions list", "sessions list")]
    [InlineData("artifacts download 0f8fad5b-d9cb-469f-a165-70867728950e", "artifacts download 0f8fad5b-d9cb-469f-a165-70867728950e")]
    public void A_bare_id_implies_show_or_list(string typed, string meant)
    {
        var words = typed.Split(' ').ToList();
        CliApp.ImplyVerb(words);
        Assert.Equal(meant, string.Join(' ', words));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\boot.ini", "boot.ini")]
    [InlineData("report:2026?.txt", "report_2026_.txt")]
    [InlineData("..", "artifact")]
    public void Downloaded_files_stay_in_the_chosen_folder(string name, string expected) => Assert.Equal(expected, CliApp.SafeFileName(name));

    [Fact]
    public void Diagnosis_names_what_needs_attention()
    {
        var node = new NodeDto(Guid.NewGuid(), "win-01", "Offline", "Windows", "X64", "0.1.0", 8, 16_384, [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(-3),
            MemoryUsedMb: 15_900, DiskFreeMb: 2048, RotationPending: true);
        var problems = CliApp.NodeProblems(node).Select(p => p.Problem).ToList();
        Assert.Equal(5, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("is offline, last heard from 3 h ago", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fleet_projects_templates_reservations_and_results_are_managed_from_the_command_line()
    {
        await LogInAsync();
        var project = (await RunAsync(null, "project", "create", "Checkout", "--limit", "3")).Output.Trim();
        Assert.True(Guid.TryParse(project, out _));
        Assert.Equal(0, (await RunAsync(null, "config", "set", "project", "Checkout")).Code);
        Assert.Contains(project, (await RunAsync(null, "config")).Output, StringComparison.Ordinal);
        Assert.Contains("Lab two", (await RunAsync(null, "organizations", "create", "Lab two")).Output, StringComparison.Ordinal);
        Assert.NotEmpty((await RunAsync(null, "nodes", "pair")).Output.Trim());

        var definition = Path.Combine(_config, "template.json");
        await File.WriteAllTextAsync(definition, """{"environmentId":"chrome","settings":{"timeZone":"Europe/Berlin"}}""");
        Assert.Equal("berlin@1", (await RunAsync(null, "templates", "save", "berlin", "--file", definition)).Output.Trim());
        Assert.Contains("Europe/Berlin", (await RunAsync(null, "templates", "show", "berlin")).Output, StringComparison.Ordinal);
        var session = Json<CreateSessionResponse>((await RunAsync(null, "sessions", "create", "--template", "berlin", "--screen", "1280x720", "--json")).Output).Session;
        Assert.Equal((1280, "Europe/Berlin", "berlin"), (session.Configuration!.Settings!.ScreenWidth, session.Configuration.Settings.TimeZone, session.Configuration.Template![..6]));
        Assert.Equal(2, (await RunAsync(null, "sessions", "create", "chrome", "--screen", "big")).Code);

        var first = (await RunAsync(null, "runs", "create", "one")).Output.Trim();
        var second = (await RunAsync(null, "runs", "create", "two")).Output.Trim();
        var report = Path.Combine(_config, "junit.xml");
        await File.WriteAllTextAsync(report, """<testsuite name="s"><testcase name="a"/></testsuite>""");
        Assert.Contains("1 passed, 0 failed", (await RunAsync(null, "runs", "import", first, report)).Output, StringComparison.Ordinal);
        Assert.Contains("imported before", (await RunAsync(null, "runs", "import", first, report)).Output, StringComparison.Ordinal);
        await File.WriteAllTextAsync(report, """<testsuite name="s"><testcase name="a"><failure message="boom"/></testcase></testsuite>""");
        Assert.Equal(0, (await RunAsync(null, "runs", "import", second, report)).Code);
        Assert.Contains("s > a: boom", (await RunAsync(null, "runs", "compare", first, second)).Output, StringComparison.Ordinal);
        Assert.Contains("boom", (await RunAsync(null, "runs", "results", second, "--outcome", "Failed")).Output, StringComparison.Ordinal);
        Assert.Contains("0 passed, 1 failed", (await RunAsync(null, "runs", "show", second)).Output, StringComparison.Ordinal);
        Assert.Contains("Nothing to show", (await RunAsync(null, "reservations")).Output, StringComparison.Ordinal);

        var bundle = Path.Combine(_config, "bundle.zip");
        Assert.Equal(0, (await RunAsync(null, "support-bundle", "--out", bundle)).Code);
        using var zip = System.IO.Compression.ZipFile.OpenRead(bundle);
        Assert.NotEmpty(zip.Entries);
    }

    [Fact]
    public void The_client_keeps_no_cookies()
    {
        using var handler = CrossLabClient.CreateHandler();
        Assert.False(handler.UseCookies);
    }

    [Fact]
    public async Task Exec_runs_the_tests_and_records_their_results_and_exit_code()
    {
        await LogInAsync();
        var folder = Directory.CreateDirectory(Path.Combine(_config, "work")).FullName;
        var old = Path.Combine(folder, "old.xml");
        await File.WriteAllTextAsync(old, "<testsuite/>");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        _variables["GITHUB_REF_NAME"] = "feature/x";
        var script = Path.Combine(folder, OperatingSystem.IsWindows() ? "tests.cmd" : "tests.sh");
        await File.WriteAllTextAsync(script, OperatingSystem.IsWindows()
            ? "@echo ^<testsuite name=\"s\"^>^<testcase name=\"a\"/^>^</testsuite^> > \"%~dp0report.xml\"\r\n@echo %CROSSLAB_RUN% > \"%~dp0run.txt\"\r\n@exit /b %1\r\n"
            : "echo '<testsuite name=\"s\"><testcase name=\"a\"/></testsuite>' > \"$(dirname \"$0\")/report.xml\"\necho $CROSSLAB_RUN > \"$(dirname \"$0\")/run.txt\"\nexit $1\n");
        string[] command = OperatingSystem.IsWindows() ? [script] : ["sh", script];

        foreach (var (exitCode, status) in new[] { (0, "Completed"), (7, "Failed") })
        {
            var result = await RunAsync(null, ["exec", "--run-name", "nightly", "--results", Path.Combine(folder, "*.xml"), "--", .. command, exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            Assert.True(result.Code == exitCode, result.Error);
            Assert.Contains("1 passed, 0 failed", result.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("old.xml", result.Error, StringComparison.Ordinal);
            var run = Json<TestRunDetailDto>((await RunAsync(null, "runs", "show", (await File.ReadAllTextAsync(Path.Combine(folder, "run.txt"))).Trim(), "--json")).Output).Run;
            Assert.Equal((status, "feature/x", 1), (run.Status, run.Branch, run.Results!.Passed));
        }

        Assert.Equal(2, (await RunAsync(null, "exec", "chrome")).Code);
        Assert.Equal(2, (await RunAsync(null, "exec", "--", "no-such-program-here")).Code);

        // The session does not start here, because no node is connected. It is stopped and the run has failed.
        var late = await RunAsync(null, ["exec", "chrome", "--wait-timeout", "1", "--", .. command, "0"]);
        Assert.Equal(1, late.Code);
        var session = Json<List<SessionDto>>((await RunAsync(null, "sessions", "--json")).Output).Single();
        Assert.Equal("Cancelled", session.State);
        Assert.Equal("Failed", Json<TestRunDetailDto>((await RunAsync(null, "runs", "show", session.TestRunId.ToString()!, "--json")).Output).Run.Status);
    }

    [Fact]
    public async Task Waiting_ends_when_a_session_failed()
    {
        await LogInAsync();
        var id = Json<CreateSessionResponse>((await RunAsync(null, "sessions", "create", "chrome", "--json")).Output).Session.Id;
        await RunAsync(null, "sessions", "stop", id.ToString());
        var waited = await RunAsync(null, "session", "wait", id.ToString(), "--timeout", "30");
        Assert.Equal(1, waited.Code);
        Assert.Contains("is cancelled", waited.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Problems_are_json_too_and_the_server_being_away_has_its_own_code()
    {
        var usage = JsonDocument.Parse((await RunAsync(null, "sessions", "show", "x", "--json")).Error).RootElement.GetProperty("error");
        Assert.Equal(("usage", 2), (usage.GetProperty("code").GetString(), usage.GetProperty("exitCode").GetInt32()));
        Assert.Equal(2, (await RunAsync(null, "sessions", "wait", "--timeout", "soon", Guid.NewGuid().ToString())).Code);
        Assert.Equal(2, (await RunAsync(null, "sessions", "--state")).Code);
        Assert.Contains("It has: list, use, create", (await RunAsync(null, "orgs", "delete")).Error, StringComparison.Ordinal);

        // A real connection, to a port where nothing listens.
        using var error = new StringWriter();
        _variables["CROSSLAB_URL"] = "http://127.0.0.1:1";
        _variables["CROSSLAB_API_KEY"] = "clk_secret_value";
        var environment = new CliEnvironment(TextWriter.Null, error, TextReader.Null, false, name => _variables.GetValueOrDefault(name), _config);
        Assert.Equal(6, await new CliApp(environment).RunAsync(["sessions"], CancellationToken.None));
        Assert.DoesNotContain("clk_secret_value", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_checks_the_connection_the_sign_in_and_the_nodes()
    {
        var nothing = await RunAsync(null, "doctor", "--url", "http://localhost");
        Assert.Equal(0, nothing.Code);
        Assert.Contains("Not signed in", nothing.Error, StringComparison.Ordinal);

        await LogInAsync();
        var checks = JsonDocument.Parse((await RunAsync(null, "doctor", "--json")).Output).RootElement.GetProperty("checks").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()).ToList();
        Assert.Contains("connection.version", checks);
        Assert.Contains(checks, c => c!.StartsWith("node", StringComparison.Ordinal));

        _variables["CROSSLAB_API_KEY"] = "clk_wrong";
        var rejected = await RunAsync(null, "doctor");
        Assert.Equal(1, rejected.Code);
        Assert.Contains("not accepted", rejected.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_server_address_forgets_the_credential_of_the_first()
    {
        await LogInAsync();
        Assert.Equal(0, (await RunAsync(null, "config", "set", "url", "https://elsewhere.example")).Code);
        Assert.Null(CliConfig.Load(_config).Secret);
        Assert.Equal(3, (await RunAsync(null, "sessions")).Code);
    }

    [Fact]
    public async Task Completion_knows_every_command_and_help_names_each()
    {
        var help = (await RunAsync(null, "help")).Output;
        Assert.All(CliApp.Commands, c => Assert.Contains(c.Sub is "" or "list" or "show" ? c.Name : $"{c.Name} {c.Sub}", help, StringComparison.Ordinal));
        Assert.Equal("sessions", (await RunAsync(null, "__complete", "--", "sess")).Output.Trim());
        Assert.Contains("create", (await RunAsync(null, "__complete", "--", "session", "-")).Output, StringComparison.Ordinal);
        Assert.Contains("--time-zone", (await RunAsync(null, "__complete", "--", "sessions", "create", "--ti")).Output, StringComparison.Ordinal);
        foreach (var shell in new[] { "powershell", "bash", "zsh", "fish" })
        {
            Assert.Contains("__complete", (await RunAsync(null, "completion", shell)).Output, StringComparison.Ordinal);
        }

        Assert.Equal((await RunAsync(null, "version")).Output, (await RunAsync(null, "--version")).Output);
    }

    [Theory]
    [InlineData("0.2.0", "0.2.5+abc", true)]
    [InlineData("0.2.0", "0.3.0", true)]
    [InlineData("0.2.0", "0.1.0", false)]
    [InlineData("0.2.0", "1.0.0", false)]
    public void The_server_may_be_newer_within_a_major_version(string own, string server, bool expected) =>
        Assert.Equal(expected, CliApp.Compatible(own, server));

    private async Task LogInAsync()
    {
        _ = _factory.CreateClient();
        Assert.Equal(0, (await RunAsync(CrossLabApiFactory.Password, "login", "--url", "http://localhost", "--email", CrossLabApiFactory.OwnerEmail, "--password-stdin")).Code);
    }

    private async Task<(int Code, string Output, string Error)> RunAsync(string? input, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var environment = new CliEnvironment(
            output, error, new StringReader(input ?? string.Empty), InputIsTerminal: false,
            name => _variables.GetValueOrDefault(name), _config, _factory.Server.CreateHandler())
        {
            WorkingDirectory = Path.GetTempPath(),
        };
        var code = await new CliApp(environment).RunAsync(args, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    private static T Json<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
}
