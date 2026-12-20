using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public interface IAndroidEvidenceService
{
    Task<byte[]?> CaptureScreenshotAsync(Guid sessionId, string adbSerial, CancellationToken cancellationToken);

    Task<byte[]?> CaptureLogcatAsync(string adbSerial, int? maxLines, CancellationToken cancellationToken);

    Task<AndroidRecordingStatusDto> StartRecordingAsync(
        Guid sessionId, string adbSerial, int? maxDurationSeconds, CancellationToken cancellationToken);

    Task<(byte[]? Mp4Bytes, string? Error)> StopRecordingAsync(Guid sessionId, CancellationToken cancellationToken);

    AndroidRecordingStatusDto GetRecordingStatus(Guid sessionId);

    Task CleanupSessionAsync(Guid sessionId, CancellationToken cancellationToken);
}

/// <summary>
/// Captures bounded, privacy-safe Android evidence scoped strictly to a session's managed ADB serial:
/// screenshots (Appium first, ADB fallback), redacted Logcat snapshots, and controlled <c>screenrecord</c> MP4 clips.
/// </summary>
public sealed partial class AndroidEvidenceService : IAndroidEvidenceService
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private sealed class ActiveRecording
    {
        public required Guid SessionId { get; init; }
        public required string Adb { get; init; }
        public required string AdbSerial { get; init; }
        public required string RemotePath { get; init; }
        public required string Tag { get; init; }
        public required DateTimeOffset StartedAt { get; init; }
        public Process? Process { get; set; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private readonly IAndroidHostEnvironment _environment;
    private readonly IProcessRunner _runner;
    private readonly IAppiumSessionService _appiumSessions;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AndroidSdkLocator _locator;
    private readonly AndroidOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<AndroidEvidenceService> _logger;
    private readonly string _tempRoot;
    private readonly TimeSpan _commandTimeout;
    private readonly ConcurrentDictionary<Guid, ActiveRecording> _recordings = new();

    public AndroidEvidenceService(
        IAndroidHostEnvironment environment,
        IProcessRunner runner,
        IAppiumSessionService appiumSessions,
        IHttpClientFactory httpClientFactory,
        IOptions<AndroidOptions> androidOptions,
        IOptions<AgentOptions> agentOptions,
        TimeProvider clock,
        ILogger<AndroidEvidenceService> logger)
    {
        ArgumentNullException.ThrowIfNull(androidOptions);
        ArgumentNullException.ThrowIfNull(agentOptions);
        _environment = environment;
        _runner = runner;
        _appiumSessions = appiumSessions;
        _httpClientFactory = httpClientFactory;
        _options = androidOptions.Value;
        _clock = clock;
        _logger = logger;
        _locator = new AndroidSdkLocator(environment, runner, _options);
        _commandTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.AdbCommandTimeoutSeconds, 1, 60));
        _tempRoot = Path.Combine(Path.GetDirectoryName(new AgentStateStore(agentOptions).FilePath)!, "tmp-evidence");
    }

    public async Task<byte[]?> CaptureScreenshotAsync(Guid sessionId, string adbSerial, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);

        // Prefer Appium W3C screenshot when a live UiAutomator2 session exists (no device temp files).
        if (_appiumSessions.FindLive(sessionId) is { } live)
        {
            var viaAppium = await TryAppiumScreenshotAsync(live.AppiumSessionId, cancellationToken).ConfigureAwait(false);
            if (IsPng(viaAppium))
            {
                return viaAppium;
            }
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return null;
        }

        var token = Guid.NewGuid().ToString("N");
        var remotePath = $"/data/local/tmp/crosslab_shot_{token}.png";
        var localDir = SessionTempDir(sessionId);
        var localPath = Path.Combine(localDir, $"{token}.png");
        try
        {
            Directory.CreateDirectory(localDir);
            var cap = await RunAsync(adb, ["-s", adbSerial, "shell", "screencap", "-p", remotePath], _commandTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!cap.Succeeded)
            {
                return null;
            }

            var pull = await RunAsync(adb, ["-s", adbSerial, "pull", remotePath, localPath], _commandTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!pull.Succeeded || !File.Exists(localPath))
            {
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken).ConfigureAwait(false);
            return IsPng(bytes) ? bytes : null;
        }
        finally
        {
            TryDeleteFile(localPath);
            _ = await RunAsync(adb, ["-s", adbSerial, "shell", "rm", "-f", remotePath], _commandTimeout, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    public async Task<byte[]?> CaptureLogcatAsync(string adbSerial, int? maxLines, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return null;
        }

        var lines = Math.Clamp(maxLines ?? _options.LogcatMaxLines, 100, _options.LogcatMaxLines);
        var res = await RunAsync(
            adb,
            ["-s", adbSerial, "logcat", "-d", "-t", lines.ToString(CultureInfo.InvariantCulture), "-v", "threadtime"],
            _commandTimeout,
            cancellationToken).ConfigureAwait(false);
        if (!res.Succeeded)
        {
            return null;
        }

        var redacted = AndroidLogRedactor.Redact(res.Output);
        var bytes = Encoding.UTF8.GetBytes(redacted);
        if (bytes.Length <= _options.LogcatMaxBytes)
        {
            return bytes;
        }

        // Keep the newest tail when over the configured cap.
        var start = bytes.Length - _options.LogcatMaxBytes;
        while (start < bytes.Length && (bytes[start] & 0xC0) == 0x80)
        {
            start++;
        }

        return bytes[start..];
    }

    public async Task<AndroidRecordingStatusDto> StartRecordingAsync(
        Guid sessionId, string adbSerial, int? maxDurationSeconds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (_recordings.TryGetValue(sessionId, out var existing))
        {
            return new AndroidRecordingStatusDto(true, "Recording", $"{existing.Tag}.mp4", existing.StartedAt);
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidRecordingStatusDto(false, "AdbUnavailable");
        }

        var duration = Math.Clamp(maxDurationSeconds ?? _options.RecordingMaxDurationSeconds, 5, Math.Min(180, _options.RecordingMaxDurationSeconds));
        var tag = $"crosslab_rec_{Guid.NewGuid():N}";
        var remotePath = $"/data/local/tmp/{tag}.mp4";
        var rec = new ActiveRecording
        {
            SessionId = sessionId,
            Adb = adb,
            AdbSerial = adbSerial,
            RemotePath = remotePath,
            Tag = tag,
            StartedAt = _clock.GetUtcNow(),
        };

        if (!_recordings.TryAdd(sessionId, rec))
        {
            var current = _recordings[sessionId];
            return new AndroidRecordingStatusDto(true, "Recording", $"{current.Tag}.mp4", current.StartedAt);
        }

        try
        {
            var psi = new ProcessStartInfo(adb)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(adbSerial);
            psi.ArgumentList.Add("shell");
            psi.ArgumentList.Add("screenrecord");
            psi.ArgumentList.Add("--time-limit");
            psi.ArgumentList.Add(duration.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--bit-rate");
            psi.ArgumentList.Add("2000000");
            psi.ArgumentList.Add(remotePath);

            var process = Process.Start(psi);
            if (process is null)
            {
                _recordings.TryRemove(sessionId, out _);
                return new AndroidRecordingStatusDto(false, "StartFailed");
            }

            rec.Process = process;
            LogRecordingStarted(sessionId, adbSerial, duration);
            return new AndroidRecordingStatusDto(true, "Recording", $"{tag}.mp4", rec.StartedAt);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            _recordings.TryRemove(sessionId, out _);
            LogRecordingError(ex, sessionId);
            return new AndroidRecordingStatusDto(false, "StartFailed");
        }
    }

    public async Task<(byte[]? Mp4Bytes, string? Error)> StopRecordingAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (!_recordings.TryRemove(sessionId, out var rec))
        {
            return (null, "No active recording for this session.");
        }

        await rec.Gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        var localDir = SessionTempDir(sessionId);
        var localPath = Path.Combine(localDir, $"{rec.Tag}.mp4");
        try
        {
            // Signal ONLY our own screenrecord process by matching its unique temp path.
            _ = await RunAsync(
                rec.Adb, ["-s", rec.AdbSerial, "shell", "pkill", "-INT", "-f", rec.Tag],
                _commandTimeout, CancellationToken.None).ConfigureAwait(false);

            if (rec.Process is { } proc)
            {
                try
                {
                    using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                    await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                    catch (Exception)
                    {
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }

            // Brief settle for screenrecord moov atom flush.
            await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None).ConfigureAwait(false);

            Directory.CreateDirectory(localDir);
            var pull = await RunAsync(
                rec.Adb, ["-s", rec.AdbSerial, "pull", rec.RemotePath, localPath],
                TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
            if (!pull.Succeeded || !File.Exists(localPath))
            {
                return (null, "Recording file could not be pulled from the emulator.");
            }

            var info = new FileInfo(localPath);
            if (info.Length == 0)
            {
                return (null, "The recording has no frames. Automated Test Device (ATD) images do not draw apps by default, and some images cannot record.");
            }

            if (info.Length > _options.RecordingMaxBytes)
            {
                return (null, $"The recorded MP4 exceeds the maximum allowed size of {_options.RecordingMaxBytes} bytes.");
            }

            var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken).ConfigureAwait(false);
            if (!IsMp4(bytes))
            {
                return (null, "The pulled recording is not a valid MP4 file.");
            }

            LogRecordingStopped(sessionId, bytes.Length);
            return (bytes, null);
        }
        finally
        {
            TryDeleteFile(localPath);
            _ = await RunAsync(rec.Adb, ["-s", rec.AdbSerial, "shell", "rm", "-f", rec.RemotePath], _commandTimeout, CancellationToken.None)
                .ConfigureAwait(false);
            rec.Gate.Release();
        }
    }

    public AndroidRecordingStatusDto GetRecordingStatus(Guid sessionId) =>
        _recordings.TryGetValue(sessionId, out var rec)
            ? new AndroidRecordingStatusDto(true, "Recording", $"{rec.Tag}.mp4", rec.StartedAt)
            : new AndroidRecordingStatusDto(false, "Idle");

    public async Task CleanupSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (_recordings.ContainsKey(sessionId))
        {
            await StopRecordingAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }

        var dir = SessionTempDir(sessionId);
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngSignature.Length && bytes[..PngSignature.Length].SequenceEqual(PngSignature);

    public static bool IsMp4(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[4] == 'f' && bytes[5] == 't' && bytes[6] == 'y' && bytes[7] == 'p';

    private async Task<byte[]?> TryAppiumScreenshotAsync(string appiumSessionId, CancellationToken cancellationToken)
    {
        try
        {
            var http = _httpClientFactory.CreateClient("appium-evidence");
            var uri = new Uri(_appiumSessions.ServerUri, $"session/{Uri.EscapeDataString(appiumSessionId)}/screenshot");
            using var response = await http.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String)
            {
                var b64 = value.GetString();
                if (!string.IsNullOrWhiteSpace(b64))
                {
                    return Convert.FromBase64String(b64);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or FormatException)
        {
            // Fall back to ADB screencap.
        }

        return null;
    }

    private string SessionTempDir(Guid sessionId) => Path.Combine(_tempRoot, sessionId.ToString("N"));

    private Task<string?> ResolveAdbAsync(CancellationToken cancellationToken) =>
        _locator.ResolveExecutableAsync(_locator.ResolveSdkRoot(), "platform-tools", "adb", _commandTimeout, cancellationToken);

    private async Task<CommandResult> RunAsync(
        string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await _runner.RunAsync(fileName, arguments, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Started Android screenrecord for session {SessionId} on {AdbSerial} (max={DurationSeconds}s)")]
    private partial void LogRecordingStarted(Guid sessionId, string adbSerial, int durationSeconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped Android screenrecord for session {SessionId} ({Bytes} bytes)")]
    private partial void LogRecordingStopped(Guid sessionId, int bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to start Android screenrecord for session {SessionId}")]
    private partial void LogRecordingError(Exception exception, Guid sessionId);
}
