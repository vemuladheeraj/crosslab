using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Cli;

/// <summary>Running a person's own tests against a session. The same in every CI system.</summary>
internal sealed partial class CliApp
{
    /// <summary>Opens a run and a session, runs the command, then collects evidence and results and closes the run.</summary>
    private async Task ExecAsync(CancellationToken ct)
    {
        var command = _args.Rest;
        if (command.Count == 0)
        {
            throw new CliException("Give the command after '--', for example: crosslab exec chrome --results junit.xml -- npm test", 2);
        }

        var (hasSession, request) = _args.Words.Count - command.Count > 1 || _args.Option("template") is not null ? (true, SessionRequest(hasEnvironment: _args.Words.Count - command.Count > 1, wordIndex: 1)) : (false, null);
        var reports = _args.Options("results");
        var (format, evidence) = (_args.Option("format"), _args.Option("evidence"));
        var waitSeconds = _args.Number("wait-timeout") ?? 600;
        var existingRun = _args.Option("run") is { } given ? Guid(given, "run ID") : (Guid?)null;
        var newRun = new CreateTestRunRequest(
            _args.Option("run-name") ?? FirstVariable("GITHUB_WORKFLOW", "CI_JOB_NAME", "BUILD_DEFINITIONNAME", "JOB_NAME") ?? string.Join(' ', command.Take(3)),
            _args.Option("branch") ?? CiBranch(), _args.Option("commit") ?? CiCommit(), CiBuild(), ProjectId: CurrentProject());
        using var client = Connect();
        var runId = existingRun ?? (await client.PostAsync<TestRunDto>(ApiRoutes.Runs, newRun, ct).ConfigureAwait(false)).Id;
        Note($"Run {runId}");
        CreateSessionResponse? session = null;
        var started = DateTime.UtcNow.AddSeconds(-2); // File times can be coarse.
        var exitCode = 1;
        string? status = "Aborted";
        try
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["CROSSLAB_RUN"] = runId.ToString() };
            if (hasSession)
            {
                session = await client.PostAsync<CreateSessionResponse>(ApiRoutes.Sessions, request! with { TestRunId = runId }, ct).ConfigureAwait(false);
                Hide(session.AccessToken);
                Hide(session.WebDriverUrl);
                variables["CROSSLAB_SESSION"] = session.Session.Id.ToString();
                variables["CROSSLAB_WEBDRIVER_URL"] = variables["SELENIUM_REMOTE_URL"] = session.WebDriverUrl;
                if (session.PlaywrightUrl is { } playwright)
                {
                    variables["CROSSLAB_PLAYWRIGHT_URL"] = playwright;
                    variables["CROSSLAB_PLAYWRIGHT_TOKEN"] = session.AccessToken;
                }

                Note($"Session {session.Session.Id} is starting...");
                await WaitAsync(client, session.Session.Id, waitSeconds, ct).ConfigureAwait(false);
            }

            exitCode = await environment.Machine.RunHereAsync(command[0], [.. command.Skip(1)], variables, ct).ConfigureAwait(false);
            if (exitCode == -1)
            {
                throw new CliException($"The program '{command[0]}' was not found.", 2);
            }

            // Without a failure here, the server decides from the sessions and the imported results.
            status = exitCode == 0 ? null : "Failed";
        }
        catch (CliException)
        {
            status = "Failed";
            throw;
        }
        finally
        {
            // Also after Ctrl+C or a cancelled job, but not for ever.
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await CloseAsync(client, runId, existingRun is null, session?.Session.Id, evidence, reports, format, started, status, limit.Token).ConfigureAwait(false);
        }

        _exitCode = exitCode;
    }

    /// <summary>Does as much as it can: a failure here must not hide what happened to the tests.</summary>
    private async Task CloseAsync(
        CrossLabClient client, Guid runId, bool complete, Guid? sessionId, string? evidence, IReadOnlyList<string> reports, string? format,
        DateTime started, string? status, CancellationToken ct)
    {
        if (sessionId is { } id)
        {
            await TryAsync("stop the session", async () =>
            {
                await client.PostAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}/stop", null, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);
            await TryAsync("collect the evidence", async () =>
            {
                var session = await client.GetAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}", ct).ConfigureAwait(false);
                for (var attempt = 0; attempt < 45 && (session.EndedAt is null || session.CleanupState == "Pending"); attempt++)
                {
                    await Task.Delay(environment.Pause, ct).ConfigureAwait(false);
                    session = await client.GetAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}", ct).ConfigureAwait(false);
                }

                if (evidence is not null)
                {
                    Directory.CreateDirectory(evidence);
                    foreach (var artifact in await client.GetAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{id}/artifacts", ct).ConfigureAwait(false))
                    {
                        var file = Path.Combine(evidence, $"{artifact.Id.ToString()[..8]}-{SafeFileName(artifact.FileName)}");
                        Note($"{file}  {Size(await client.DownloadAsync($"{ApiRoutes.Sessions}/{id}/artifacts/{artifact.Id}", file, ct).ConfigureAwait(false))}");
                    }
                }
            }).ConfigureAwait(false);
        }

        foreach (var pattern in reports)
        {
            var files = FindReports(pattern).Where(f => File.GetLastWriteTimeUtc(f) >= started).ToList();
            if (files.Count == 0)
            {
                Note($"The command wrote no report that matches {pattern}.");
            }

            foreach (var file in files)
            {
                await TryAsync($"import {file}", async () =>
                {
                    var query = new List<string>();
                    AddQuery(query, "fileName", Path.GetFileName(file));
                    AddQuery(query, "format", format);
                    var result = await client.UploadAsync<ImportResultsResponse>($"{ApiRoutes.Runs}/{runId}/results?{string.Join('&', query)}", file, ct).ConfigureAwait(false);
                    Note($"{file}: {Counts(result.Report.Counts)}");
                }).ConfigureAwait(false);
            }
        }

        if (complete)
        {
            await TryAsync("close the run", async () =>
            {
                var run = await client.PostAsync<TestRunDto>($"{ApiRoutes.Runs}/{runId}/complete", new CompleteTestRunRequest(status, null), ct).ConfigureAwait(false);
                Note($"Run {runId} is {run.Status.ToLowerInvariant()}.");
            }).ConfigureAwait(false);
        }
    }

    private async Task TryAsync(string what, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CliException or HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            environment.Error.WriteLine($"crosslab: could not {what}: {ex.Message}");
        }
    }

    /// <summary>A file, or a pattern in its last part such as results/*.xml or results/**/*.trx.</summary>
    internal static IEnumerable<string> FindReports(string pattern)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return File.Exists(pattern) ? [pattern] : [];
        }

        var normalized = pattern.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var folder = slash >= 0 ? normalized[..slash] : ".";
        var name = normalized[(slash + 1)..];
        var recursive = folder.EndsWith("**", StringComparison.Ordinal);
        folder = recursive ? folder[..^2].TrimEnd('/') : folder;
        folder = folder.Length == 0 ? (normalized.StartsWith('/') ? "/" : ".") : folder;
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, name, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal)
            : [];
    }

    /// <summary>Tells the CI system to blank a secret in its log, should a test print it.</summary>
    private void Hide(string secret)
    {
        if (environment.Variable("GITHUB_ACTIONS") == "true")
        {
            Out.WriteLine($"::add-mask::{secret}");
        }
        else if (environment.Variable("TF_BUILD") is not null)
        {
            Out.WriteLine($"##vso[task.setsecret]{secret}");
        }
    }

    private string? FirstVariable(params string[] names) => names.Select(environment.Variable).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    private string? CiBranch() => FirstVariable("GITHUB_HEAD_REF", "GITHUB_REF_NAME", "CI_COMMIT_REF_NAME", "SYSTEM_PULLREQUEST_SOURCEBRANCH", "BUILD_SOURCEBRANCHNAME", "CHANGE_BRANCH", "BRANCH_NAME");

    private string? CiCommit() => FirstVariable("GITHUB_SHA", "CI_COMMIT_SHA", "BUILD_SOURCEVERSION", "GIT_COMMIT");

    private string? CiBuild() => FirstVariable("GITHUB_RUN_ID", "CI_PIPELINE_ID", "BUILD_BUILDID", "BUILD_TAG");
}
