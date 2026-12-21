using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

public sealed record CreateTestRunResult(TestRunDto? Run, Dictionary<string, string[]>? Errors);

/// <summary>Groups browser sessions into historical test runs for CI and QA reporting.</summary>
public sealed class TestRunService(
    ISessionRepository sessions, INodeRepository nodes, ProjectService projects, AccessContext access, TimeProvider clock)
{
    public async Task<CreateTestRunResult> CreateAsync(CreateTestRunRequest? request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null || string.IsNullOrWhiteSpace(request.Name))
        {
            errors["name"] = ["Test run name is required."];
            return new CreateTestRunResult(null, errors);
        }

        if (request.Name.Trim().Length > TestRun.MaxNameLength)
        {
            errors["name"] = [$"Test run name must be at most {TestRun.MaxNameLength} characters."];
            return new CreateTestRunResult(null, errors);
        }

        var project = await projects.ResolveAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
        if (project.Error is { } error)
        {
            errors[error.Field!] = [error.Message];
            return new CreateTestRunResult(null, errors);
        }

        var run = TestRun.Create(request.Name, request.Branch, request.CommitSha, request.ExternalId, request.Tags, clock.GetUtcNow())
            .OwnedBy(access.RequiredOrganizationId, project.Value!.Id, access.UserId);
        sessions.AddTestRun(run);
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CreateTestRunResult(ToDto(run, []), null);
    }

    public async Task<IReadOnlyList<TestRunDto>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var capped = Math.Clamp(limit <= 0 ? 50 : limit, 1, 200);
        var runs = await sessions.ListTestRunsAsync(capped, cancellationToken).ConfigureAwait(false);
        if (runs.Count == 0)
        {
            return [];
        }

        var ids = runs.Select(r => r.Id).ToList();
        var grouped = (await sessions.ListSessionsForRunsAsync(ids, cancellationToken).ConfigureAwait(false))
            .Where(s => s.TestRunId is not null)
            .GroupBy(s => s.TestRunId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        return runs
            .Select(r => ToDto(r, grouped.GetValueOrDefault(r.Id) ?? []))
            .ToList();
    }

    public async Task<TestRunDetailDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var run = await sessions.FindTestRunAsync(id, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return null;
        }

        var runSessions = await sessions.ListSessionsForRunAsync(id, cancellationToken).ConfigureAwait(false);
        var names = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(n => n.Id, n => n.Name);
        var sessionDtos = runSessions.Select(s => s.ToDto(s.NodeId is { } nodeId ? names.GetValueOrDefault(nodeId, "shared node") : null)).ToList();
        return new TestRunDetailDto(ToDto(run, runSessions), sessionDtos);
    }

    public async Task<TestRunDto?> CompleteAsync(Guid id, CompleteTestRunRequest? request, CancellationToken cancellationToken)
    {
        var run = await sessions.FindTestRunAsync(id, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return null;
        }

        var runSessions = await sessions.ListSessionsForRunAsync(id, cancellationToken).ConfigureAwait(false);
        var status = ParseStatus(request?.Status, runSessions);
        if (run.Complete(status, request?.Summary, clock.GetUtcNow()))
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return ToDto(run, runSessions);
    }

    private static TestRunStatus ParseStatus(string? raw, IReadOnlyList<BrowserSession> runSessions)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && Enum.TryParse<TestRunStatus>(raw, ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed)
            && parsed != TestRunStatus.Running)
        {
            return parsed;
        }

        var hasFailure = runSessions.Any(s => s.State is SessionState.AllocationFailed
            or SessionState.StartupFailed or SessionState.ExecutionFailed or SessionState.TimedOut);
        return hasFailure ? TestRunStatus.Failed : TestRunStatus.Completed;
    }

    private static TestRunDto ToDto(TestRun run, IReadOnlyList<BrowserSession> runSessions)
    {
        var completed = runSessions.Count(s => s.State == SessionState.Completed);
        var failed = runSessions.Count(s => s.State is SessionState.AllocationFailed
            or SessionState.StartupFailed or SessionState.ExecutionFailed or SessionState.TimedOut or SessionState.Cancelled);
        var active = runSessions.Count(s => !s.IsTerminal);

        return new TestRunDto(
            run.Id,
            run.Name,
            run.Branch,
            run.CommitSha,
            run.ExternalId,
            run.Tags,
            run.Status.ToString(),
            run.Summary,
            run.StartedAt,
            run.EndedAt,
            runSessions.Count,
            completed,
            failed,
            active,
            run.ProjectId);
    }
}
