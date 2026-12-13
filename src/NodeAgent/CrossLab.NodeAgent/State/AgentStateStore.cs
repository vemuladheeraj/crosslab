using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.State;

public sealed record AgentState(Guid NodeId, string NodeSecret, Uri ControlPlaneUrl);

/// <summary>
/// Persists the node identity between restarts. The file holds a credential, so on Unix it is
/// created with owner-only permissions. On Windows it lives under the user's local app data.
/// TODO(security): protect the secret with DPAPI on Windows.
/// </summary>
public sealed class AgentStateStore(IOptions<AgentOptions> options)
{
    private const string FileName = "node-state.json";

    public string FilePath { get; } = Path.Combine(ResolveDirectory(options.Value.StateDirectory), FileName);

    public async Task<AgentState?> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(FilePath);
        return await JsonSerializer.DeserializeAsync<AgentState>(stream, JsonSerializerOptions.Web, ct).ConfigureAwait(false);
    }

    public async Task SaveAsync(AgentState state, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var fileOptions = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var stream = new FileStream(FilePath, fileOptions);
        await JsonSerializer.SerializeAsync(stream, state, JsonSerializerOptions.Web, ct).ConfigureAwait(false);
    }

    public void Clear()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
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
