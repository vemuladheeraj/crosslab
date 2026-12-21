using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CrossLab.Infrastructure.Artifacts;

/// <summary>
/// Stores evidence in a local directory, encrypted when a key is configured. Paths are built only from GUIDs,
/// never from client input.
/// </summary>
internal sealed class LocalArtifactStore : IArtifactStore
{
    private const string PartialSuffix = ".part";

    private readonly string _root;
    private readonly ArtifactKeys _keys;
    private readonly bool _requireEncryption;

    public LocalArtifactStore(IOptions<ArtifactOptions> options, IHostEnvironment environment)
    {
        _root = Path.GetFullPath(options.Value.Directory, environment.ContentRootPath);
        _keys = new ArtifactKeys(options.Value);
        _requireEncryption = options.Value.RequireEncryption;
    }

    public bool IsEncrypting => _keys.CurrentId is not null;

    /// <summary>Whether evidence can be written, and how much room there is.</summary>
    public (bool Writable, long FreeMb) Probe()
    {
        try
        {
            Directory.CreateDirectory(_root);
            var file = Path.Combine(_root, $".probe-{Guid.NewGuid():N}");
            File.WriteAllBytes(file, [0]);
            File.Delete(file);
            return (true, new DriveInfo(_root).AvailableFreeSpace / (1024 * 1024));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (false, 0);
        }
    }

    public async Task<StoredArtifact?> WriteAsync(
        Guid sessionId, Guid artifactId, Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = PathFor(sessionId, artifactId);
        var partial = path + PartialSuffix;
        try
        {
            StoredArtifact? stored;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write))
            {
                stored = await CopyAsync(content, file, EncryptedArtifact.Identity(sessionId, artifactId), maxBytes, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (stored is not null)
            {
                // Readers see the whole file or none of it.
                File.Move(partial, path, overwrite: true);
            }

            return stored;
        }
        finally
        {
            Remove(partial);
        }
    }

    public Stream? OpenRead(Guid sessionId, Guid artifactId)
    {
        FileStream file;
        try
        {
            file = File.OpenRead(PathFor(sessionId, artifactId));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        try
        {
            if (EncryptedArtifact.ReadKeyId(file) is { } keyId)
            {
                return EncryptedArtifact.OpenContent(file, keyId, _keys, EncryptedArtifact.Identity(sessionId, artifactId));
            }

            if (_requireEncryption)
            {
                throw new ArtifactUnreadableException("The evidence file is not encrypted, and Artifacts:RequireEncryption is on.");
            }

            file.Position = 0;
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Delete(Guid sessionId, Guid artifactId) => Remove(PathFor(sessionId, artifactId));

    /// <summary>
    /// Brings files from before encryption, or under an earlier key, to the current key. Files that are not
    /// encrypted are left alone when encryption is required: they could have been planted.
    /// </summary>
    public async Task<(int Converted, int Failed, int Plain)> ConvertAsync(CancellationToken cancellationToken)
    {
        int converted = 0, failed = 0, plain = 0;
        if (!Directory.Exists(_root))
        {
            return (converted, failed, plain);
        }

        foreach (var path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (path.EndsWith(PartialSuffix, StringComparison.Ordinal))
                {
                    if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddHours(-6))
                    {
                        Remove(path);
                    }

                    continue;
                }

                if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var artifactId)
                    || !Guid.TryParseExact(Path.GetFileName(Path.GetDirectoryName(path)), "N", out var sessionId))
                {
                    continue;
                }

                string? keyId;
                await using (var file = File.OpenRead(path))
                {
                    keyId = EncryptedArtifact.ReadKeyId(file);
                }

                if (keyId is null && (_keys.CurrentId is null || _requireEncryption))
                {
                    plain++;
                }
                else if (_keys.CurrentId is { } current && keyId != current
                    && await ConvertFileAsync(sessionId, artifactId, path, cancellationToken).ConfigureAwait(false))
                {
                    converted++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Deleted by retention in the meantime is not a failure.
                failed += File.Exists(path) ? 1 : 0;
            }
        }

        return (converted, failed, plain);
    }

    private async Task<bool> ConvertFileAsync(Guid sessionId, Guid artifactId, string path, CancellationToken cancellationToken)
    {
        var partial = path + PartialSuffix;
        try
        {
            if (OpenRead(sessionId, artifactId) is not { } source)
            {
                return false;
            }

            await using (source.ConfigureAwait(false))
            {
                await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write);
                await CopyAsync(source, file, EncryptedArtifact.Identity(sessionId, artifactId), long.MaxValue, cancellationToken).ConfigureAwait(false);
            }

            if (!File.Exists(path))
            {
                return false;
            }

            File.Move(partial, path, overwrite: true);
            return true;
        }
        finally
        {
            Remove(partial);
        }
    }

    private async Task<StoredArtifact?> CopyAsync(
        Stream content, FileStream file, byte[] identity, long maxBytes, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var cipher = _keys.CurrentId is { } id ? EncryptedArtifact.WriteHeader(file, id, _keys.Find(id)!, identity) : null;
        var chunk = new byte[EncryptedArtifact.ChunkBytes];
        var following = new byte[EncryptedArtifact.ChunkBytes];
        var output = new byte[EncryptedArtifact.ChunkBytes + EncryptedArtifact.TagBytes];
        long total = 0;
        var read = await content.ReadAtLeastAsync(chunk, chunk.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        for (long index = 0; read > 0; index++)
        {
            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            hash.AppendData(chunk, 0, read);

            // One chunk ahead, because the last one is sealed differently.
            var next = read < chunk.Length
                ? 0
                : await content.ReadAtLeastAsync(following, following.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            ReadOnlyMemory<byte> block = chunk.AsMemory(0, read);
            if (cipher is not null)
            {
                EncryptedArtifact.Seal(cipher, block.Span, output, identity, index, last: next == 0);
                block = output.AsMemory(0, read + EncryptedArtifact.TagBytes);
            }

            await file.WriteAsync(block, cancellationToken).ConfigureAwait(false);
            (chunk, following, read) = (following, chunk, next);
        }

        return total == 0 ? null : new StoredArtifact(total, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    private static void Remove(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            try
            {
                Directory.Delete(directory);
            }
            catch (IOException)
            {
                // Another file of this session arrived in the meantime.
            }
        }
    }

    private string PathFor(Guid sessionId, Guid artifactId) =>
        Path.Combine(_root, sessionId.ToString("N"), artifactId.ToString("N"));
}
