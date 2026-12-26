using System.Runtime.InteropServices;

namespace NitroController.Frontend.Services;

internal static class StartupDiagnostics
{
    internal static string CreateReport(Exception exception)
    {
        AppLogger.Error($"Nitro-Controller {typeof(App).Assembly.GetName().Version} startup/application failure\n" +
            $"{RuntimeInformation.OSDescription}\n{RuntimeInformation.FrameworkDescription}\n{exception}");
        return "Nitro-Controller could not start.\n\n" + exception.Message + "\n\nError log: " + AppLogger.LogPath;
    }
}
