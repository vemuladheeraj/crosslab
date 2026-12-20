using System.Text.Json;
using System.Text.Json.Nodes;

namespace CrossLab.Contracts.Sessions;

/// <summary>
/// Validates client-supplied W3C Appium capabilities so clients cannot override CrossLab-managed
/// device identity, ports, host paths, or server security settings.
/// </summary>
public static class AppiumCapabilityValidator
{
    public const int MinNewCommandTimeoutSeconds = 30;
    public const int MaxNewCommandTimeoutSeconds = 3600;

    private static readonly HashSet<string> ReservedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "udid",
        "appium:udid",
        "systemPort",
        "appium:systemPort",
        "automationName",
        "appium:automationName",
        "deviceName",
        "appium:deviceName",
        "platformName",
        "avd",
        "appium:avd",
        "avdArgs",
        "appium:avdArgs",
        "avdEnv",
        "appium:avdEnv",
        "avdLaunchTimeout",
        "appium:avdLaunchTimeout",
        "avdReadyTimeout",
        "appium:avdReadyTimeout",
        "app",
        "appium:app",
        "otherApps",
        "appium:otherApps",
        "adbPort",
        "appium:adbPort",
        "remoteAdbHost",
        "appium:remoteAdbHost",
        "chromedriverExecutable",
        "appium:chromedriverExecutable",
        "chromedriverExecutableDir",
        "appium:chromedriverExecutableDir",
        "mjpegServerPort",
        "appium:mjpegServerPort",
        "suppressKillServer",
        "appium:suppressKillServer",
        "userProfile",
        "appium:userProfile",
        "allowInsecure",
        "appium:allowInsecure",
        "denyInsecure",
        "appium:denyInsecure",
        "relaxedSecurity",
        "appium:relaxedSecurity",
    };

    private static readonly HashSet<string> AllowedClientKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "appium:platformVersion",
        "appium:newCommandTimeout",
        "appium:noReset",
        "appium:fullReset",
    };

    public static bool IsSafeAppiumSessionId(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= 128
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// Validates a client <c>POST /session</c> JSON body for an Android UiAutomator2 session.
    /// Allows an exact echo of CrossLab's own reserved identity values when a client reconnects,
    /// while rejecting any override, unsupported key, or host-path injection.
    /// </summary>
    public static string? ValidateClientNewSession(
        string json,
        string? expectedUdid,
        string? expectedDeviceName,
        out bool invalidJson)
    {
        invalidJson = false;
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            invalidJson = true;
            return "The new session request is not valid JSON.";
        }

        if (root is null)
        {
            invalidJson = true;
            return "The new session request must be a JSON object.";
        }

        if (root["capabilities"] is not JsonObject caps)
        {
            return null;
        }

        if (caps["alwaysMatch"] is JsonObject always)
        {
            if (ValidateCapabilityObject(always, expectedUdid, expectedDeviceName) is { } err)
            {
                return err;
            }
        }
        else if (caps["alwaysMatch"] is not null)
        {
            return "capabilities.alwaysMatch must be a JSON object.";
        }

        if (caps["firstMatch"] is JsonArray firstMatch)
        {
            foreach (var item in firstMatch)
            {
                if (item is not JsonObject obj)
                {
                    return "Each entry in capabilities.firstMatch must be a JSON object.";
                }

                if (ValidateCapabilityObject(obj, expectedUdid, expectedDeviceName) is { } err)
                {
                    return err;
                }
            }
        }
        else if (caps["firstMatch"] is not null)
        {
            return "capabilities.firstMatch must be a JSON array.";
        }

        return null;
    }

    private static string? ValidateCapabilityObject(
        JsonObject obj, string? expectedUdid, string? expectedDeviceName)
    {
        bool? noReset = null;
        bool? fullReset = null;

        foreach (var (key, value) in obj)
        {
            if (ReservedKeys.Contains(key))
            {
                if (key.Equals("platformName", StringComparison.OrdinalIgnoreCase)
                    && IsExactString(value, "Android"))
                {
                    continue;
                }

                if (key.Equals("appium:automationName", StringComparison.OrdinalIgnoreCase)
                    && IsExactString(value, "UiAutomator2"))
                {
                    continue;
                }

                if (key.Equals("appium:udid", StringComparison.OrdinalIgnoreCase)
                    && expectedUdid is not null && IsExactString(value, expectedUdid))
                {
                    continue;
                }

                if (key.Equals("appium:deviceName", StringComparison.OrdinalIgnoreCase)
                    && expectedDeviceName is not null && IsExactString(value, expectedDeviceName))
                {
                    continue;
                }

                return $"Capability '{key}' is managed by CrossLab and cannot be overridden.";
            }

            if (!AllowedClientKeys.Contains(key))
            {
                return $"Capability '{key}' is not supported for managed Android sessions.";
            }

            if (key.Equals("appium:newCommandTimeout", StringComparison.OrdinalIgnoreCase))
            {
                if (value is not JsonValue jv || !jv.TryGetValue<int>(out var timeout)
                    || timeout is < MinNewCommandTimeoutSeconds or > MaxNewCommandTimeoutSeconds)
                {
                    return $"Capability 'appium:newCommandTimeout' must be an integer between {MinNewCommandTimeoutSeconds} and {MaxNewCommandTimeoutSeconds}.";
                }
            }
            else if (key.Equals("appium:noReset", StringComparison.OrdinalIgnoreCase))
            {
                if (value is not JsonValue jv || !jv.TryGetValue<bool>(out var flag))
                {
                    return "Capability 'appium:noReset' must be a boolean.";
                }

                noReset = flag;
            }
            else if (key.Equals("appium:fullReset", StringComparison.OrdinalIgnoreCase))
            {
                if (value is not JsonValue jv || !jv.TryGetValue<bool>(out var flag))
                {
                    return "Capability 'appium:fullReset' must be a boolean.";
                }

                fullReset = flag;
            }
            else if (key.Equals("appium:platformVersion", StringComparison.OrdinalIgnoreCase))
            {
                if (value is not JsonValue jv || !jv.TryGetValue<string>(out var ver)
                    || string.IsNullOrWhiteSpace(ver) || ver.Length > 32
                    || !ver.All(c => char.IsAsciiDigit(c) || c == '.'))
                {
                    return "Capability 'appium:platformVersion' must be a numeric version string.";
                }
            }
        }

        if (noReset == true && fullReset == true)
        {
            return "Capabilities 'appium:noReset' and 'appium:fullReset' cannot both be true.";
        }

        return null;
    }

    private static bool IsExactString(JsonNode? node, string expected) =>
        node is JsonValue jv && jv.TryGetValue<string>(out var actual)
        && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
}
