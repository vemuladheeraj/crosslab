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
    Video,
    PlaywrightTrace,
    Logcat,

    /// <summary>Redacted request and response metadata, never bodies.</summary>
    NetworkLog,

    UiHierarchy,

    /// <summary>A file the tested page downloaded.</summary>
    Download,
}

public enum TestRunStatus
{
    Running,
    Completed,
    Failed,
    Aborted,
}

/// <summary>Groups related browser sessions into a CI or QA test run.</summary>
public sealed class TestRun
{
    public const int MaxNameLength = 128;
    public const int MaxBranchLength = 128;
    public const int MaxCommitLength = 64;
    public const int MaxExternalIdLength = 128;
    public const int MaxSummaryLength = 1024;

    private TestRun()
    {
        Name = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; } = Identity.Organization.DefaultId;

    public Guid ProjectId { get; private set; } = Identity.Project.DefaultId;

    public Guid? OwnerUserId { get; private set; }

    public string Name { get; private set; }

    public string? Branch { get; private set; }

    public string? CommitSha { get; private set; }

    public string? ExternalId { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public TestRunStatus Status { get; private set; }

    public string? Summary { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Optimistic concurrency token.</summary>
    public int Version { get; private set; }

    public static TestRun Create(
        string name,
        string? branch,
        string? commitSha,
        string? externalId,
        IEnumerable<string>? tags,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new TestRun
        {
            Id = Guid.CreateVersion7(now),
            Name = Clip(name.Trim(), MaxNameLength),
            Branch = NormalizeOptional(branch, MaxBranchLength),
            CommitSha = NormalizeOptional(commitSha, MaxCommitLength),
            ExternalId = NormalizeOptional(externalId, MaxExternalIdLength),
            Tags = NormalizeTags(tags),
            Status = TestRunStatus.Running,
            StartedAt = now,
        };
    }

    public TestRun OwnedBy(Guid organizationId, Guid projectId, Guid? ownerUserId)
    {
        OrganizationId = organizationId;
        ProjectId = projectId;
        OwnerUserId = ownerUserId;
        return this;
    }

    public bool Complete(TestRunStatus status, string? summary, DateTimeOffset now)
    {
        if (Status != TestRunStatus.Running)
        {
            return false;
        }

        Status = status == TestRunStatus.Running ? TestRunStatus.Completed : status;
        Summary = NormalizeOptional(summary, MaxSummaryLength);
        EndedAt = now;
        Version++;
        return true;
    }

    public static List<string> NormalizeTags(IEnumerable<string>? tags) =>
        (tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant())
            .Select(t => t.Length <= 64 ? t : t[..64])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Take(20)
            .ToList();

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Clip(value.Trim(), maxLength);
    }

    private static string Clip(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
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
