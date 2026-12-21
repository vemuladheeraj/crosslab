using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.State;

public sealed record AgentState(Guid NodeId, string NodeSecret, Uri ControlPlaneUrl);

/// <summary>
/// Persists the node identity between restarts. The file holds a credential: on Windows the secret is encrypted
/// for the current user (DPAPI), elsewhere only the owner can read the file.
/// </summary>
public sealed class AgentStateStore(IOptions<AgentOptions> options)
{
    private const string FileName = "node-state.json";

    /// <param name="Protected">False in files from before encryption; they are read and replaced on the next save.</param>
    private sealed record StoredState(Guid NodeId, string NodeSecret, Uri ControlPlaneUrl, bool Protected = false);

    public string FilePath { get; } = Path.Combine(ResolveDirectory(options.Value.StateDirectory), FileName);

    public async Task<AgentState?> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            StoredState? stored;
            await using (var stream = File.OpenRead(FilePath))
            {
                stored = await JsonSerializer.DeserializeAsync<StoredState>(stream, JsonSerializerOptions.Web, ct).ConfigureAwait(false);
            }

            return stored is null
                ? null
                : new AgentState(stored.NodeId, stored.Protected ? Unprotect(stored.NodeSecret) : stored.NodeSecret, stored.ControlPlaneUrl);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException or FormatException or PlatformNotSupportedException)
        {
            // Damaged, or copied from another user or machine: worthless here, so the node registers again.
            return null;
        }
    }

    /// <summary>Replaces the file in one step, so a crash cannot leave the node without its identity.</summary>
    public async Task SaveAsync(AgentState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var fileOptions = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stored = OperatingSystem.IsWindows()
            ? new StoredState(state.NodeId, Protect(state.NodeSecret), state.ControlPlaneUrl, Protected: true)
            : new StoredState(state.NodeId, state.NodeSecret, state.ControlPlaneUrl);
        var temporary = FilePath + ".new";
        await using (var stream = new FileStream(temporary, fileOptions))
        {
            await JsonSerializer.SerializeAsync(stream, stored, JsonSerializerOptions.Web, ct).ConfigureAwait(false);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }

    private static string Protect(string secret) => OperatingSystem.IsWindows()
        ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser))
        : throw new PlatformNotSupportedException();

    private static string Unprotect(string secret) => OperatingSystem.IsWindows()
        ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser))
        : throw new PlatformNotSupportedException();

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
