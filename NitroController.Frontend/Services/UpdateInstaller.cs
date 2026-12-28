using System.IO;
using System.Security.Cryptography;

namespace NitroController.Frontend.Services;

/// <summary>File steps around replacing the running exe with a downloaded one.</summary>
internal static class UpdateInstaller
{
    internal const string BackupSuffix = ".old";
    private const string StagedPrefix = "NitroController.", StagedSuffix = ".staged.exe";

    internal static string StagedPathFor(string exePath, string fileToken) =>
        Path.Combine(Path.GetDirectoryName(exePath) ?? "", StagedPrefix + fileToken + StagedSuffix);

    /// <summary>
    /// A link, like the alias winget creates, must not be replaced: the real exe would stay old and the link be lost.
    /// </summary>
    internal static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Opens the file so that nobody can change or replace it while the stream is open, and returns it only
    /// if its contents match the checksum. A check on a closed file proves nothing about what is started later.
    /// </summary>
    internal static FileStream? OpenVerified(string path, string expectedSha256Hex)
    {
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expectedSha256Hex, StringComparison.OrdinalIgnoreCase))
                return stream;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLogger.Ignored(ex); }
        stream?.Dispose();
        return null;
    }

    /// <summary>Puts the previous exe back in place of a new one that cannot be used.</summary>
    internal static bool RestoreBackup(string exePath, out string error)
    {
        error = string.Empty;
        try
        {
            string backup = exePath + BackupSuffix;
            if (!File.Exists(backup))
            {
                error = "No previous version to go back to.";
                return false;
            }
            File.Move(backup, exePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"The previous version could not be put back; it is still next to the exe with the ending {BackupSuffix}: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Deletes the previous exe and downloads that were cut off. Call it only once this version has started:
    /// until then the previous exe is the way back. The old process may still be closing, so its file is retried.
    /// </summary>
    internal static async Task CleanUpLeftoversAsync(string? exePath, TimeSpan retryDelay, int attempts = 10)
    {
        string? folder = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(folder)) return;
        try
        {
            foreach (string staged in Directory.GetFiles(folder, "*" + StagedSuffix))
            {
                if (Path.GetFileName(staged).StartsWith(StagedPrefix, StringComparison.OrdinalIgnoreCase))
                    File.Delete(staged);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLogger.Ignored(ex); }

        string backup = exePath + BackupSuffix;
        for (int attempt = 1; File.Exists(backup); attempt++)
        {
            try
            {
                File.Delete(backup);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= attempts)
                {
                    AppLogger.Ignored(ex);
                    return;
                }
            }
            await Task.Delay(retryDelay).ConfigureAwait(false);
        }
    }
}
