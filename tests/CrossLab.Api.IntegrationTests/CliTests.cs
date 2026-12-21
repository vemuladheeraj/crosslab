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

    private async Task<(int Code, string Output, string Error)> RunAsync(string? input, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var environment = new CliEnvironment(
            output, error, new StringReader(input ?? string.Empty), InputIsTerminal: false,
            name => _variables.GetValueOrDefault(name), _config, _factory.Server.CreateHandler());
        var code = await new CliApp(environment).RunAsync(args, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    private static T Json<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
}
