using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Persists CrossLab-launched emulator process records locally alongside <c>node-state.json</c>.
/// Ownership always checks InstanceId, PID, and start time together so PID reuse is never mistaken for ownership.
/// </summary>
public sealed class EmulatorProcessStore(IOptions<AgentOptions> options) : IEmulatorProcessStore
{
    private const string FileName = "android-emulator-processes.json";
    private readonly Lock _sync = new();

    public string FilePath { get; } = Path.Combine(ResolveDirectory(options.Value.StateDirectory), FileName);

    public IReadOnlyList<EmulatorProcessRecord> Load()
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
                return JsonSerializer.Deserialize<List<EmulatorProcessRecord>>(bytes, JsonSerializerOptions.Web) ?? [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return [];
            }
        }
    }

    public void Save(IReadOnlyList<EmulatorProcessRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        lock (_sync)
        {
            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, $"{FileName}.{Guid.NewGuid():N}.tmp");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(records, JsonSerializerOptions.Web);
            File.WriteAllBytes(temp, bytes);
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
