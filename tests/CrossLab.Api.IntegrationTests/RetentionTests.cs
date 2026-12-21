using System.Net;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Domain.Sessions;
using CrossLab.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

/// <summary>What the hourly clean-up keeps and deletes, with its real queries.</summary>
public sealed class RetentionTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _owner;

    public RetentionTests() => _owner = _factory.CreateClient();

    public void Dispose()
    {
        _owner.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Evidence_that_an_organization_keeps_longer_keeps_its_session()
    {
        await _factory.AsSystemAsync<CrossLabDbContext, int>(async db =>
        {
            foreach (var organization in await db.Organizations.ToListAsync())
            {
                organization.Configure(null, 365, []);
            }

            return await db.SaveChangesAsync();
        });
        var withEvidence = await FinishedSessionAsync();
        var without = await FinishedSessionAsync();
        var evidence = await AddEvidenceAsync(withEvidence);

        // Longer ago than the 90 days that sessions are kept, but within the organization's 365 days.
        await AgeAsync(TimeSpan.FromDays(91));
        await ApplyAsync();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync($"{ApiRoutes.Sessions}/{withEvidence}"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync($"{ApiRoutes.Sessions}/{withEvidence}/artifacts/{evidence}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync($"{ApiRoutes.Sessions}/{without}"));

        // Once the evidence is past its own time, both go.
        await AgeAsync(TimeSpan.FromDays(366));
        await ApplyAsync();

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync($"{ApiRoutes.Sessions}/{withEvidence}"));
        Assert.Equal(0, await _factory.AsSystemAsync<CrossLabDbContext, int>(db => db.SessionArtifacts.CountAsync()));
    }

    private async Task<Guid> FinishedSessionAsync()
    {
        var session = await _owner.CreateSessionAsync();
        using var response = await _owner.PostAsync($"{ApiRoutes.Sessions}/{session.Id}/stop", null);
        response.EnsureSuccessStatusCode();
        return session.Id;
    }

    private Task<Guid> AddEvidenceAsync(Guid session) =>
        _factory.AsSystemAsync<IServiceProvider, Guid>(async services =>
        {
            var artifact = await services.GetRequiredService<ArtifactService>()
                .AddAsync(session, ArtifactKind.Screenshot, new byte[] { 1, 2, 3 }, CancellationToken.None);
            await services.GetRequiredService<CrossLabDbContext>().SaveChangesAsync();
            return artifact!.Id;
        });

    private Task<int> AgeAsync(TimeSpan age) =>
        _factory.AsSystemAsync<CrossLabDbContext, int>(async db =>
        {
            var then = DateTimeOffset.UtcNow - age;
            foreach (var session in await db.Sessions.ToListAsync())
            {
                Assert.True(session.IsTerminal);
                db.Entry(session).Property(s => s.EndedAt).CurrentValue = then;
            }

            foreach (var artifact in await db.SessionArtifacts.ToListAsync())
            {
                db.Entry(artifact).Property(a => a.CreatedAt).CurrentValue = then;
            }

            return await db.SaveChangesAsync();
        });

    private Task<bool> ApplyAsync() =>
        _factory.AsSystemAsync<RetentionService, bool>(async retention =>
        {
            await retention.ApplyAsync(CancellationToken.None);
            return true;
        });

    private async Task<HttpStatusCode> StatusAsync(string url)
    {
        using var response = await _owner.GetAsync(url);
        return response.StatusCode;
    }
}
