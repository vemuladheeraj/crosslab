using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CrossLab.Infrastructure.Artifacts;

/// <summary>Stores evidence in a local directory. Paths are built only from GUIDs, never from client input.</summary>
internal sealed class LocalArtifactStore(IOptions<ArtifactOptions> options, IHostEnvironment environment) : IArtifactStore
{
    private readonly string _root = Path.GetFullPath(options.Value.Directory, environment.ContentRootPath);

    public async Task WriteAsync(Guid sessionId, Guid artifactId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var path = PathFor(sessionId, artifactId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
    }

    public Stream? OpenRead(Guid sessionId, Guid artifactId)
    {
        var path = PathFor(sessionId, artifactId);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    public void Delete(Guid sessionId, Guid artifactId)
    {
        var path = PathFor(sessionId, artifactId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    private string PathFor(Guid sessionId, Guid artifactId) =>
        Path.Combine(_root, sessionId.ToString("N"), artifactId.ToString("N"));
}
