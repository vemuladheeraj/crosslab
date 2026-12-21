using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CrossLab.NodeAgent.Android;

/// <summary>One message of the live view. Positions are fractions of the screen, so a client needs no device size.</summary>
internal sealed record AndroidInputMessage(
    string? Type, double X = 0, double Y = 0, double X2 = 0, double Y2 = 0, int DurationMs = 0, string? Key = null, string? Text = null, int Rotation = 0);

/// <summary>
/// Turns live view messages into <c>input</c> commands. Only numbers, names from a fixed list and quoted
/// text reach the device shell; nothing a client sends is used as a command.
/// </summary>
internal static class AndroidInput
{
    public const int MaxMessageBytes = 4096;
    private const int MaxTextLength = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static readonly IReadOnlyDictionary<string, int> Keys = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["home"] = 3, ["back"] = 4, ["up"] = 19, ["down"] = 20, ["left"] = 21, ["right"] = 22, ["center"] = 23,
        ["volume-up"] = 24, ["volume-down"] = 25, ["power"] = 26, ["tab"] = 61, ["enter"] = 66, ["backspace"] = 67,
        ["menu"] = 82, ["play-pause"] = 85, ["page-up"] = 92, ["page-down"] = 93, ["escape"] = 111, ["delete"] = 112,
        ["move-home"] = 122, ["move-end"] = 123, ["recents"] = 187, ["wake"] = 224,
    };

    public static AndroidInputMessage? Parse(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonSerializer.Deserialize<AndroidInputMessage>(message, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <returns>The device command, or why the message is refused.</returns>
    public static (string? Command, string? Error) ToCommand(AndroidInputMessage? message, int width, int height)
    {
        string At(double x, double y) => $"{Pixel(x, width)} {Pixel(y, height)}";
        switch (message?.Type)
        {
            case "tap" when InScreen(message.X, message.Y):
                return ($"input tap {At(message.X, message.Y)}", null);
            case "down" or "move" or "up" when InScreen(message.X, message.Y):
                return ($"input motionevent {message.Type.ToUpperInvariant()} {At(message.X, message.Y)}", null);
            case "swipe" when InScreen(message.X, message.Y) && InScreen(message.X2, message.Y2) && message.DurationMs is >= 0 and <= 10_000:
                return ($"input swipe {At(message.X, message.Y)} {At(message.X2, message.Y2)} {Number(Math.Max(1, message.DurationMs))}", null);
            case "key" when message.Key is { } key && Keys.TryGetValue(key, out var code):
                return ($"input keyevent {Number(code)}", null);
            case "rotate" when message.Rotation is >= 0 and <= 3:
                return (RotationCommand(message.Rotation), null);
            case "text":
                return Text(message.Text);
            default:
                return (null, "The message is not a supported input.");
        }
    }

    public static string RotationCommand(int rotation) =>
        $"settings put system accelerometer_rotation 0; settings put system user_rotation {Number(rotation)}";

    private static (string? Command, string? Error) Text(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxTextLength)
        {
            return (null, $"Text must have 1 to {MaxTextLength} characters.");
        }

        if (text.Any(c => c is < ' ' or > '~'))
        {
            return (null, "Android's input command can type plain ASCII characters only.");
        }

        // "input text" reads %s as a space, so a typed "%s" is split over two commands.
        var command = new StringBuilder();
        foreach (var part in text.Replace("%s", "%\0s", StringComparison.Ordinal).Split('\0'))
        {
            command.Append(command.Length > 0 ? "; " : string.Empty)
                .Append("input text '")
                .Append(part.Replace("'", "'\\''", StringComparison.Ordinal).Replace(" ", "%s", StringComparison.Ordinal))
                .Append('\'');
        }

        return (command.ToString(), null);
    }

    private static bool InScreen(double x, double y) => x is >= 0 and <= 1 && y is >= 0 and <= 1;

    private static string Pixel(double fraction, int size) => Number(Math.Clamp((int)(fraction * size), 0, Math.Max(0, size - 1)));

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
