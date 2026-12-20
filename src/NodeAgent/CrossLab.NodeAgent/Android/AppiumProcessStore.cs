using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Persists the CrossLab-launched Appium server process record alongside <c>node-state.json</c>
/// so PID reuse is never mistaken for ownership after an agent restart.
/// </summary>
public sealed class AppiumProcessStore(IOptions<AgentOptions> options) : IAppiumProcessStore
{
    private const string FileName = "appium-server-process.json";
    private readonly Lock _sync = new();

    public string FilePath { get; } = Path.Combine(ResolveDirectory(options.Value.StateDirectory), FileName);

    public AppiumProcessRecord? Load()
    {
        lock (_sync)
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            try
            {
                var bytes = File.ReadAllBytes(FilePath);
                return JsonSerializer.Deserialize<AppiumProcessRecord>(bytes, JsonSerializerOptions.Web);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
    }

    public void Save(AppiumProcessRecord? record)
    {
        lock (_sync)
        {
            if (record is null)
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
            var bytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonSerializerOptions.Web);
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
