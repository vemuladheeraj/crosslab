namespace CrossLab.NodeAgent.Android;

/// <summary>Replaces machine-specific folders, which usually contain the user name, before text leaves the Android services.</summary>
internal sealed class AndroidPathRedactor(AndroidSdkLocator locator, IAndroidHostEnvironment environment)
{
    /// <returns>One shortened line, or null if there is nothing to show.</returns>
    public string? Redact(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        (string? Path, string Placeholder)[] folders =
        [
            (locator.ResolveAvdHome(), "<avd-home>"),
            (locator.ResolveSdkRoot(), "<sdk>"),
            (environment.GetEnvironmentVariable(environment.IsWindows ? "USERPROFILE" : "HOME"), "<home>"),
        ];
        foreach (var (path, placeholder) in folders)
        {
            // A bare root such as "/" would replace every separator.
            if (path?.Length > 3)
            {
                text = text.Replace(path, placeholder, StringComparison.OrdinalIgnoreCase);
                var forwardSlash = path.Replace('\\', '/');
                if (!string.Equals(forwardSlash, path, StringComparison.Ordinal))
                {
                    text = text.Replace(forwardSlash, placeholder, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return AndroidHostDiscoveryService.Clip(text);
    }
}
