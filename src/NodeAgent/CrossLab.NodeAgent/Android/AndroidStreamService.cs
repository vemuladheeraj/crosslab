using System.Collections.Concurrent;
using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>How a viewer watches. Control comes from the control plane's ticket, never from the viewer.</summary>
public sealed record AndroidStreamRequest(bool CanControl, bool PngOnly);

/// <summary>
/// Streams an emulator's screen to one viewer and plays its input on the device.
/// Binary messages are a type byte and a payload: 1 an H.264 key picture, 2 another picture, 3 a PNG image.
/// Text messages are JSON: <c>config</c> and <c>error</c> to the viewer, input from it (see <see cref="AndroidInput"/>).
/// </summary>
public sealed partial class AndroidStreamService(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    IOptions<AndroidOptions> options,
    ILogger<AndroidStreamService> logger)
{
    private const byte KeyPicture = 1;
    private const byte Picture = 2;
    private const byte Png = 3;
    private const int MaxPngBytes = 16 * 1024 * 1024;

    /// <summary>A picture of the stream's size crosses ADB in a few milliseconds; a longer pause means it is complete.</summary>
    private static readonly TimeSpan PictureGap = TimeSpan.FromMilliseconds(12);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AndroidOptions _options = options.Value;
    private readonly AndroidSdkLocator _locator = new(environment, runner, options.Value);
    private readonly ConcurrentDictionary<Guid, int> _viewers = new();

    public bool TryAddViewer(Guid sessionId)
    {
        while (true)
        {
            var count = _viewers.GetValueOrDefault(sessionId);
            if (count >= _options.StreamMaxViewersPerSession)
            {
                return false;
            }

            if (count == 0 ? _viewers.TryAdd(sessionId, 1) : _viewers.TryUpdate(sessionId, count + 1, count))
            {
                return true;
            }
        }
    }

    public void RemoveViewer(Guid sessionId)
    {
        while (_viewers.TryGetValue(sessionId, out var count))
        {
            if (count <= 1 ? _viewers.TryRemove(new KeyValuePair<Guid, int>(sessionId, count)) : _viewers.TryUpdate(sessionId, count - 1, count))
            {
                return;
            }
        }
    }

    /// <param name="isLive">Checked every second. The stream ends as soon as the session does.</param>
    public async Task RunAsync(
        WebSocket socket, LiveAndroidSession session, AndroidStreamRequest request, Func<bool> isLive, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(isLive);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.AdbCommandTimeoutSeconds, 1, 60));
        if (await _locator.ResolveExecutableAsync(_locator.ResolveSdkRoot(), "platform-tools", "adb", timeout, cancellationToken)
                .ConfigureAwait(false) is not { } adb)
        {
            await socket.CloseAsync(WebSocketCloseStatus.InternalServerError, "ADB was not found.", cancellationToken).ConfigureAwait(false);
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Viewers come back with a fresh ticket, so a revoked permission ends within this time.
        stop.CancelAfter(TimeSpan.FromMinutes(_options.StreamMaxMinutes));
        var stream = new Stream(this, socket, session, request, adb, stop.Token);
        LogStarted(session.SessionId, request.CanControl, request.PngOnly);
        Task[] work = [stream.SendAsync(), stream.ReceiveAsync(), stream.PlayInputAsync(), stream.ShowScreenAsync(), stream.WatchAsync(isLive)];
        await Task.WhenAny(work).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(work).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ChannelClosedException)
        {
        }

        await stream.DisposeAsync().ConfigureAwait(false);
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, stream.EndReason, closing.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
            {
            }
        }

        LogEnded(session.SessionId, stream.EndReason);
    }

    /// <summary>The encoder's size: the screen scaled to fit the configured maximum, in multiples of 8.</summary>
    internal static (int Width, int Height) VideoSize(int width, int height, int maxSize)
    {
        var scale = Math.Min(1, (double)maxSize / Math.Max(width, height));
        return (Math.Max(8, (int)(width * scale / 8) * 8), Math.Max(8, (int)(height * scale / 8) * 8));
    }

    private readonly record struct Outgoing(byte[] Data, bool IsText);

    private readonly record struct Display(int Width, int Height, int Rotation);

    private sealed class Stream(
        AndroidStreamService owner, WebSocket socket, LiveAndroidSession session, AndroidStreamRequest request, string adb, CancellationToken token)
        : IAsyncDisposable
    {
        private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
            new BoundedChannelOptions(48) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

        private readonly Channel<AndroidInputMessage> _input = Channel.CreateBounded<AndroidInputMessage>(
            new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });

        private readonly AndroidShell _shell = new(adb, session.AdbSerial);
        private Display _display;
        private CancellationTokenSource? _encoder;
        private bool _pngOnly = request.PngOnly;
        private bool _toldViewOnly;

        public string EndReason { get; private set; } = "The stream ended.";

        public async Task SendAsync()
        {
            await foreach (var message in _outbox.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                await socket.SendAsync(
                    message.Data, message.IsText ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, token).ConfigureAwait(false);
            }
        }

        public async Task ReceiveAsync()
        {
            var buffer = new byte[AndroidInput.MaxMessageBytes];
            while (true)
            {
                var length = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    if (length == buffer.Length)
                    {
                        EndReason = "Input messages are limited in size.";
                        return;
                    }

                    result = await socket.ReceiveAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
                    length += result.Count;
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    EndReason = "The viewer left.";
                    return;
                }

                if (!request.CanControl)
                {
                    if (!_toldViewOnly)
                    {
                        _toldViewOnly = true;
                        await ErrorAsync("You can watch this session, but not control it.").ConfigureAwait(false);
                    }

                    continue;
                }

                if (result.MessageType == WebSocketMessageType.Text && AndroidInput.Parse(buffer.AsSpan(0, length)) is { } message)
                {
                    _input.Writer.TryWrite(message);
                }
            }
        }

        public async Task PlayInputAsync()
        {
            var batch = new List<AndroidInputMessage>();
            while (await _input.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                batch.Clear();
                while (batch.Count < 64 && _input.Reader.TryRead(out var next))
                {
                    batch.Add(next);
                }

                for (var i = 0; i < batch.Count; i++)
                {
                    // A finger that moves faster than the device takes commands only needs its latest position.
                    if (batch[i].Type == "move" && i + 1 < batch.Count && batch[i + 1].Type == "move")
                    {
                        continue;
                    }

                    var display = _display;
                    var (command, error) = AndroidInput.ToCommand(batch[i], display.Width, display.Height);
                    if (command is null || display.Width == 0)
                    {
                        await ErrorAsync(error ?? "The screen is not ready yet.").ConfigureAwait(false);
                        continue;
                    }

                    var output = await _shell.RunAsync(command, token).ConfigureAwait(false);
                    if (output is null || output.Contains("Exception", StringComparison.Ordinal) || output.Contains("Error:", StringComparison.Ordinal))
                    {
                        await ErrorAsync("The device did not accept the input.").ConfigureAwait(false);
                    }
                }
            }
        }

        public async Task ShowScreenAsync()
        {
            var silentEncoders = 0;
            while (!token.IsCancellationRequested)
            {
                if (await owner.ReadDisplayAsync(adb, session.AdbSerial, token).ConfigureAwait(false) is not { } display)
                {
                    EndReason = "The emulator does not report its screen.";
                    return;
                }

                _display = display;
                using var encoder = CancellationTokenSource.CreateLinkedTokenSource(token);
                _encoder = encoder;
                await TextAsync(new
                {
                    type = "config",
                    width = display.Width,
                    height = display.Height,
                    rotation = display.Rotation,
                    control = request.CanControl,
                    video = _pngOnly ? "png" : "h264",
                    maxMinutes = owner._options.StreamMaxMinutes,
                }).ConfigureAwait(false);
                await SendScreenshotAsync(null).ConfigureAwait(false);
                try
                {
                    if (_pngOnly)
                    {
                        await PollScreenshotsAsync(encoder.Token).ConfigureAwait(false);
                    }
                    else if (await EncodeAsync(display, encoder.Token).ConfigureAwait(false))
                    {
                        silentEncoders = 0;
                    }
                    else if (++silentEncoders >= 3)
                    {
                        // Some images and hosts cannot encode video. Pictures still work there.
                        _pngOnly = true;
                        owner.LogPngFallback(session.SessionId);
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // The screen turned: start again at the new size.
                }
            }
        }

        /// <summary>Ends the stream with the session, and restarts the picture when the screen turns.</summary>
        public async Task WatchAsync(Func<bool> isLive)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (!isLive())
                {
                    EndReason = "The session ended.";
                    return;
                }

                if (await owner.ReadDisplayAsync(adb, session.AdbSerial, token).ConfigureAwait(false) is { } display
                    && display != _display && _display.Width > 0)
                {
                    _display = display;
                    try
                    {
                        await (_encoder?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _outbox.Writer.TryComplete();
            await _shell.DisposeAsync().ConfigureAwait(false);
        }

        /// <returns>Whether the encoder produced any picture.</returns>
        private async Task<bool> EncodeAsync(Display display, CancellationToken cancellationToken)
        {
            var (width, height) = VideoSize(display.Width, display.Height, owner._options.StreamMaxSize);
            var bitRate = owner._options.StreamBitRate.ToString(CultureInfo.InvariantCulture);
            using var process = AdbProcess.Start(adb, [
                "-s", session.AdbSerial, "exec-out",
                $"echo $$; exec screenrecord --output-format=h264 --size {width}x{height} --bit-rate {bitRate} --time-limit 180 -"]);
            var output = process.StandardOutput.BaseStream;
            var remotePid = await ReadPidAsync(output, cancellationToken).ConfigureAwait(false);
            var reader = new H264AccessUnitReader();
            var buffer = new byte[64 * 1024];
            var produced = false;

            // Android sends nothing while the screen does not change, so a still screen is shown as a picture.
            using var still = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var fallback = Task.Delay(TimeSpan.FromSeconds(1.5), still.Token)
                .ContinueWith(_ => SendScreenshotAsync(null), still.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default)
                .Unwrap();
            try
            {
                Task<int>? read = null;
                while (!reader.IsBroken)
                {
                    read ??= output.ReadAsync(buffer, cancellationToken).AsTask();
                    if (!read.IsCompleted && await Task.WhenAny(read, Task.Delay(PictureGap, cancellationToken)).ConfigureAwait(false) != read
                        && reader.Flush() is { } pending)
                    {
                        produced |= await QueueAsync(pending, still).ConfigureAwait(false);
                    }

                    var count = await read.ConfigureAwait(false);
                    read = null;
                    if (count == 0)
                    {
                        break;
                    }

                    foreach (var unit in reader.Append(buffer.AsSpan(0, count)))
                    {
                        produced |= await QueueAsync(unit, still).ConfigureAwait(false);
                    }
                }

                if (reader.Flush() is { } last)
                {
                    produced |= await QueueAsync(last, still).ConfigureAwait(false);
                }

                return produced;
            }
            finally
            {
                await still.CancelAsync().ConfigureAwait(false);
                await AdbProcess.StopAsync(process).ConfigureAwait(false);
                if (remotePid is { } pid)
                {
                    // Ending ADB does not end the encoder on the device.
                    await owner.RunAdbAsync(adb, ["-s", session.AdbSerial, "shell", "kill", pid], CancellationToken.None).ConfigureAwait(false);
                }

                await fallback.ContinueWith(static _ => { }, TaskScheduler.Default).ConfigureAwait(false);
            }
        }

        private async Task<bool> QueueAsync(H264AccessUnit unit, CancellationTokenSource still)
        {
            await still.CancelAsync().ConfigureAwait(false);
            var data = new byte[unit.Data.Length + 1];
            data[0] = unit.IsKey ? KeyPicture : Picture;
            unit.Data.CopyTo(data, 1);

            // A viewer that cannot keep up would see ever older pictures. Waiting here slows the encoder instead.
            await _outbox.Writer.WriteAsync(new Outgoing(data, false), token).ConfigureAwait(false);
            return true;
        }

        private async Task PollScreenshotsAsync(CancellationToken cancellationToken)
        {
            byte[]? last = null;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(owner._options.StreamPngIntervalMs));
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                last = await SendScreenshotAsync(last).ConfigureAwait(false) ?? last;
            }
        }

        /// <returns>The image's hash, or null if nothing was sent.</returns>
        private async Task<byte[]?> SendScreenshotAsync(byte[]? unlessHash)
        {
            var png = await CaptureAsync(adb, session.AdbSerial, token).ConfigureAwait(false);
            if (png is null)
            {
                return null;
            }

            var hash = SHA256.HashData(png);
            if (unlessHash is not null && hash.AsSpan().SequenceEqual(unlessHash))
            {
                return null;
            }

            await _outbox.Writer.WriteAsync(new Outgoing([Png, .. png], false), token).ConfigureAwait(false);
            return hash;
        }

        private Task ErrorAsync(string message) => TextAsync(new { type = "error", message });

        private async Task TextAsync(object message) =>
            await _outbox.Writer.WriteAsync(new Outgoing(JsonSerializer.SerializeToUtf8Bytes(message, Json), true), token).ConfigureAwait(false);

        private static async Task<string?> ReadPidAsync(System.IO.Stream output, CancellationToken cancellationToken)
        {
            var line = new StringBuilder();
            var one = new byte[1];
            while (line.Length < 12 && await output.ReadAsync(one, cancellationToken).ConfigureAwait(false) == 1)
            {
                if (one[0] == '\n')
                {
                    return int.TryParse(line.ToString().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? line.ToString().Trim() : null;
                }

                line.Append((char)one[0]);
            }

            return null;
        }
    }

    private async Task<Display?> ReadDisplayAsync(string adb, string serial, CancellationToken cancellationToken)
    {
        var result = await RunAdbAsync(
            adb, ["-s", serial, "shell", "dumpsys window displays | grep -m 2 -o -E 'cur=[0-9]+x[0-9]+|ROTATION_[0-9]+'"],
            cancellationToken).ConfigureAwait(false);
        var size = AndroidDeviceControl.DisplaySize().Match(result.Output);
        if (!size.Success)
        {
            return null;
        }

        var rotation = result.Output.Contains("ROTATION_90", StringComparison.Ordinal) ? 1
            : result.Output.Contains("ROTATION_180", StringComparison.Ordinal) ? 2
            : result.Output.Contains("ROTATION_270", StringComparison.Ordinal) ? 3 : 0;
        return new Display(
            int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture), rotation);
    }

    private static async Task<byte[]?> CaptureAsync(string adb, string serial, CancellationToken cancellationToken)
    {
        Process? process = null;
        try
        {
            process = AdbProcess.Start(adb, ["-s", serial, "exec-out", "screencap", "-p"]);
            using var image = new MemoryStream();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var buffer = new byte[64 * 1024];
            int count;
            while ((count = await process.StandardOutput.BaseStream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (image.Length + count > MaxPngBytes)
                {
                    return null;
                }

                image.Write(buffer, 0, count);
            }

            var png = image.ToArray();
            return AndroidEvidenceService.IsPng(png) ? png : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
        finally
        {
            if (process is not null)
            {
                await AdbProcess.StopAsync(process).ConfigureAwait(false);
            }
        }
    }

    private async Task<CommandResult> RunAdbAsync(string adb, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            return await runner.RunAsync(adb, arguments, TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Live view of session {SessionId} started (control: {CanControl}, pictures only: {PngOnly})")]
    private partial void LogStarted(Guid sessionId, bool canControl, bool pngOnly);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live view of session {SessionId} ended: {Reason}")]
    private partial void LogEnded(Guid sessionId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The emulator of session {SessionId} produced no video; the live view falls back to pictures")]
    private partial void LogPngFallback(Guid sessionId);
}
