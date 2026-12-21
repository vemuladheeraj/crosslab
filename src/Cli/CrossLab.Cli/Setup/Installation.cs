using System.Reflection;
using System.Security.Cryptography;

namespace CrossLab.Cli.Setup;

/// <summary>A folder with CrossLab's Compose files and settings: a checkout, or one that setup created.</summary>
internal sealed class Installation(string directory)
{
    /// <summary>Files that setup and upgrade write into a folder that is not a checkout.</summary>
    private const string ResourcePrefix = "install/";

    public string Directory { get; } = Path.GetFullPath(directory);

    public string EnvPath => Path.Combine(Directory, ".env");

    public string SecretsDirectory => Path.Combine(Directory, "deploy", "secrets");

    public bool Exists => File.Exists(Path.Combine(Directory, "docker-compose.yml"));

    /// <summary>A checkout builds its images. Other folders use the published ones.</summary>
    public bool IsCheckout => File.Exists(Path.Combine(Directory, "deploy", "docker", "api.Dockerfile"));

    /// <summary>The installation in or above a folder, as git finds a repository.</summary>
    public static Installation? Find(string start)
    {
        for (var folder = new DirectoryInfo(Path.GetFullPath(start)); folder is not null; folder = folder.Parent)
        {
            var compose = Path.Combine(folder.FullName, "docker-compose.yml");
            if (File.Exists(compose) && File.ReadAllText(compose).Contains("CROSSLAB_REGISTRATION_TOKEN", StringComparison.Ordinal))
            {
                return new Installation(folder.FullName);
            }
        }

        return null;
    }

    /// <summary>Writes this CLI's version of the Compose files. Changed files are kept beside them as .previous.</summary>
    public IReadOnlyList<string> WriteFiles()
    {
        var kept = new List<string>();
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var content = reader.ReadToEnd().ReplaceLineEndings("\n");
            var path = Path.Combine([Directory, .. resource[ResourcePrefix.Length..].Split('/')]);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && File.ReadAllText(path).ReplaceLineEndings("\n") != content)
            {
                File.Copy(path, path + ".previous", overwrite: true);
                kept.Add(path + ".previous");
            }

            File.WriteAllText(path, content);
        }

        return kept;
    }

    /// <summary>Creates the secret files that the production overlay mounts. Existing ones are kept.</summary>
    /// <returns>The names of the files it created.</returns>
    public IReadOnlyList<string> CreateSecrets()
    {
        // The API's container mounts the files and runs as another user, so the folder is what keeps others out.
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(SecretsDirectory);
        }
        else
        {
            System.IO.Directory.CreateDirectory(SecretsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var created = new List<string>();
        string Ensure(string name, Func<string> value)
        {
            var path = Path.Combine(SecretsDirectory, name);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, value());
                created.Add(name);
            }

            return File.ReadAllText(path).Trim();
        }

        var password = Ensure("postgres_password", NewSecret);
        Ensure("connection_string", () => $"Host=postgres;Port=5432;Database=crosslab;Username=crosslab;Password={password}");
        Ensure("registration_token", NewSecret);
        Ensure("setup_token", NewSecret);
        Ensure("metrics_token", NewSecret);
        Ensure("artifact_key", NewArtifactKey);
        return created;
    }

    public string? ReadSecret(string name) =>
        Path.Combine(SecretsDirectory, name) is var path && File.Exists(path) ? File.ReadAllText(path).Trim() : null;

    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    /// <summary>The id in front is stored in every encrypted file, so a later key can take over.</summary>
    public static string NewArtifactKey() =>
        $"{DateTimeOffset.UtcNow:yyyyMMdd}:{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}";
}

/// <summary>A .env file. Lines that setup does not change stay exactly as they are, comments included.</summary>
internal sealed class EnvFile
{
    private readonly string _path;
    private readonly List<string> _lines;

    public EnvFile(string path)
    {
        _path = path;
        Existed = File.Exists(path);
        _lines = Existed ? [.. File.ReadAllLines(path)] : [];
    }

    public bool Existed { get; }

    public string? Get(string name)
    {
        var line = _lines.FindLast(l => l.StartsWith(name + "=", StringComparison.Ordinal));
        var value = line?[(name.Length + 1)..].Trim().Trim('"', '\'');
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public int? Number(string name) => int.TryParse(Get(name), out var number) ? number : null;

    public void Set(string name, string value)
    {
        var index = _lines.FindLastIndex(l => l.StartsWith(name + "=", StringComparison.Ordinal));
        if (index >= 0)
        {
            _lines[index] = $"{name}={value}";
        }
        else
        {
            _lines.Add($"{name}={value}");
        }
    }

    /// <summary>Keeps a value that is already there.</summary>
    public void Default(string name, string value)
    {
        if (Get(name) is null)
        {
            Set(name, value);
        }
    }

    public void Comment(string text)
    {
        if (!_lines.Contains("# " + text))
        {
            _lines.Add("# " + text);
        }
    }

    public void Save()
    {
        var temporary = _path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var writer = new StreamWriter(temporary, options))
        {
            writer.NewLine = "\n";
            foreach (var line in _lines)
            {
                writer.WriteLine(line);
            }
        }

        File.Move(temporary, _path, overwrite: true);
    }
}
