using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <summary>Writes evidence to the store and records its metadata. Callers save the unit of work.</summary>
public sealed class ArtifactService(
    ISessionRepository sessions,
    IArtifactStore store,
    IOptions<ArtifactOptions> options,
    TimeProvider clock)
{
    /// <returns>Null if the content is empty or larger than the limit.</returns>
    public async Task<SessionArtifact?> AddAsync(
        Guid sessionId, ArtifactKind kind, ReadOnlyMemory<byte> content, CancellationToken cancellationToken, string? fileNameOverride = null)
    {
        var limit = kind is ArtifactKind.Video or ArtifactKind.PlaywrightTrace
            ? options.Value.MaxVideoSizeBytes
            : options.Value.MaxSizeBytes;
        if (content.IsEmpty || content.Length > limit)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var (defaultName, type) = kind switch
        {
            ArtifactKind.Screenshot => ($"screenshot-{now:yyyyMMdd-HHmmss}.png", "image/png"),
            ArtifactKind.BrowserLog => ("browser-console.json", "application/json"),
            ArtifactKind.ContainerLog => ("container.log", "text/plain"),
            ArtifactKind.Logcat => ("logcat.txt", "text/plain"),
            ArtifactKind.Video => ("session.mp4", "video/mp4"),
            ArtifactKind.PlaywrightTrace => ($"trace-{now:yyyyMMdd-HHmmss}.zip", "application/zip"),
            _ => ("session.json", "application/json"),
        };

        var name = SanitizeFileName(fileNameOverride) ?? defaultName;
        await store.WriteAsync(sessionId, id, content, cancellationToken).ConfigureAwait(false);
        var artifact = SessionArtifact.Create(
            id, sessionId, kind, name, type, content.Length, Convert.ToHexStringLower(SHA256.HashData(content.Span)), now);
        sessions.AddArtifact(artifact);
        return artifact;
    }

    private static string? SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var safe = Path.GetFileName(fileName.Trim());
        return safe.Length is > 0 and <= 128 && safe is not ("." or "..") ? safe : null;
    }

    public async Task<IReadOnlyList<ArtifactDto>> ListAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var artifacts = await sessions.ListArtifactsAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return artifacts.Select(ToDto).ToList();
    }

    public async Task<(SessionArtifact Artifact, Stream Content)?> OpenAsync(Guid sessionId, Guid artifactId, CancellationToken cancellationToken)
    {
        var artifact = await sessions.FindArtifactAsync(sessionId, artifactId, cancellationToken).ConfigureAwait(false);
        if (artifact is null || store.OpenRead(sessionId, artifactId) is not { } stream)
        {
            return null;
        }

        return (artifact, stream);
    }

    public async Task<int> ApplyRetentionAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddDays(-options.Value.RetentionDays);
        var old = await sessions.ListArtifactsOlderThanAsync(cutoff, cancellationToken).ConfigureAwait(false);
        foreach (var artifact in old)
        {
            store.Delete(artifact.SessionId, artifact.Id);
            sessions.RemoveArtifact(artifact);
        }

        if (old.Count > 0)
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return old.Count;
    }

    public static ArtifactDto ToDto(SessionArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return new ArtifactDto(
            artifact.Id, artifact.Kind.ToString(), artifact.FileName, artifact.ContentType,
            artifact.SizeBytes, artifact.Sha256, artifact.CreatedAt);
    }
}
