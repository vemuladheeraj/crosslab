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
    public int MaxBytesFor(ArtifactKind kind) =>
        kind is ArtifactKind.Video or ArtifactKind.PlaywrightTrace ? options.Value.MaxVideoSizeBytes : options.Value.MaxSizeBytes;

    /// <returns>Null if the content is empty or larger than the limit.</returns>
    public async Task<SessionArtifact?> AddAsync(
        Guid sessionId, ArtifactKind kind, byte[] content, CancellationToken cancellationToken, string? fileNameOverride = null)
    {
        using var stream = new MemoryStream(content, writable: false);
        return await AddAsync(sessionId, kind, stream, cancellationToken, fileNameOverride).ConfigureAwait(false);
    }

    /// <returns>Null if the content is empty or larger than the limit.</returns>
    public async Task<SessionArtifact?> AddAsync(
        Guid sessionId, ArtifactKind kind, Stream content, CancellationToken cancellationToken, string? fileNameOverride = null)
    {
        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var (defaultName, type) = kind switch
        {
            ArtifactKind.Screenshot => ($"screenshot-{now:yyyyMMdd-HHmmss}.png", "image/png"),
            ArtifactKind.BrowserLog => ("browser-console.json", "application/json"),
            ArtifactKind.ContainerLog => ("container.log", "text/plain"),
            ArtifactKind.Logcat => ("logcat.txt", "text/plain"),
            ArtifactKind.Video => ("session.mp4", "video/mp4"),
            ArtifactKind.NetworkLog => ("network.json", "application/json"),
            ArtifactKind.UiHierarchy => ($"ui-hierarchy-{now:yyyyMMdd-HHmmss}.xml", "application/xml"),
            ArtifactKind.Download => ("download.bin", "application/octet-stream"),
            ArtifactKind.PlaywrightTrace => ($"trace-{now:yyyyMMdd-HHmmss}.zip", "application/zip"),
            _ => ("session.json", "application/json"),
        };

        var name = SanitizeFileName(fileNameOverride) ?? defaultName;
        if (await store.WriteAsync(sessionId, id, content, MaxBytesFor(kind), cancellationToken).ConfigureAwait(false) is not { } stored)
        {
            return null;
        }

        var artifact = SessionArtifact.Create(
            id, sessionId, kind, name, type, stored.SizeBytes, stored.Sha256, now);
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

    public async Task<IReadOnlyList<ArtifactListItemDto>> ListRecentAsync(
        string? kind, Guid? projectId, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        ArtifactKind? parsed = Enum.TryParse<ArtifactKind>(kind, ignoreCase: true, out var k) && Enum.IsDefined(k) ? k : null;
        var rows = await sessions.ListRecentArtifactsAsync(
            parsed, projectId, before, Math.Clamp(limit, 1, 200), cancellationToken).ConfigureAwait(false);
        return rows
            .Select(r => new ArtifactListItemDto(ToDto(r.Artifact), r.Session.Id, r.Session.EnvironmentId, r.Session.TestName, r.Session.ProjectId))
            .ToList();
    }

    /// <param name="organizationId">Null for every organization.</param>
    /// <param name="days">Null for the installation's default.</param>
    public async Task<int> ApplyRetentionAsync(Guid? organizationId, int? days, CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddDays(-(days ?? options.Value.RetentionDays));
        var old = await sessions.ListArtifactsOlderThanAsync(organizationId, cutoff, cancellationToken).ConfigureAwait(false);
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
