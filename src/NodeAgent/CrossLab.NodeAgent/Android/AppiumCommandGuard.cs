using System.Text.Json;
using System.Text.Json.Nodes;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Refuses the Appium commands that act on this host instead of on the emulator: installing from a host path
/// or URL, uploading recordings elsewhere, and reading the session's internal ports. The Appium server has no
/// switch for these, so the node gateway filters them.
/// </summary>
internal static class AppiumCommandGuard
{
    private static readonly string[] AdminSegments = ["manage", "plugin", "driver", "shutdown", "reset"];

    /// <param name="segments">The path below the gateway, starting with <c>session/{id}</c>.</param>
    /// <remarks>Express matches routes without regard to case, so this does too.</remarks>
    public static bool IsPathAllowed(IReadOnlyList<string> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count < 3)
        {
            return true;
        }

        return !AdminSegments.Contains(segments[2], StringComparer.OrdinalIgnoreCase)
            && !Matches(segments, "appium", "capabilities")
            && !Matches(segments, "appium", "device", "install_app");
    }

    /// <summary>Whether the body decides if the command is allowed.</summary>
    public static bool NeedsBodyCheck(IReadOnlyList<string> segments) => IsExecute(segments) || IsRecording(segments);

    /// <returns>Why the command is refused, or null if it may be forwarded.</returns>
    public static string? CheckBody(IReadOnlyList<string> segments, ReadOnlyMemory<byte> body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return "The request body is not valid JSON.";
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return "The request body must be a JSON object.";
            }

            if (IsRecording(segments))
            {
                return UploadsElsewhere(root) || (root.TryGetProperty("options", out var options) && UploadsElsewhere(options))
                    ? "Recordings cannot be uploaded to another location."
                    : null;
            }

            if (!root.TryGetProperty("script", out var script) || script.ValueKind != JsonValueKind.String
                || script.GetString() is not { } text || !text.StartsWith("mobile:", StringComparison.Ordinal))
            {
                return null;
            }

            // Letters only, so that no kind of white space can hide the name.
            var name = string.Concat(text["mobile:".Length..].Where(char.IsAsciiLetter));
            return name switch
            {
                "installApp" or "installMultipleApks" =>
                    "Install apps by uploading the APK to CrossLab; host paths and URLs are not accepted.",
                "stopMediaProjectionRecording" when root.TryGetProperty("args", out var args) && UploadsElsewhere(args) =>
                    "Recordings cannot be uploaded to another location.",
                _ => null,
            };
        }
    }

    /// <summary>Removes the stack trace and host paths from an Appium error.</summary>
    public static string SanitizeError(string body)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            root = null;
        }

        if (root is not JsonObject { } reply || reply["value"] is not JsonObject value)
        {
            return ErrorBody("unknown error", "Appium reported an error.");
        }

        return ErrorBody(
            Text(value["error"]) ?? "unknown error",
            AndroidLogRedactor.Redact(Text(value["message"]) ?? string.Empty));
    }

    public static string ErrorBody(string error, string message) =>
        new JsonObject
        {
            ["value"] = new JsonObject { ["error"] = error, ["message"] = message, ["stacktrace"] = string.Empty },
        }.ToJsonString();

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool IsExecute(IReadOnlyList<string> segments) =>
        Matches(segments, "execute") || Matches(segments, "execute_async")
        || Matches(segments, "execute", "sync") || Matches(segments, "execute", "async");

    private static bool IsRecording(IReadOnlyList<string> segments) =>
        Matches(segments, "appium", "start_recording_screen") || Matches(segments, "appium", "stop_recording_screen");

    private static bool Matches(IReadOnlyList<string> segments, params ReadOnlySpan<string> command)
    {
        if (segments.Count != command.Length + 2)
        {
            return false;
        }

        for (var i = 0; i < command.Length; i++)
        {
            if (!string.Equals(segments[i + 2], command[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool UploadsElsewhere(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.TryGetProperty("remotePath", out var path)
            && path.ValueKind != JsonValueKind.Null
            && !(path.ValueKind == JsonValueKind.String && path.GetString()!.Length == 0),
        JsonValueKind.Array => element.EnumerateArray().Any(UploadsElsewhere),
        _ => false,
    };
}
