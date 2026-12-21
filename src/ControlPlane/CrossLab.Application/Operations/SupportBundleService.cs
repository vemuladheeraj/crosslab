using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Operations;

/// <summary>
/// Collects what somebody needs to help with a problem into a zip file. Built from an explicit list of fields:
/// configuration is never dumped, and names of tests, people and tags stay out.
/// </summary>
public sealed partial class SupportBundleService(
    DiagnosticsService diagnostics, SessionService sessions, NodeAdminService nodes, AuditTrail audit, AccessContext access,
    Abstractions.IUserRepository unitOfWork, IOptions<SessionOptions> sessionOptions, IOptions<ArtifactOptions> artifactOptions,
    IOptions<NodeOptions> nodeOptions, IOptions<AuthOptions> authOptions, TimeProvider clock)
{
    private const int MaxSessions = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<byte[]> CreateAsync(CancellationToken cancellationToken)
    {
        var files = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["about.json"] = new
            {
                Product = "CrossLab",
                Version = ProductVersion.Text,
                CreatedAt = clock.GetUtcNow(),
                Note = "Contains no passwords, tokens, keys, addresses, evidence or names of tests and people. Read it before you share it.",
            },
            ["diagnostics.json"] = await diagnostics.CheckAsync(cancellationToken).ConfigureAwait(false),
            ["environments.json"] = await sessions.ListEnvironmentsAsync(cancellationToken).ConfigureAwait(false),
            ["nodes.json"] = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).Select(n => new
            {
                n.Id,
                n.Name,
                n.Status,
                n.OperatingSystem,
                n.Architecture,
                n.AgentVersion,
                n.CpuCount,
                n.MemoryMb,
                n.MemoryUsedMb,
                n.CpuPercent,
                n.DiskFreeMb,
                n.ActiveSessions,
                n.ReservedCpu,
                n.ReservedMemoryMb,
                n.MaxSessions,
                n.Transport,
                n.LastHeartbeatAt,
                n.Capabilities,
            }),
            ["failed-sessions.json"] = await FailedSessionsAsync(cancellationToken).ConfigureAwait(false),
        };
        if (access.IsPlatformAdmin)
        {
            files["configuration.json"] = Configuration();
        }

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                await using var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await JsonSerializer.SerializeAsync(stream, content, Json, cancellationToken).ConfigureAwait(false);
            }
        }

        audit.Record("support.bundle", "organization", access.OrganizationId);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private async Task<List<object>> FailedSessionsAsync(CancellationToken cancellationToken)
    {
        var recent = await sessions.ListFilteredAsync(new SessionQuery(Limit: 500), cancellationToken).ConfigureAwait(false);
        List<object> failed = [];
        foreach (var s in recent.Where(s => Enum.TryParse<SessionState>(s.State, out var state) && FleetService.IsFailure(state)).Take(MaxSessions))
        {
            var events = await sessions.ListEventsAsync(s.Id, cancellationToken).ConfigureAwait(false) ?? [];
            failed.Add(new
            {
                s.Id,
                s.EnvironmentId,
                s.Engine,
                s.State,
                s.NodeId,
                s.Cpu,
                s.MemoryMb,
                s.CreatedAt,
                s.ReadyAt,
                s.EndedAt,
                s.CleanupState,
                FailureReason = Redact(s.FailureReason),
                s.Configuration,
                Events = events.Select(e => new { e.At, e.Type, Message = Redact(e.Message) }),
            });
        }

        return failed;
    }

    /// <summary>Chosen settings that affect behaviour. Everything not listed here, including every secret, is left out.</summary>
    private object Configuration() => new
    {
        Sessions = new
        {
            PublicUrlScheme = sessionOptions.Value.PublicUrl.Scheme,
            sessionOptions.Value.DefaultTimeoutMinutes,
            sessionOptions.Value.MaxTimeoutMinutes,
            sessionOptions.Value.QueueTimeoutSeconds,
            sessionOptions.Value.StartupTimeoutSeconds,
            sessionOptions.Value.MaxActiveSessions,
            sessionOptions.Value.MaxQueuedSessions,
            sessionOptions.Value.WarmIdleMinutes,
        },
        Artifacts = new
        {
            Encrypted = artifactOptions.Value.EncryptionKey.Length > 0,
            artifactOptions.Value.RetentionDays,
            artifactOptions.Value.MaxSizeBytes,
            artifactOptions.Value.MaxVideoSizeBytes,
        },
        Nodes = new
        {
            nodeOptions.Value.HeartbeatIntervalSeconds,
            nodeOptions.Value.OfflineAfterSeconds,
            nodeOptions.Value.RequireTls,
            HasRegistrationToken = nodeOptions.Value.RegistrationToken.Length > 0,
        },
        Auth = new { Registration = authOptions.Value.Registration.ToString(), authOptions.Value.AccessTokenMinutes, authOptions.Value.RefreshTokenDays },
    };

    /// <summary>Failure texts come from Docker, browsers and Appium, and can hold addresses, paths and credentials.</summary>
    internal static string? Redact(string? text) => text is null ? null
        : UserPath().Replace(Credential().Replace(Address().Replace(text, "<address>"), "<secret>"), "$1<user>");

    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{1,12}://\S+|\b\d{1,3}(\.\d{1,3}){3}(:\d+)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"clk_[A-Za-z0-9_\-]+|\b[A-Za-z0-9+/_\-]{32,}={0,2}(?![A-Za-z0-9])|(?<=(password|token|secret|key)\s*[=:]\s*)\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Credential();

    [GeneratedRegex(@"((?:[A-Za-z]:\\Users\\|/home/|/Users/))[^\\/\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserPath();
}
