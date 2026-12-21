using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CrossLab.Api.Access;
using CrossLab.Api.Hosting;
using CrossLab.Application.Nodes;
using CrossLab.Application.Operations;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;

namespace CrossLab.Api.Endpoints;

/// <summary>
/// Installation-wide numbers in the Prometheus text format, for monitoring systems. Off unless
/// <c>Metrics:Token</c> is set; scrapers then send it as a bearer token. The numbers cover every organization
/// but name no organization, person, session or test.
/// </summary>
internal static class MetricsEndpoints
{
    public static IEndpointRouteBuilder MapMetricsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/metrics", WriteAsync).ExcludeFromDescription().Allow(AccessKind.OwnSecret)
            .RequireRateLimiting(RateLimits.Credentials);
        return app;
    }

    private static async Task<IResult> WriteAsync(
        HttpContext http, IConfiguration configuration, FleetService fleet, NodeAdminService nodes, CancellationToken ct)
    {
        var token = configuration["Metrics:Token"];
        if (string.IsNullOrWhiteSpace(token))
        {
            return TypedResults.NotFound();
        }

        if (!Matches(AccessMiddleware.ReadBearer(http), token))
        {
            http.Response.Headers.WWWAuthenticate = "Bearer realm=\"CrossLab metrics\"";
            return TypedResults.Unauthorized();
        }

        var text = Format(await fleet.GetOverviewAsync(ct), await nodes.ListAsync(ct));
        return TypedResults.Text(text, "text/plain; version=0.0.4; charset=utf-8");
    }

    internal static bool Matches(string? presented, string expected) =>
        presented is not null
        && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(presented)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    internal static string Format(OverviewDto overview, IReadOnlyList<NodeDto> nodes)
    {
        var text = new StringBuilder();
        void Metric(string name, string type, string help, params (string Labels, double? Value)[] samples)
        {
            text.Append("# HELP crosslab_").Append(name).Append(' ').Append(help).Append('\n');
            text.Append("# TYPE crosslab_").Append(name).Append(' ').Append(type).Append('\n');
            foreach (var (labels, value) in samples.Where(s => s.Value is not null))
            {
                text.Append("crosslab_").Append(name).Append(labels).Append(' ')
                    .Append(value!.Value.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        Metric("sessions", "gauge", "Open sessions by phase.",
            ("{phase=\"running\"}", overview.RunningSessions),
            ("{phase=\"starting\"}", overview.StartingSessions),
            ("{phase=\"queued\"}", overview.QueuedSessions));
        Metric("queue_depth", "gauge", "Sessions waiting for a node.", (string.Empty, overview.QueuedSessions));
        Metric("sessions_finished_24h", "gauge", "Sessions that ended in the last 24 hours.", (string.Empty, overview.FinishedLast24Hours));
        Metric("sessions_failed_24h", "gauge", "Sessions that failed or timed out in the last 24 hours.", (string.Empty, overview.FailedLast24Hours));
        Metric("session_failure_ratio_24h", "gauge", "Failed share of sessions that ended in the last 24 hours.",
            (string.Empty, overview.FinishedLast24Hours == 0 ? 0 : (double)overview.FailedLast24Hours / overview.FinishedLast24Hours));
        Metric("session_startup_seconds_median", "gauge", "Median time from request to ready, last 24 hours.", (string.Empty, overview.MedianStartupSeconds));
        Metric("nodes", "gauge", "Execution nodes.", ("{status=\"online\"}", overview.OnlineNodes), ("{status=\"total\"}", overview.TotalNodes));
        Metric("devices", "gauge", "Android emulator images.", ("{state=\"available\"}", overview.DevicesAvailable), ("{state=\"total\"}", overview.DevicesTotal));
        Metric("test_runs_running", "gauge", "Test runs in progress.", (string.Empty, overview.RunningTestRuns));

        var live = nodes.Where(n => n.Status != "Revoked").ToList();
        string Node(NodeDto n) => $"{{node=\"{Escape(n.Name)}\",os=\"{Escape(n.OperatingSystem)}\"}}";
        Metric("node_up", "gauge", "1 if the node is online.", live.Select(n => (Node(n), (double?)(n.Status == "Online" ? 1 : 0))).ToArray());
        Metric("node_heartbeat_age_seconds", "gauge", "Seconds since the node's last heartbeat.",
            live.Select(n => (Node(n), (double?)Math.Max(0, (DateTimeOffset.UtcNow - n.LastHeartbeatAt).TotalSeconds))).ToArray());
        Metric("node_active_sessions", "gauge", "Sessions on the node.", live.Select(n => (Node(n), (double?)n.ActiveSessions)).ToArray());
        Metric("node_cpu_percent", "gauge", "Host CPU use reported by the node.", live.Select(n => (Node(n), n.CpuPercent)).ToArray());
        Metric("node_cpu_reserved", "gauge", "CPUs reserved by sessions.", live.Select(n => (Node(n), (double?)n.ReservedCpu)).ToArray());
        Metric("node_cpu_count", "gauge", "CPUs on the node.", live.Select(n => (Node(n), (double?)n.CpuCount)).ToArray());
        Metric("node_memory_used_mb", "gauge", "Host memory in use reported by the node.", live.Select(n => (Node(n), (double?)n.MemoryUsedMb)).ToArray());
        Metric("node_memory_mb", "gauge", "Memory on the node.", live.Select(n => (Node(n), (double?)n.MemoryMb)).ToArray());
        Metric("node_disk_free_mb", "gauge", "Free disk space reported by the node.", live.Select(n => (Node(n), (double?)n.DiskFreeMb)).ToArray());
        return text.ToString();
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
