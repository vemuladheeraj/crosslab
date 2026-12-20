using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public sealed record UiAutomator2PortReservation(Guid SessionId, int Port, DateTimeOffset ReservedAt);

public interface IUiAutomator2PortStore
{
    IReadOnlyList<UiAutomator2PortReservation> Load();

    void Save(IReadOnlyList<UiAutomator2PortReservation> reservations);
}

/// <summary>Persists UiAutomator2 system port reservations alongside <c>node-state.json</c>.</summary>
public sealed class UiAutomator2PortStore(IOptions<AgentOptions> options) : IUiAutomator2PortStore
{
    private const string FileName = "appium-session-ports.json";
    private readonly Lock _sync = new();

    public string FilePath { get; } = Path.Combine(ResolveDirectory(options.Value.StateDirectory), FileName);

    public IReadOnlyList<UiAutomator2PortReservation> Load()
    {
        lock (_sync)
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            try
            {
                var bytes = File.ReadAllBytes(FilePath);
                return JsonSerializer.Deserialize<List<UiAutomator2PortReservation>>(bytes, JsonSerializerOptions.Web) ?? [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return [];
            }
        }
    }

    public void Save(IReadOnlyList<UiAutomator2PortReservation> reservations)
    {
        ArgumentNullException.ThrowIfNull(reservations);
        lock (_sync)
        {
            if (reservations.Count == 0)
            {
                if (File.Exists(FilePath))
                {
                    File.Delete(FilePath);
                }

                return;
            }

            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, $"{FileName}.{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(reservations, JsonSerializerOptions.Web));
            File.Move(temp, FilePath, overwrite: true);
        }
    }

    private static string ResolveDirectory(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Environment.ExpandEnvironmentVariables(configured);
        }

        var root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return Path.Combine(root, OperatingSystem.IsWindows() ? "CrossLab" : "crosslab", "agent");
    }
}

/// <summary>
/// Allocates unique host-side UiAutomator2 <c>systemPort</c> values safely across concurrent sessions.
/// Never assumes a port is free solely because it is missing from the in-memory reservation table.
/// </summary>
public sealed class UiAutomator2SystemPortAllocator : IDisposable
{
    private readonly IAndroidHostEnvironment _environment;
    private readonly IUiAutomator2PortStore _store;
    private readonly AppiumOptions _options;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, UiAutomator2PortReservation> _held = [];

    public UiAutomator2SystemPortAllocator(
        IAndroidHostEnvironment environment,
        IUiAutomator2PortStore store,
        IOptions<AndroidOptions> options,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        _environment = environment;
        _store = store;
        _options = options.Value.Appium;
        _clock = clock;

        foreach (var record in _store.Load())
        {
            _held[record.SessionId] = record;
        }
    }

    public int HeldCount
    {
        get
        {
            _gate.Wait();
            try
            {
                return _held.Count;
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    /// <summary>Reserves a unique, currently free loopback port for the session, or returns null when exhausted.</summary>
    public async Task<int?> TryAllocateAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (_options.SystemPortRangeEnd < _options.SystemPortRangeStart)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_held.TryGetValue(sessionId, out var existing))
            {
                return existing.Port;
            }

            var usedPorts = _held.Values.Select(r => r.Port).ToHashSet();
            for (var port = _options.SystemPortRangeStart; port <= _options.SystemPortRangeEnd; port++)
            {
                if (port == _options.AppiumPort || usedPorts.Contains(port))
                {
                    continue;
                }

                var listening = await _environment
                    .ProbeTcpAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(250), cancellationToken)
                    .ConfigureAwait(false);
                if (listening)
                {
                    continue;
                }

                _held[sessionId] = new UiAutomator2PortReservation(sessionId, port, _clock.GetUtcNow());
                _store.Save([.. _held.Values]);
                return port;
            }

            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Releases a session's reserved port. Safe to repeat.</summary>
    public async Task ReleaseAsync(Guid sessionId)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_held.Remove(sessionId))
            {
                _store.Save([.. _held.Values]);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Clears stale persisted reservations after the previous Appium server has been recovered.</summary>
    public async Task ClearStaleAsync()
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_held.Count > 0)
            {
                _held.Clear();
                _store.Save([]);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
