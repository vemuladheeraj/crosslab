using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Client;

/// <summary>Screenshots, videos, logs and other files of sessions.</summary>
public sealed class ArtifactsClient
{
    private readonly Transport _transport;

    internal ArtifactsClient(Transport transport) => _transport = transport;

    private static string Path(Guid sessionId) => $"{ApiRoutes.Sessions}/{sessionId}/artifacts";

    public Task<IReadOnlyList<ArtifactDto>> ListAsync(Guid sessionId, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<ArtifactDto>>(Path(sessionId), cancellationToken);

    /// <summary>The newest evidence across sessions.</summary>
    /// <param name="kind">For example <c>Video</c> or <c>Screenshot</c>; null for all.</param>
    /// <param name="projectId">Null for every project the credential may see.</param>
    /// <param name="before">Pass the last <c>createdAt</c> for the next page.</param>
    /// <param name="limit">At most this many.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<IReadOnlyList<ArtifactListItemDto>> ListRecentAsync(
        string? kind = null, Guid? projectId = null, DateTimeOffset? before = null, int limit = 50, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<ArtifactListItemDto>>(
            Query.With(ApiRoutes.Artifacts, ("kind", kind), ("projectId", projectId), ("before", before), ("limit", limit)), cancellationToken);

    /// <summary>Copies a file to <paramref name="destination"/> without holding it in memory.</summary>
    public async Task DownloadAsync(Guid sessionId, Guid artifactId, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var response = await _transport.DownloadAsync($"{Path(sessionId)}/{artifactId}", cancellationToken).ConfigureAwait(false);
        try
        {
            await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new CrossLabConnectionException("The download was interrupted.", ex);
        }
    }

    /// <summary>Adds a file to a session's evidence, for example a Playwright trace.</summary>
    public async Task<ArtifactDto> UploadAsync(
        Guid sessionId, string kind, string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var body = Binary(content);
        return await _transport.UploadAsync<ArtifactDto>(
            Query.With(Path(sessionId), ("kind", kind), ("fileName", fileName)), body, cancellationToken).ConfigureAwait(false);
    }

    internal static StreamContent Binary(Stream content) =>
        new(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } };
}

/// <summary>Test runs: they group the sessions and results of one execution of a test suite.</summary>
public sealed class RunsClient
{
    private const int PageSize = 200;
    private readonly Transport _transport;

    internal RunsClient(Transport transport) => _transport = transport;

    /// <summary>The newest runs, at most <see cref="TestRunQuery.Limit"/>.</summary>
    public Task<IReadOnlyList<TestRunDto>> ListAsync(TestRunQuery? query = null, CancellationToken cancellationToken = default)
    {
        var q = query ?? new TestRunQuery();
        return _transport.GetAsync<IReadOnlyList<TestRunDto>>(
            Query.With(ApiRoutes.Runs, ("status", q.Status), ("branch", q.Branch), ("search", q.Search), ("projectId", q.ProjectId),
                ("before", q.Before), ("limit", q.Limit)),
            cancellationToken);
    }

    /// <summary>All runs that match, newest first, fetched page by page as you read.</summary>
    public async IAsyncEnumerable<TestRunDto> ListAllAsync(
        TestRunQuery? query = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var next = (query ?? new TestRunQuery()) with { Limit = PageSize };
        while (true)
        {
            var page = await ListAsync(next, cancellationToken).ConfigureAwait(false);
            foreach (var run in page)
            {
                yield return run;
            }

            if (page.Count < PageSize)
            {
                yield break;
            }

            next = next with { Before = page[^1].StartedAt };
        }
    }

    /// <summary>A run with its sessions and imported reports.</summary>
    public Task<TestRunDetailDto> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<TestRunDetailDto>($"{ApiRoutes.Runs}/{id}", cancellationToken);

    /// <summary>Starts a run. Pass its id as <see cref="CreateSessionRequest.TestRunId"/> of the sessions that belong to it.</summary>
    public Task<TestRunDto> CreateAsync(CreateTestRunRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<TestRunDto>(HttpMethod.Post, ApiRoutes.Runs, request, cancellationToken);

    /// <param name="id">The run.</param>
    /// <param name="status"><c>Completed</c>, <c>Failed</c> or <c>Aborted</c>. Null decides by the imported results and the sessions.</param>
    /// <param name="summary">A sentence shown with the run.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<TestRunDto> CompleteAsync(Guid id, string? status = null, string? summary = null, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<TestRunDto>(
            HttpMethod.Post, $"{ApiRoutes.Runs}/{id}/complete", new CompleteTestRunRequest(status, summary), cancellationToken);

    /// <summary>Imports a report file of the tests. Importing the same file again adds nothing.</summary>
    /// <param name="id">The run.</param>
    /// <param name="report">JUnit XML, NUnit 3 XML, TRX or Playwright JSON.</param>
    /// <param name="fileName">Shown with the report.</param>
    /// <param name="format">One of <see cref="TestReportFormats"/>; null recognizes it.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    public async Task<ImportResultsResponse> ImportResultsAsync(
        Guid id, Stream report, string? fileName = null, string? format = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var body = ArtifactsClient.Binary(report);
        return await _transport.UploadAsync<ImportResultsResponse>(
            Query.With($"{ApiRoutes.Runs}/{id}/results", ("format", format), ("fileName", fileName)), body, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Imported results, failures first.</summary>
    public Task<TestResultPageDto> ListResultsAsync(
        Guid id, string? outcome = null, string? category = null, string? search = null, int offset = 0, int limit = 100,
        CancellationToken cancellationToken = default) =>
        _transport.GetAsync<TestResultPageDto>(
            Query.With($"{ApiRoutes.Runs}/{id}/results", ("outcome", outcome), ("category", category), ("search", search),
                ("offset", offset), ("limit", limit)),
            cancellationToken);

    /// <summary>What changed since an earlier run. Both need imported results.</summary>
    public Task<TestRunComparisonDto> CompareAsync(Guid baseId, Guid headId, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<TestRunComparisonDto>($"{ApiRoutes.Runs}/{headId}/compare/{baseId}", cancellationToken);
}
