namespace CrossLab.Application.Abstractions;

/// <summary>Stores evidence bytes. A local directory today; an S3-compatible store can implement this later.</summary>
public interface IArtifactStore
{
    Task WriteAsync(Guid sessionId, Guid artifactId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <returns>Null if the file no longer exists.</returns>
    Stream? OpenRead(Guid sessionId, Guid artifactId);

    void Delete(Guid sessionId, Guid artifactId);
}

public sealed record GatewayTarget(Uri GatewayUrl, Guid SessionId, string RuntimeSecret);

/// <summary>The control plane's view of a node's session gateway. All calls are best effort.</summary>
public interface INodeGateway
{
    Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);

    /// <returns>Browser console entries as JSON, or null if the browser does not expose them.</returns>
    Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken);
}
