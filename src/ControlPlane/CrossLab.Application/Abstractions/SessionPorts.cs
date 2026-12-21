using CrossLab.Contracts.Sessions;

namespace CrossLab.Application.Abstractions;

/// <summary>Stores evidence bytes. A local directory today; an S3-compatible store can implement this later.</summary>
public interface IArtifactStore
{
    /// <summary>Copies the content without holding it in memory. Nothing remains if it fails.</summary>
    /// <returns>Null if the content is empty or larger than <paramref name="maxBytes"/>.</returns>
    Task<StoredArtifact?> WriteAsync(Guid sessionId, Guid artifactId, Stream content, long maxBytes, CancellationToken cancellationToken);

    /// <returns>Null if the file no longer exists.</returns>
    /// <exception cref="ArtifactUnreadableException">The file is damaged, or its key is not configured.</exception>
    Stream? OpenRead(Guid sessionId, Guid artifactId);

    void Delete(Guid sessionId, Guid artifactId);
}

/// <param name="SizeBytes">Size of the content, not of the encrypted file.</param>
/// <param name="Sha256">Lower-case hash of the content, not of the encrypted file.</param>
public sealed record StoredArtifact(long SizeBytes, string Sha256);

public sealed class ArtifactUnreadableException : IOException
{
    public ArtifactUnreadableException()
    {
    }

    public ArtifactUnreadableException(string message)
        : base(message)
    {
    }

    public ArtifactUnreadableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <param name="Pins">Fingerprints of the only certificates to accept. Empty means ordinary certificate validation.</param>
public sealed record GatewayTarget(Uri GatewayUrl, Guid SessionId, string RuntimeSecret, IReadOnlyList<string> Pins);

public sealed record DownloadedFile(string Name, byte[] Content);

/// <summary>The control plane's view of a node's session gateway. All calls are best effort.</summary>
public interface INodeGateway
{
    Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);

    /// <returns>Browser console entries as JSON, or null if the browser does not expose them.</returns>
    Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);

    /// <returns>Raw Chromium performance entries. They hold credentials and must be redacted before they are kept.</returns>
    Task<byte[]?> GetPerformanceLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);

    /// <summary>Files the tested page downloaded, if the test asked the grid to keep them (<c>se:downloadsEnabled</c>).</summary>
    Task<IReadOnlyList<DownloadedFile>> GetDownloadsAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);

    /// <param name="profile">Null restores the real connection.</param>
    /// <returns><c>false</c> if the browser does not support it.</returns>
    Task<bool> SetNetworkProfileAsync(
        GatewayTarget target, string webDriverSessionId, NetworkProfile? profile, CancellationToken cancellationToken);
}
