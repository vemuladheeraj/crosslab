using CrossLab.NodeAgent.Runtime;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Runs <c>avdmanager</c>. The SDK ships it as a shell script (a batch file on Windows) that only starts Java, so
/// this starts Java itself: no shell sees the arguments, and Windows and Linux behave the same.
/// </summary>
internal sealed class AvdManagerCli(IProcessRunner runner, string javaPath, string toolsDirectory, string avdHome)
{
    private const string MainClass = "com.android.sdklib.tool.AvdManagerCli";

    /// <summary><c>--force</c> is deliberately never passed, so an existing AVD cannot be overwritten.</summary>
    public Task<CommandResult> CreateAsync(CreateAvdRequest request, TimeSpan timeout, CancellationToken cancellationToken) =>
        runner.RunAsync(
            javaPath,
            [
                // avdmanager derives the SDK root from this property.
                $"-Dcom.android.sdkmanager.toolsdir={toolsDirectory}",
                "-classpath", AndroidSdkLocator.AvdManagerClasspath(toolsDirectory),
                MainClass,
                "--silent",
                "create", "avd",
                "--name", request.Name,
                "--package", request.SystemImagePackage,
                "--device", request.DeviceProfileId,
            ],
            // Java resolves the home folder differently from the agent; make both use the same AVD home.
            new Dictionary<string, string> { ["ANDROID_AVD_HOME"] = avdHome },
            timeout,
            cancellationToken);

    /// <summary>Maps a failed run to an error code using the messages avdmanager prints (it always exits with 1).</summary>
    public static (AvdErrorCode Code, string Message) Classify(CommandResult result)
    {
        var text = result.Error + "\n" + result.Output;
        return result.ExitCode switch
        {
            IProcessRunner.TimedOutExitCode => (AvdErrorCode.TimedOut, "avdmanager did not finish in time and was stopped."),
            IProcessRunner.NotStartedExitCode => (AvdErrorCode.ToolStartFailed, "Java could not be started."),
            _ when Has("already exists") => (AvdErrorCode.AlreadyExists, "An AVD with this name already exists."),
            _ when Has("Package path is not valid") =>
                (AvdErrorCode.SystemImageNotInstalled, "avdmanager does not recognise the system image."),
            _ when Has("No device found matching") =>
                (AvdErrorCode.DeviceDefinitionNotFound, "The installed command-line tools do not know this device. Update cmdline-tools."),
            _ when Has("UnsupportedClassVersionError") =>
                (AvdErrorCode.JavaNotFound, "The installed Java version is too old for the Android command-line tools."),
            _ => (AvdErrorCode.ToolFailed, $"avdmanager failed with exit code {result.ExitCode}."),
        };

        bool Has(string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
