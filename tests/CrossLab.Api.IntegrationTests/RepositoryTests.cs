using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CrossLab.Cli;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Checks what the compiler cannot: that the documentation is true and that a release fits together.</summary>
public sealed partial class RepositoryTests
{
    private static readonly string Root = FindRoot();
    private static readonly string[] PublishedFolders = ["samples", "docs/examples", "integrations", "sdk"];

    /// <summary>Everything a user reads. The reports of finished phases are history and stay as they are.</summary>
    public static readonly TheoryData<string> Documents = [.. Directory
        .EnumerateFiles(Root, "*.md", new EnumerationOptions { RecurseSubdirectories = true })
        .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
        .Where(f => !IgnoredFolder().IsMatch("/" + f) && !Path.GetFileName(f).StartsWith("phase-", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Documents))]
    public void Links_lead_somewhere(string document)
    {
        var file = Path.Combine(Root, document);
        var problems = new List<string>();
        foreach (var target in Link().Matches(WithoutCode(File.ReadAllText(file))).Select(m => m.Groups["target"].Value))
        {
            if (target.Contains("://", StringComparison.Ordinal) || target.StartsWith("mailto:", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = target.Split('#', 2);
            var path = parts[0].Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, Uri.UnescapeDataString(parts[0])));
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                problems.Add($"{target}: no such file");
            }
            else if (parts.Length == 2 && path.EndsWith(".md", StringComparison.Ordinal) && !Anchors(File.ReadAllText(path)).Contains(parts[1]))
            {
                problems.Add($"{target}: no such heading");
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void Commands_of_the_cli_exist(string document) => CheckCommands(File.ReadAllText(Path.Combine(Root, document)));

    [Theory]
    [InlineData("docs/examples/gitlab-ci.yml")]
    [InlineData("docs/examples/azure-pipelines.yml")]
    [InlineData("docs/examples/Jenkinsfile")]
    [InlineData(".github/workflows/ci.yml")]
    public void Commands_in_pipelines_exist(string file) => CheckCommands("```\n" + File.ReadAllText(Path.Combine(Root, file)) + "\n```");

    [Theory]
    [MemberData(nameof(Documents))]
    public void Json_is_valid_and_no_secret_is_shown(string document)
    {
        var text = File.ReadAllText(Path.Combine(Root, document));
        foreach (var json in CodeBlock().Matches(text).Where(m => m.Groups["language"].Value == "json").Select(m => m.Groups["code"].Value))
        {
            // A part of a settings file is shown without its outer braces.
            using var parsed = JsonDocument.Parse(json.TrimStart() is ['{' or '[', ..] ? json : $"{{{json}}}");
        }

        Assert.DoesNotMatch(Secret(), text);
        Assert.DoesNotMatch(PersonalPath(), text);
    }

    [Fact]
    public void Samples_and_examples_contain_no_secret()
    {
        foreach (var file in PublishedFolders
            .SelectMany(f => Directory.EnumerateFiles(Path.Combine(Root, f), "*", SearchOption.AllDirectories))
            .Where(f => !IgnoredFolder().IsMatch(f.Replace('\\', '/')) && TextFile().IsMatch(f)))
        {
            var text = File.ReadAllText(file);
            Assert.False(Secret().IsMatch(text) || PersonalPath().IsMatch(text), $"{file}: {Secret().Match(text)}{PersonalPath().Match(text)}");
        }
    }

    [Fact]
    public void Every_published_part_has_the_same_version()
    {
        var version = XDocument.Load(Path.Combine(Root, "Directory.Build.props")).Descendants("Version").Single().Value;
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", version);
        foreach (var file in new[] { "web/dashboard/package.json", "sdk/typescript/package.json", "web/dashboard/package-lock.json", "sdk/typescript/package-lock.json" })
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, file)));
            Assert.Equal((file, version), (file, json.RootElement.GetProperty("version").GetString()));
        }

        Assert.Contains($"\nversion = \"{version}\"\n", Read("sdk/python/pyproject.toml"), StringComparison.Ordinal);
        Assert.Contains($"## [{version}]", Read("CHANGELOG.md"), StringComparison.Ordinal);
        Assert.Contains($"github-action@v{version}", Read("docs/examples/github-actions.yml"), StringComparison.Ordinal);
        foreach (var file in new[] { "docs/examples/gitlab-ci.yml", "docs/examples/azure-pipelines.yml", "docs/examples/Jenkinsfile" })
        {
            Assert.Matches($@"CROSSLAB_VERSION\s*[:=]\s*[""']?{Regex.Escape(version)}[""']?\r?\n", File.ReadAllText(Path.Combine(Root, file)));
        }
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(Root, file)).ReplaceLineEndings("\n");

    private static void CheckCommands(string markdown)
    {
        var problems = new List<string>();
        var commands = CodeBlock().Matches(markdown).SelectMany(m => m.Groups["code"].Value.Split('\n'))
            .Concat(InlineCode().Matches(CodeBlock().Replace(markdown, string.Empty)).Select(m => m.Groups["code"].Value))
            .Select(l => l.Trim()).Where(l => !Prose().IsMatch(l)).Select(l => Command().Match(l)).Where(m => m.Success).Select(m => m.Groups["words"].Value);
        foreach (var line in commands)
        {
            // What follows " -- " is the user's own command, and placeholders stand for one word.
            var words = Quoted().Replace(Placeholder().Replace(line.Split(" -- ")[0], "x"), "x").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .TakeWhile(w => w is not ("|" or "<" or ">" or "&&" or "||" or "#" or "\\") && !w.StartsWith("$(", StringComparison.Ordinal)).ToList();
            if (CliApp.Check(words) is { } problem)
            {
                problems.Add($"crosslab {line}: {problem}");
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static string WithoutCode(string markdown) => InlineCode().Replace(CodeBlock().Replace(markdown, string.Empty), string.Empty);

    /// <summary>The anchors that GitHub makes from headings.</summary>
    private static HashSet<string> Anchors(string markdown) => [.. Heading().Matches(CodeBlock().Replace(markdown, string.Empty))
        .Select(m => NotInAnchor().Replace(m.Groups["text"].Value.Trim().ToLowerInvariant(), string.Empty).Replace(' ', '-'))];

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "CrossLab.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The repository was not found.");
        }

        return folder.FullName;
    }

    [GeneratedRegex(@"/(node_modules|bin|obj|\.venv|\.git|target|dist|artifacts|site|test-results|TestResults|work|evidence|AGENTS\.md|CLAUDE\.md|results\.json|results\.xml)(/|$)")]
    private static partial Regex IgnoredFolder();

    [GeneratedRegex(@"\.(cs|csproj|ts|js|mjs|py|java|xml|json|ya?ml|md|txt|ini|sh|ps1|toml)$|Jenkinsfile$")]
    private static partial Regex TextFile();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^[ \t]*```(?<language>\w*)[^\n]*\n(?<code>.*?)^[ \t]*```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`")]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"^#{1,6} (?<text>.+)$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"[^\p{L}\p{Nd}\p{Pc}\- ]")]
    private static partial Regex NotInAnchor();

    /// <summary>Comments and titles in pipelines, and output that is not a command.</summary>
    [GeneratedRegex(@"^(#|//|<|- name:|displayName:|stage\(|claude )")]
    private static partial Regex Prose();

    [GeneratedRegex(@"(^|[\s;(/'""])crosslab""? (?<words>[a-z-]+( [^`]*)?)$")]
    private static partial Regex Command();

    [GeneratedRegex("<[^<>]+>")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"""[^""]*""|'[^']*'")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"clk_[A-Za-z0-9_-]{12,}|cls_[A-Za-z0-9_-]{12,}|-----BEGIN [A-Z ]*PRIVATE KEY|gh[pousr]_[A-Za-z0-9]{30,}")]
    private static partial Regex Secret();

    [GeneratedRegex(@"[A-Za-z]:[\\/]Users[\\/](?!you\b)\w+|/home/(?!you\b)\w+/|[eE]:[\\/]Dheeraj")]
    private static partial Regex PersonalPath();
}
