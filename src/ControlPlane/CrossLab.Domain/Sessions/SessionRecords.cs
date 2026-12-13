namespace CrossLab.Domain.Sessions;

/// <summary>Append-only history entry of a session.</summary>
public sealed class SessionEvent
{
    public const int MaxMessageLength = 1024;

    private SessionEvent()
    {
        Type = string.Empty;
        Message = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    public DateTimeOffset At { get; private set; }

    public string Type { get; private set; }

    public string Message { get; private set; }

    public static SessionEvent Create(Guid sessionId, string type, string message, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new SessionEvent
        {
            Id = Guid.CreateVersion7(now),
            SessionId = sessionId,
            At = now,
            Type = type,
            Message = message.Length <= MaxMessageLength ? message : message[..MaxMessageLength],
        };
    }
}

public enum ArtifactKind
{
    Screenshot,
    BrowserLog,
    ContainerLog,
    Metadata,
}

/// <summary>Metadata of a stored evidence file. The bytes live in the artifact store.</summary>
public sealed class SessionArtifact
{
    private SessionArtifact()
    {
        FileName = string.Empty;
        ContentType = string.Empty;
        Sha256 = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    public ArtifactKind Kind { get; private set; }

    public string FileName { get; private set; }

    public string ContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public string Sha256 { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static SessionArtifact Create(
        Guid id, Guid sessionId, ArtifactKind kind, string fileName, string contentType, long sizeBytes, string sha256, DateTimeOffset now) =>
        new()
        {
            Id = id,
            SessionId = sessionId,
            Kind = kind,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Sha256 = sha256,
            CreatedAt = now,
        };
}
