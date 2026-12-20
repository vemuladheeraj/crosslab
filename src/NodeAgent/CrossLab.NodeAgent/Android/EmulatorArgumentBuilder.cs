using System.Globalization;
using System.Net;

namespace CrossLab.NodeAgent.Android;

/// <summary>Validates emulator launch options and produces a safe <c>ArgumentList</c> without shell invocation.</summary>
internal static class EmulatorArgumentBuilder
{
    internal const int MinConsolePort = 5554;

    /// <summary>Console ports 5554 to 5584: the range ADB scans for emulators by itself.</summary>
    internal const int AutomaticPortCount = 16;

    private const int MaxConsolePort = 5682;
    private const int MinCpuCores = 1;
    private const int MaxCpuCores = 16;
    private const int MinMemoryMb = 512;
    private const int MaxMemoryMb = 16384;
    private const int MinScreenDimension = 320;
    private const int MaxScreenDimension = 4096;
    private const int MinScreenDensity = 120;
    private const int MaxScreenDensity = 640;

    private static readonly HashSet<string> ValidNetDelays = new(StringComparer.OrdinalIgnoreCase)
    {
        "none", "gsm", "hscsd", "gprs", "edge", "umts", "hsdpa", "lte", "evdo", "full",
    };

    private static readonly HashSet<string> ValidNetSpeeds = new(StringComparer.OrdinalIgnoreCase)
    {
        "full", "gsm", "hscsd", "gprs", "edge", "umts", "hsdpa", "lte", "evdo",
    };

    /// <summary>
    /// Strict allow-list of non-privileged, non-networking extra flags. Everything else is refused so callers
    /// cannot override managed settings, expose ports publicly, or pass <c>-qemu</c>/<c>-shell</c>/<c>-wipe-data</c>.
    /// </summary>
    private static readonly HashSet<string> AllowedAdditionalFlags = new(StringComparer.Ordinal)
    {
        "-no-boot-anim",
        "-no-metrics",
        "-no-jni",
        "-read-only",
        "-verbose",
        "-show-kernel",
        "-no-skin",
    };

    public static (IReadOnlyList<string> Arguments, IReadOnlyList<EmulatorDiagnostic> Errors) ValidateAndBuild(
        EmulatorLaunchOptions options, IAndroidHostEnvironment host)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(host);

        var errors = new List<EmulatorDiagnostic>();
        void Invalid(string message) => errors.Add(new EmulatorDiagnostic(EmulatorErrorCode.InvalidConfiguration, message));
        void Unsupported(string message) => errors.Add(new EmulatorDiagnostic(EmulatorErrorCode.UnsupportedOption, message));

        if (!host.IsWindows && !host.IsLinux)
        {
            Unsupported("Android emulator startup is currently supported on Windows and Linux hosts only.");
        }

        if (string.IsNullOrWhiteSpace(options.AvdName) || options.AvdName.Contains('\0', StringComparison.Ordinal))
        {
            Invalid("AVD name is required.");
        }

        if (options.ConsolePort is { } port)
        {
            if (port < MinConsolePort || port > MaxConsolePort || port % 2 != 0)
            {
                Invalid($"ConsolePort must be an even integer between {MinConsolePort} and {MaxConsolePort}.");
            }
        }

        if (options.CpuCores is { } cores)
        {
            var maxAllowed = Math.Clamp(host.CpuCount, MinCpuCores, MaxCpuCores);
            if (cores < MinCpuCores || cores > maxAllowed)
            {
                Invalid($"CpuCores must be between {MinCpuCores} and {maxAllowed} on this host.");
            }
        }

        if (options.MemoryMb is { } memory)
        {
            var hostLimit = host.TotalMemoryMb > 0 ? Math.Min(MaxMemoryMb, (int)Math.Min(host.TotalMemoryMb, int.MaxValue)) : MaxMemoryMb;
            if (memory < MinMemoryMb || memory > hostLimit)
            {
                Invalid($"MemoryMb must be between {MinMemoryMb} and {hostLimit} on this host.");
            }
        }

        var hasWidth = options.ScreenWidth.HasValue;
        var hasHeight = options.ScreenHeight.HasValue;
        if (hasWidth != hasHeight)
        {
            Invalid("ScreenWidth and ScreenHeight must be specified together.");
        }
        else if (options.ScreenWidth is { } width && options.ScreenHeight is { } height)
        {
            if (width is < MinScreenDimension or > MaxScreenDimension || height is < MinScreenDimension or > MaxScreenDimension)
            {
                Invalid($"ScreenWidth and ScreenHeight must be between {MinScreenDimension} and {MaxScreenDimension}.");
            }
        }

        if (options.ScreenDensity is { } density && density is < MinScreenDensity or > MaxScreenDensity)
        {
            Invalid($"ScreenDensity must be between {MinScreenDensity} and {MaxScreenDensity}.");
        }

        if (!Enum.IsDefined(options.DisplayMode))
        {
            Unsupported($"Display mode '{options.DisplayMode}' is not supported.");
        }

        if (!Enum.IsDefined(options.GraphicsMode))
        {
            Unsupported($"Graphics mode '{options.GraphicsMode}' is not supported.");
        }

        if (!Enum.IsDefined(options.SnapshotMode))
        {
            Unsupported($"Snapshot mode '{options.SnapshotMode}' is not supported.");
        }

        if (options.Network is { } net)
        {
            if (net.Delay is not null && !ValidNetDelays.Contains(net.Delay))
            {
                Unsupported($"Network delay '{net.Delay}' is not supported.");
            }

            if (net.Speed is not null && !ValidNetSpeeds.Contains(net.Speed))
            {
                Unsupported($"Network speed '{net.Speed}' is not supported.");
            }

            if (net.HttpProxy is not null
                && (!Uri.TryCreate(net.HttpProxy, UriKind.Absolute, out var proxyUri) || proxyUri.Scheme is not ("http" or "https")))
            {
                Invalid("Network HttpProxy must be an absolute http:// or https:// URL.");
            }

            if (net.DnsServer is not null && !IPAddress.TryParse(net.DnsServer, out _))
            {
                Invalid("Network DnsServer must be a valid IP address.");
            }
        }

        if (options.AdditionalArgs is { } extras)
        {
            foreach (var arg in extras)
            {
                if (string.IsNullOrWhiteSpace(arg) || !AllowedAdditionalFlags.Contains(arg))
                {
                    Unsupported($"Additional argument '{SanitizeArg(arg)}' is not permitted.");
                }
            }
        }

        if (errors.Count > 0)
        {
            return ([], errors);
        }

        var args = new List<string> { "-avd", options.AvdName };

        if (options.ConsolePort is { } validPort)
        {
            args.AddRange(["-port", validPort.ToString(CultureInfo.InvariantCulture)]);
        }

        if (options.DisplayMode == EmulatorDisplayMode.Headless)
        {
            args.AddRange(["-no-window", "-no-audio"]);
        }

        if (options.CpuCores is { } validCores)
        {
            args.AddRange(["-cores", validCores.ToString(CultureInfo.InvariantCulture)]);
        }

        if (options.MemoryMb is { } validMemory)
        {
            args.AddRange(["-memory", validMemory.ToString(CultureInfo.InvariantCulture)]);
        }

        if (options.ScreenWidth is { } validWidth && options.ScreenHeight is { } validHeight)
        {
            args.AddRange(["-skin", $"{validWidth}x{validHeight}"]);
        }

        if (options.ScreenDensity is { } validDensity)
        {
            args.AddRange(["-dpi-device", validDensity.ToString(CultureInfo.InvariantCulture)]);
        }

        args.AddRange(["-gpu", GraphicsFlag(options.GraphicsMode)]);

        switch (options.SnapshotMode)
        {
            case EmulatorSnapshotMode.NoSnapshot:
                args.Add("-no-snapshot");
                break;
            case EmulatorSnapshotMode.LoadOnly:
                args.Add("-no-snapshot-save");
                break;
            case EmulatorSnapshotMode.SaveOnly:
                args.Add("-no-snapshot-load");
                break;
        }

        if (options.Network is { } validNet)
        {
            if (validNet.Delay is not null)
            {
                args.AddRange(["-netdelay", validNet.Delay.ToLowerInvariant()]);
            }

            if (validNet.Speed is not null)
            {
                args.AddRange(["-netspeed", validNet.Speed.ToLowerInvariant()]);
            }

            if (validNet.HttpProxy is not null)
            {
                args.AddRange(["-http-proxy", validNet.HttpProxy]);
            }

            if (validNet.DnsServer is not null)
            {
                args.AddRange(["-dns-server", validNet.DnsServer]);
            }
        }

        if (options.AdditionalArgs is { } validExtras)
        {
            args.AddRange(validExtras);
        }

        return (args, []);
    }

    private static string GraphicsFlag(EmulatorGraphicsMode mode) => mode switch
    {
        EmulatorGraphicsMode.Host => "host",
        EmulatorGraphicsMode.SwiftShaderIndirect => "swiftshader_indirect",
        EmulatorGraphicsMode.AngleIndirect => "angle_indirect",
        EmulatorGraphicsMode.Guest => "guest",
        EmulatorGraphicsMode.Off => "off",
        _ => "auto",
    };

    private static string SanitizeArg(string? arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "<empty>";
        }

        var singleLine = arg.Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ');
        return singleLine.Length <= 48 ? singleLine : singleLine[..48];
    }
}
