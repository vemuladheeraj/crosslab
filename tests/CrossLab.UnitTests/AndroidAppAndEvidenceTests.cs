using System.IO.Compression;
using System.Text;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class AndroidAppAndEvidenceTests
{
    private static byte[] MakeZip(params (string Name, string Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = zip.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return ms.ToArray();
    }

    [Fact]
    public void ApkValidator_accepts_valid_zip_with_manifest_and_computes_sha256()
    {
        var apk = MakeZip(("AndroidManifest.xml", "manifest"), ("classes.dex", "dex"));
        var res = ApkValidator.Validate(apk);
        Assert.True(res.IsValid);
        Assert.NotNull(res.Sha256);
        Assert.Equal(64, res.Sha256!.Length);
        Assert.Equal(apk.Length, res.SizeBytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ApkValidator_rejects_empty_or_truncated(int length)
    {
        var res = ApkValidator.Validate(new byte[length]);
        Assert.False(res.IsValid);
    }

    [Fact]
    public void ApkValidator_rejects_non_zip_oversized_and_missing_manifest()
    {
        Assert.False(ApkValidator.Validate("not-a-zip"u8).IsValid);

        var withoutManifest = MakeZip(("classes.dex", "dex"));
        var missingRes = ApkValidator.Validate(withoutManifest);
        Assert.False(missingRes.IsValid);
        Assert.Contains("AndroidManifest.xml", missingRes.Error, StringComparison.Ordinal);

        var valid = MakeZip(("AndroidManifest.xml", "0123456789"));
        var tooBig = ApkValidator.Validate(valid, maxSizeBytes: 8);
        Assert.False(tooBig.IsValid);
        Assert.Contains("maximum", tooBig.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("app.apk", true)]
    [InlineData("../app.apk", false)]
    [InlineData("sub/app.apk", false)]
    [InlineData("app.zip", false)]
    [InlineData("", false)]
    public void ApkValidator_validates_filenames(string name, bool expected) =>
        Assert.Equal(expected, ApkValidator.IsSafeFileName(name));

    [Theory]
    [InlineData("com.crosslab.demo", true)]
    [InlineData("com.example.my_app2", true)]
    [InlineData("invalid", false)]
    [InlineData("com.crosslab.demo; rm -rf /", false)]
    [InlineData("../com.crosslab.demo", false)]
    [InlineData("-r", false)]
    public void AndroidAppNameValidator_validates_packages(string pkg, bool expected) =>
        Assert.Equal(expected, AndroidAppNameValidator.IsValidPackageName(pkg));

    [Theory]
    [InlineData(".MainActivity", true)]
    [InlineData("com.crosslab.demo.MainActivity", true)]
    [InlineData(".MainActivity && id", false)]
    [InlineData("../MainActivity", false)]
    [InlineData("", false)]
    public void AndroidAppNameValidator_validates_activities(string act, bool expected) =>
        Assert.Equal(expected, AndroidAppNameValidator.IsValidActivityName(act));

    [Fact]
    public async Task AndroidAppService_installs_inspects_launches_terminates_uninstalls_and_cleans_temp()
    {
        var tempState = Path.Combine(Path.GetTempPath(), $"crosslab-app-test-{Guid.NewGuid():N}");
        try
        {
            var env = new FakeAndroidEnv();
            var runner = new FakeProcessRunner(args =>
            {
                if (args.Contains("install"))
                {
                    return new CommandResult(0, "Performing Streamed Install\nSuccess\n", string.Empty);
                }

                if (args.Contains("packages"))
                {
                    return new CommandResult(0, args.Count == 7 ? "package:com.crosslab.demo\n" : string.Empty, string.Empty);
                }

                if (args.Contains("path"))
                {
                    return new CommandResult(0, "package:/data/app/com.crosslab.demo/base.apk\n", string.Empty);
                }

                if (args.Contains("dumpsys"))
                {
                    return new CommandResult(0, "    versionCode=1 minSdk=26\n    versionName=1.0.0\n", string.Empty);
                }

                if (args.Contains("resolve-activity"))
                {
                    return new CommandResult(0, "priority=0 preferredOrder=0\ncom.crosslab.demo/.MainActivity\n", string.Empty);
                }

                if (args.Contains("am"))
                {
                    return new CommandResult(0, "Status: ok\n", string.Empty);
                }

                if (args.Contains("uninstall"))
                {
                    return new CommandResult(0, "Success\n", string.Empty);
                }

                return new CommandResult(0, string.Empty, string.Empty);
            });

            var service = new AndroidAppService(
                env,
                runner,
                Options.Create(new AndroidOptions { SdkRoot = "/sdk" }),
                Options.Create(new AgentOptions { ControlPlaneUrl = new Uri("http://localhost:5080"), RegistrationToken = "token-1234567890", StateDirectory = tempState }),
                NullLogger<AndroidAppService>.Instance);

            var sessionId = Guid.NewGuid();
            var apk = MakeZip(("AndroidManifest.xml", "m"));
            var bad = await service.LaunchAsync("emulator-5554", "bad;id", null, CancellationToken.None);
            Assert.False(bad.Succeeded);
            Assert.Empty(runner.Calls);

            var install = await service.InstallAsync(sessionId, "emulator-5554", apk, CancellationToken.None);
            Assert.True(install.Installed);
            Assert.NotEmpty(install.Sha256);

            // Verify temp APK was removed immediately after install.
            var sessionDir = Path.Combine(tempState, "tmp-apks", sessionId.ToString("N"));
            Assert.True(!Directory.Exists(sessionDir) || Directory.GetFiles(sessionDir).Length == 0);

            var info = await service.InspectAsync("emulator-5554", "com.crosslab.demo", CancellationToken.None);
            Assert.True(info.Installed);
            Assert.Equal("1.0.0", info.VersionName);
            Assert.Equal("1", info.VersionCode);

            var launch = await service.LaunchAsync("emulator-5554", "com.crosslab.demo", ".MainActivity", CancellationToken.None);
            Assert.True(launch.Succeeded);

            var stop = await service.TerminateAsync("emulator-5554", "com.crosslab.demo", CancellationToken.None);
            Assert.True(stop.Succeeded);

            var uninstall = await service.UninstallAsync("emulator-5554", "com.crosslab.demo", CancellationToken.None);
            Assert.True(uninstall.Succeeded);

            // Every ADB call must target the exact managed serial.
            Assert.All(runner.Calls, c =>
            {
                Assert.Equal("-s", c[0]);
                Assert.Equal("emulator-5554", c[1]);
            });
        }
        finally
        {
            if (Directory.Exists(tempState))
            {
                Directory.Delete(tempState, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AndroidEvidenceService_redacts_and_bounds_logcat_and_validates_media_headers()
    {
        var tempState = Path.Combine(Path.GetTempPath(), $"crosslab-ev-test-{Guid.NewGuid():N}");
        try
        {
            var runner = new FakeProcessRunner(_ => new CommandResult(
                0,
                @"2026-12-20 12:00:00.000 I/Test: path C:\Users\alice\secret.txt and /home/alice/key.pem" + "\n" + new string('A', 6000),
                string.Empty));
            var svc = new AndroidEvidenceService(
                new FakeAndroidEnv(),
                runner,
                new StubAppiumSessionService(),
                new DummyHttpClientFactory(),
                Options.Create(new AndroidOptions { SdkRoot = "/sdk", LogcatMaxBytes = 4096 }),
                Options.Create(new AgentOptions { ControlPlaneUrl = new Uri("http://localhost:5080"), RegistrationToken = "token-1234567890", StateDirectory = tempState }),
                TimeProvider.System,
                NullLogger<AndroidEvidenceService>.Instance);

            var logcat = await svc.CaptureLogcatAsync("emulator-5554", 500, CancellationToken.None);
            Assert.NotNull(logcat);
            Assert.True(logcat!.Length <= 4096);
            var text = Encoding.UTF8.GetString(logcat);
            Assert.DoesNotContain("alice", text, StringComparison.OrdinalIgnoreCase);

            var idle = svc.GetRecordingStatus(Guid.NewGuid());
            Assert.False(idle.Recording);

            var (mp4, err) = await svc.StopRecordingAsync(Guid.NewGuid(), CancellationToken.None);
            Assert.Null(mp4);
            Assert.NotNull(err);

            Assert.True(AndroidEvidenceService.IsPng([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
            Assert.False(AndroidEvidenceService.IsPng([0x00, 0x01, 0x02]));
            Assert.True(AndroidEvidenceService.IsMp4([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p']));
            Assert.False(AndroidEvidenceService.IsMp4([0x00, 0x00, 0x00, 0x00, (byte)'x', (byte)'x', (byte)'x', (byte)'x']));
        }
        finally
        {
            if (Directory.Exists(tempState))
            {
                Directory.Delete(tempState, recursive: true);
            }
        }
    }

    private sealed class FakeAndroidEnv : IAndroidHostEnvironment
    {
        public bool IsWindows => false;
        public bool IsLinux => true;
        public bool IsMacOS => false;
        public string OperatingSystem => "Linux";
        public string Architecture => "X64";
        public int CpuCount => 8;
        public long TotalMemoryMb => 16000;
        public long? GetAvailableDiskMb(string? path) => 50000;
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => path.EndsWith("adb", StringComparison.Ordinal);
        public bool DirectoryExists(string path) => path == "/sdk";
        public bool CanOpenReadWrite(string path) => false;
        public IReadOnlyList<string> GetDirectories(string path) => [];
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => [];
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class FakeProcessRunner(Func<IReadOnlyList<string>, CommandResult> handler) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            Calls.Add(arguments);
            return Task.FromResult(handler(arguments));
        }
    }

    private sealed class StubAppiumSessionService : IAppiumSessionService
    {
        public Uri ServerUri => new("http://127.0.0.1:4723/");
        public AppiumManagedSession? FindLive(Guid crossLabSessionId) => null;
        public void StopAcceptingCommands(Guid crossLabSessionId)
        {
        }

        public Task<AppiumSessionCreateResult> CreateAsync(Guid crossLabSessionId, Guid emulatorInstanceId, string avdName, string adbSerial, int? apiLevel, string runtimeSecret, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(Guid crossLabSessionId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
