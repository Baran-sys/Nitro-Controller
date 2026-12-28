using System.IO;

namespace NitroController.Frontend.Services;

/// <summary>
/// The single-file exe unpacks its DLLs before it runs and reuses files it already finds there without
/// checking their contents. By default that place is the temp folder, which for the SYSTEM boot task is
/// C:\Windows\Temp, where every user can create folders. The task therefore unpacks next to the installed exe.
/// </summary>
internal static class BootRuntimeCache
{
    internal const string FolderName = "Nitro-Controller.runtime";
    private const string UnpackFolderVariable = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    internal static string FolderFor(string exePath) => Path.Combine(Path.GetDirectoryName(exePath) ?? "", FolderName);

    /// <summary>cmd.exe would expand a percent sign or end the quoted text at a quote.</summary>
    internal static bool CanBeLaunched(string exePath) => exePath.IndexOfAny(['%', '"']) < 0;

    /// <summary>Arguments for cmd.exe, because a scheduled task cannot set an environment variable itself.</summary>
    internal static string BuildCommandLine(string exePath, string arguments) =>
        $"/d /v:off /s /c \"set \"{UnpackFolderVariable}={FolderFor(exePath)}\"&& \"{exePath}\" {arguments}\"";

    /// <summary>Removes the unpacked files of earlier versions; the ones this process runs from stay.</summary>
    internal static void RemoveOlderVersions(string? exePath, string runningFrom)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath)) return;
            string current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runningFrom));
            // Layout: <cache>\<exe name>\<version id>
            string? versions = Path.GetDirectoryName(current);
            if (versions is null || !string.Equals(Path.GetDirectoryName(versions), FolderFor(exePath), StringComparison.OrdinalIgnoreCase))
                return;
            foreach (string folder in Directory.GetDirectories(versions))
            {
                if (!string.Equals(folder, current, StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    internal static void Remove(string exePath)
    {
        try
        {
            string folder = FolderFor(exePath);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }
}
