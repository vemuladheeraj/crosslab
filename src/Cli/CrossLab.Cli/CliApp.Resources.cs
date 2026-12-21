using System.Globalization;
using System.Text.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Cli;

/// <summary>Projects, pairing, reservations, templates and test results.</summary>
internal sealed partial class CliApp
{
    private async Task CreateOrganizationAsync(CancellationToken ct)
    {
        var name = _args.Word(2, "organization name");
        using var client = Connect();
        var created = await client.PostAsync<OrganizationDto>(ApiRoutes.Organizations, new CreateOrganizationRequest(name), ct).ConfigureAwait(false);
        Print(created, () => Out.WriteLine($"Created {created.Name}. Switch to it with: crosslab orgs use \"{created.Name}\""));
    }

    private async Task CreateProjectAsync(CancellationToken ct)
    {
        var request = new SaveProjectRequest(_args.Word(2, "project name"), _args.Option("description"), _args.Number("limit"));
        using var client = Connect();
        var project = await client.PostAsync<ProjectDto>(ApiRoutes.Projects, request, ct).ConfigureAwait(false);
        Print(project, () => Out.WriteLine(project.Id));
    }

    private async Task PairNodeAsync(CancellationToken ct)
    {
        using var client = Connect();
        var pairing = await client.PostAsync<PairingCodeDto>($"{ApiRoutes.Nodes}/pairing-codes", null, ct).ConfigureAwait(false);
        Print(pairing, () =>
        {
            Out.WriteLine(pairing.Code);
            environment.Error.WriteLine(
                $"Valid once, until {pairing.ExpiresAt.ToLocalTime():t}. Give it to the agent as Agent__PairingCode. Everybody who has it can add a node.");
        });
    }

    private async Task ChangeNodeAsync(string action, CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "node ID"), "node ID");
        using var client = Connect();
        var node = await client.PostAsync<NodeDto>($"{ApiRoutes.Nodes}/{id}/{action}", null, ct).ConfigureAwait(false);
        Print(node, () => Out.WriteLine($"{node.Name} is {node.Status.ToLowerInvariant()}."));
    }

    // ----- Reservations -----

    private async Task ReservationsAsync(CancellationToken ct)
    {
        using var client = Connect();
        var list = await client.GetAsync<List<ReservationDto>>(ApiRoutes.Reservations, ct).ConfigureAwait(false);
        Print(list, () => Table(
            ["ID", "STATUS", "FROM", "UNTIL", "DEVICE", "NODE", "NOTE"],
            list.Select(r => new[]
            {
                r.Id.ToString(), r.Status, Local(r.StartsAt), Local(r.EndsAt), r.AvdName ?? "whole node", r.NodeId.ToString(), r.Note ?? string.Empty,
            })));

        static string Local(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private async Task CreateReservationAsync(CancellationToken ct)
    {
        var node = Guid(_args.Option("node") ?? throw new CliException("Give the node's ID with --node. 'crosslab nodes --json' shows it.", 2), "node ID");
        var hours = _args.Option("hours") is { } h ? Decimal(h, "hours") : 1;
        var from = _args.Option("from") is not { } text ? DateTimeOffset.UtcNow
            : DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var start) ? start
            : throw new CliException("--from must be a time such as 2026-12-31T14:00.", 2);
        var request = new CreateReservationRequest(node, from, from.AddHours(hours), _args.Option("avd"), CurrentProject(), _args.Option("note"));
        using var client = Connect();
        var reservation = await client.PostAsync<ReservationDto>(ApiRoutes.Reservations, request, ct).ConfigureAwait(false);
        Print(reservation, () => Out.WriteLine(reservation.Id));
    }

    private async Task CancelReservationAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "reservation ID"), "reservation ID");
        using var client = Connect();
        await client.DeleteAsync($"{ApiRoutes.Reservations}/{id}", ct).ConfigureAwait(false);
        Print(new { id, cancelled = true }, () => Out.WriteLine($"Reservation {id} is cancelled."));
    }

    // ----- Templates -----

    private async Task TemplatesAsync(CancellationToken ct)
    {
        using var client = Connect();
        var templates = await client.GetAsync<List<TemplateDto>>(ApiRoutes.Templates, ct).ConfigureAwait(false);
        Print(templates, () => Table(
            ["NAME", "VERSION", "ENVIRONMENT", "SOURCE", "DESCRIPTION"],
            templates.Select(t => new[]
            {
                t.Name, t.Version.ToString(CultureInfo.InvariantCulture), t.Definition.AvdName ?? t.Definition.EnvironmentId, t.Source, t.Definition.Description ?? string.Empty,
            })));
    }

    private async Task TemplateAsync(CancellationToken ct)
    {
        var reference = _args.Word(2, "template, such as checkout or checkout@3");
        using var client = Connect();
        var template = await client.GetAsync<TemplateDto>($"{ApiRoutes.Templates}/{Uri.EscapeDataString(reference)}", ct).ConfigureAwait(false);

        // The definition alone is what 'templates save' reads, so it can be edited and saved again.
        Print(template, () => Out.WriteLine(JsonSerializer.Serialize(template.Definition, Indented)));
    }

    private async Task SaveTemplateAsync(CancellationToken ct)
    {
        var name = _args.Word(2, "template name");
        var file = _args.Option("file") ?? throw new CliException("Give the definition with --file template.json. 'crosslab templates show <name>' prints an example.", 2);
        SaveTemplateRequest request;
        try
        {
            request = JsonSerializer.Deserialize<SaveTemplateRequest>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false), CrossLabClient.Json)
                ?? throw new CliException($"{file} is empty.", 2);
        }
        catch (JsonException ex)
        {
            throw new CliException($"{file} is not a template: {ex.Message}", 2);
        }

        using var client = Connect();
        var saved = await client.PutAsync<TemplateDto>($"{ApiRoutes.Templates}/{Uri.EscapeDataString(name)}", request, ct).ConfigureAwait(false);
        Print(saved, () => Out.WriteLine($"{saved.Name}@{saved.Version}"));
    }

    private async Task DeleteTemplateAsync(CancellationToken ct)
    {
        var name = _args.Word(2, "template name");
        using var client = Connect();
        await client.DeleteAsync($"{ApiRoutes.Templates}/{Uri.EscapeDataString(name)}", ct).ConfigureAwait(false);
        Print(new { name, deleted = true }, () => Out.WriteLine($"Template {name} is deleted."));
    }

    // ----- Test results -----

    private async Task ImportResultsAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "run ID"), "run ID");
        _ = _args.Word(3, "report file: JUnit XML, NUnit XML, TRX or Playwright JSON");
        var format = _args.Option("format");
        using var client = Connect();
        var imported = new List<ImportResultsResponse>();
        foreach (var file in _args.Words.Skip(3))
        {
            var query = new List<string>();
            AddQuery(query, "fileName", Path.GetFileName(file));
            AddQuery(query, "format", format);
            var result = await client.UploadAsync<ImportResultsResponse>($"{ApiRoutes.Runs}/{id}/results?{string.Join('&', query)}", file, ct).ConfigureAwait(false);
            imported.Add(result);
            if (!_json)
            {
                Out.WriteLine($"{file}: {(result.AlreadyImported ? "was imported before" : Counts(result.Report.Counts))}");
            }
        }

        Print(imported, () => { });
    }

    private async Task ResultsAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "run ID"), "run ID");
        var query = new List<string>();
        AddQuery(query, "outcome", _args.Option("outcome"));
        AddQuery(query, "category", _args.Option("category"));
        AddQuery(query, "search", _args.Option("search"));
        AddQuery(query, "limit", _args.Option("limit") ?? "100");
        using var client = Connect();
        var page = await client.GetAsync<TestResultPageDto>($"{ApiRoutes.Runs}/{id}/results?{string.Join('&', query)}", ct).ConfigureAwait(false);
        Print(page, () =>
        {
            Table(["OUTCOME", "TEST", "TIME", "CATEGORY", "MESSAGE"], page.Items.Select(r => new[]
            {
                r.Outcome, $"{r.Suite} > {r.Name}", r.DurationMs is { } ms ? string.Create(CultureInfo.InvariantCulture, $"{ms / 1000:0.0} s") : "-",
                r.Category ?? "-", FirstLine(r.Message),
            }));
            if (page.Total > page.Items.Count)
            {
                Out.WriteLine($"{page.Items.Count} of {page.Total}. Show more with --limit.");
            }
        });
    }

    private async Task CompareRunsAsync(CancellationToken ct)
    {
        var before = Guid(_args.Word(2, "earlier run ID"), "run ID");
        var after = Guid(_args.Word(3, "later run ID"), "run ID");
        using var client = Connect();
        var result = await client.GetAsync<TestRunComparisonDto>($"{ApiRoutes.Runs}/{after}/compare/{before}", ct).ConfigureAwait(false);
        Print(result, () =>
        {
            foreach (var (title, items) in new[]
            {
                ("New failures", result.NewFailures), ("Still failing", result.StillFailing), ("Fixed", result.Fixed), ("Added", result.Added), ("Removed", result.Removed),
            })
            {
                Out.WriteLine($"{title}: {items.Count}");
                foreach (var item in items)
                {
                    Out.WriteLine($"  {item.Suite} > {item.Name}{(item.Message is null ? string.Empty : ": " + FirstLine(item.Message))}");
                }
            }

            Out.WriteLine($"Unchanged: {result.Unchanged}");
        });
    }

    private static string Counts(TestResultCountsDto? counts) =>
        counts is null ? "-" : $"{counts.Passed} passed, {counts.Failed} failed, {counts.Skipped} skipped{(counts.Other > 0 ? $", {counts.Other} other" : string.Empty)}";

    private static string FirstLine(string? text)
    {
        var line = text?.Split('\n', 2)[0].Trim() ?? string.Empty;
        return line.Length > 100 ? line[..99] + "…" : line;
    }
}
