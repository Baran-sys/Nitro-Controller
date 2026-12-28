namespace NitroController.Core.Services;

/// <summary>
/// Decides how parsed CLI commands are executed. A running app instance always owns the hardware, so commands
/// go to it over IPC; direct hardware access is used only when no instance exists.
/// </summary>
public static class CliCommandRunner
{
    public const int ExitOk = 0;
    public const int ExitCommandFailed = 1;
    public const int ExitAppUnavailable = 2;

    public static bool CanRunHeadless(CliCommand command) => command.Kind switch
    {
        CliCommandKind.SetMode or CliCommandKind.SetBatteryLimit => true,
        // Custom curves need the app's control loop; Auto and Max are plain firmware modes.
        CliCommandKind.SetFan => command.Value is "Auto" or "Max",
        _ => false
    };

    public static (int ExitCode, string Output) Run(
        IReadOnlyList<CliCommand> commands,
        bool appRunning,
        Func<CliCommand, (bool Connected, string Response)> sendToApp,
        Func<CliCommand, string> runHeadless)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(sendToApp);
        ArgumentNullException.ThrowIfNull(runHeadless);

        if (commands.Any(c => c.Kind == CliCommandKind.Help))
            return (ExitOk, CliCommandParser.GetHelpText());

        // Validate everything first so a typo never leaves a combined command half applied.
        if (commands.FirstOrDefault(c => c.Kind == CliCommandKind.Invalid) is { } invalid)
            return (ExitCommandFailed, $"{invalid.Error}\n\n{CliCommandParser.GetHelpText()}");

        if (!appRunning && commands.FirstOrDefault(c => !CanRunHeadless(c)) is { } needsApp)
            return (ExitAppUnavailable, $"ERROR: {Describe(needsApp)} requires Nitro-Controller to be running.");

        int exitCode = ExitOk;
        List<string> output = [];
        foreach (CliCommand command in commands)
        {
            string response;
            if (appRunning)
            {
                (bool connected, response) = sendToApp(command);
                if (!connected)
                {
                    // Never fall back to direct hardware access here: it would fight the running instance.
                    output.Add("ERROR: Nitro-Controller is running but did not accept the command.");
                    return (ExitAppUnavailable, string.Join('\n', output));
                }
            }
            else
            {
                try { response = runHeadless(command); }
                catch (Exception ex) { response = $"ERROR: {ex.Message}"; }
            }

            output.Add(response);
            if (response.StartsWith("ERROR", StringComparison.Ordinal))
                exitCode = ExitCommandFailed;
        }

        return (exitCode, string.Join('\n', output));
    }

    private static string Describe(CliCommand command) => command.Kind switch
    {
        CliCommandKind.Status => "--status",
        CliCommandKind.SetFan => $"--fan {command.Value?.ToLowerInvariant()}",
        CliCommandKind.SetRgb => "--rgb",
        CliCommandKind.SetBrightness => "--brightness",
        CliCommandKind.SetSafeMode => "--safe-mode",
        CliCommandKind.Exit => "--exit",
        _ => command.Kind.ToString()
    };
}
