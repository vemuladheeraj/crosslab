using System.Text.Json;
using System.Text.RegularExpressions;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Extensions;
using CrossLab.Contracts.Operations;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Operations;

public sealed class ExtensionOptions
{
    public const string SectionName = "Extensions";

    /// <summary>Folder with one <c>*.json</c> manifest per extension. Empty turns extensions off.</summary>
    public string Directory { get; set; } = string.Empty;

    /// <summary>Signing secrets for webhooks, keyed by extension id. An extension with webhooks needs one.</summary>
    public Dictionary<string, string> Secrets { get; } = new(StringComparer.Ordinal);

    /// <summary>Lets webhooks use plain http, for receivers on the same private network.</summary>
    public bool AllowHttpWebhooks { get; set; }
}

/// <summary>
/// Reads extension manifests once at startup. An extension with any problem is left out as a whole and reported;
/// it never stops the control plane or other extensions. Manifests only declare things: no code is loaded.
/// </summary>
public sealed partial class ExtensionCatalogue
{
    public const int ManifestVersion = 1;
    private const long MaxManifestBytes = 256 * 1024;
    private const int MinSecretLength = 16;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ExtensionOptions _options;
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<string, TemplateDto> _templates = new(StringComparer.Ordinal);

    private sealed record Entry(string Id, ExtensionManifest? Manifest, List<string> Problems);

    public ExtensionCatalogue(IOptions<ExtensionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        if (_options.Directory.Length == 0)
        {
            return;
        }

        if (!Directory.Exists(_options.Directory))
        {
            _entries.Add(new Entry("(folder)", null, ["The configured extensions folder does not exist."]));
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_options.Directory, "*.json").Order(StringComparer.Ordinal))
        {
            _entries.Add(Load(file));
        }
    }

    /// <summary>Read-only templates offered to every organization, by name.</summary>
    public IReadOnlyDictionary<string, TemplateDto> Templates => _templates;

    public IEnumerable<(string ExtensionId, string Secret, ExtensionWebhook Webhook)> Webhooks =>
        Active.SelectMany(m => (m.Webhooks ?? []).Select(w => (m.Id, _options.Secrets[m.Id], w)));

    private IEnumerable<ExtensionManifest> Active => _entries.Where(e => e.Problems.Count == 0).Select(e => e.Manifest!);

    public IReadOnlyList<ExtensionDto> List() => _entries.Select(e => new ExtensionDto(
        e.Id,
        e.Manifest?.Version,
        e.Problems.Count == 0 ? "Active" : "Rejected",
        e.Manifest?.Description,
        e.Problems,
        e.Manifest?.Environments?.Keys.ToList() ?? [],
        e.Manifest?.Templates?.Keys.ToList() ?? [],
        e.Manifest?.Webhooks?.Select(w => w.Name).ToList() ?? [])).ToList();

    /// <summary>Adds the environments to the catalogue, then checks the templates against the result.</summary>
    public void ApplyTo(SessionOptions sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        _templates.Clear();
        foreach (var entry in _entries.Where(e => e.Problems.Count == 0))
        {
            var manifest = entry.Manifest!;
            var added = new Dictionary<string, BrowserEnvironment>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, e) in manifest.Environments ?? new Dictionary<string, ExtensionEnvironment>())
            {
                if (sessions.Environments.ContainsKey(id) || SessionRequestRules.IsAndroid(id))
                {
                    entry.Problems.Add($"Environment '{id}' already exists.");
                }

                added[id] = new BrowserEnvironment
                {
                    DisplayName = e.DisplayName,
                    Browser = e.Browser,
                    Version = e.Version,
                    Image = e.Image,
                    Engine = e.Engine,
                    Cpu = e.Cpu,
                    MemoryMb = e.MemoryMb,
                };
            }

            var combined = new SessionOptions { MaxTimeoutMinutes = sessions.MaxTimeoutMinutes, AndroidCpu = sessions.AndroidCpu };
            foreach (var (id, environment) in sessions.Environments.Concat(added.Where(a => !sessions.Environments.ContainsKey(a.Key))))
            {
                combined.Environments[id] = environment;
            }

            foreach (var (name, definition) in manifest.Templates ?? new Dictionary<string, SaveTemplateRequest>())
            {
                if (!SessionTemplate.IsValidName(name) || _templates.ContainsKey(name))
                {
                    entry.Problems.Add($"Template name '{name}' is not valid or is already taken.");
                }
                else if (TemplateService.Validate(definition, combined) is { } error)
                {
                    entry.Problems.Add($"Template '{name}': {error.Message}");
                }
            }

            if (entry.Problems.Count > 0)
            {
                continue;
            }

            foreach (var (id, environment) in added)
            {
                sessions.Environments[id] = environment;
            }

            // The manifest's major version is not a template version; read-only templates have only one.
            foreach (var (name, definition) in manifest.Templates ?? new Dictionary<string, SaveTemplateRequest>())
            {
                _templates[name] = new TemplateDto(name, 1, $"extension:{manifest.Id}", definition, null, null);
            }
        }
    }

    private Entry Load(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        ExtensionManifest? manifest;
        try
        {
            if (new FileInfo(file).Length > MaxManifestBytes)
            {
                return new Entry(name, null, ["The manifest is larger than 256 KB."]);
            }

            manifest = JsonSerializer.Deserialize<ExtensionManifest>(File.ReadAllText(file), Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return new Entry(name, null, [$"The manifest is not valid: {ex.Message}"]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Entry(name, null, ["The manifest cannot be read."]);
        }

        if (manifest is null)
        {
            return new Entry(name, null, ["The manifest is empty."]);
        }

        var problems = Check(manifest);
        if (_entries.Any(e => e.Id == manifest.Id))
        {
            problems.Add("Another manifest has the same id.");
        }

        return new Entry(string.IsNullOrWhiteSpace(manifest.Id) ? name : manifest.Id, manifest, problems);
    }

    private List<string> Check(ExtensionManifest m)
    {
        List<string> problems = [];
        if (m.ManifestVersion != ManifestVersion)
        {
            problems.Add($"manifestVersion must be {ManifestVersion}.");
        }

        if (m.Id is null || !IdPattern().IsMatch(m.Id))
        {
            problems.Add("id must look like acme.my-extension.");
        }

        if (ProductVersion.Parse(m.Version) is null)
        {
            problems.Add("version must be a semantic version such as 1.0.0.");
        }

        if (ProductVersion.Parse(m.MinCrossLab) is not { } min || (m.MaxCrossLab is not null && ProductVersion.Parse(m.MaxCrossLab) is null))
        {
            problems.Add("minCrossLab and maxCrossLab must be versions such as 0.2.0.");
        }
        else if (ProductVersion.Current < min || (ProductVersion.Parse(m.MaxCrossLab) is { } max && ProductVersion.Current >= max))
        {
            problems.Add($"It does not support CrossLab {ProductVersion.Current}.");
        }

        foreach (var (id, e) in m.Environments ?? new Dictionary<string, ExtensionEnvironment>())
        {
            if (!SessionTemplate.IsValidName(id) || e is null || string.IsNullOrWhiteSpace(e.DisplayName) || string.IsNullOrWhiteSpace(e.Browser)
                || !Enum.TryParse<SessionEngine>(e.Engine, ignoreCase: true, out var engine) || engine == SessionEngine.Android)
            {
                problems.Add($"Environment '{id}' needs a valid id, displayName, browser and an engine of Selenium or Playwright.");
            }
            else if (e.Image is null || !ImagePattern().IsMatch(e.Image) || e.Image.EndsWith(":latest", StringComparison.Ordinal))
            {
                problems.Add($"Environment '{id}' needs an image with a fixed tag or digest, not 'latest'.");
            }
            else if (e.Cpu is < SessionRequestRules.MinCpu or > SessionRequestRules.MaxCpu
                || e.MemoryMb is < SessionRequestRules.MinMemoryMb or > SessionRequestRules.MaxMemoryMb)
            {
                problems.Add($"Environment '{id}' asks for resources outside the limits.");
            }
        }

        foreach (var webhook in m.Webhooks ?? [])
        {
            if (webhook.Url is not { IsAbsoluteUri: true } url || url.UserInfo.Length > 0
                || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && _options.AllowHttpWebhooks)))
            {
                problems.Add($"Webhook '{webhook.Name}' needs an https address without credentials.");
            }

            if (webhook.Events is not { Count: > 0 } || webhook.Events.Except(IntegrationEvents.All).Any())
            {
                problems.Add($"Webhook '{webhook.Name}' must name events from: {string.Join(", ", IntegrationEvents.All)}.");
            }
        }

        if (m.Webhooks is { Count: > 0 } && m.Id is not null
            && !(_options.Secrets.TryGetValue(m.Id, out var secret) && secret.Length >= MinSecretLength))
        {
            problems.Add($"Set Extensions:Secrets:{m.Id} to at least {MinSecretLength} characters, so that receivers can check the signature.");
        }

        return problems;
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,40}(\.[a-z][a-z0-9-]{0,40}){1,4}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9./_-]{0,200}(:[A-Za-z0-9._-]{1,128}|@sha256:[a-f0-9]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePattern();
}
