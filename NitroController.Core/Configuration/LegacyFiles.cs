using System;
using System.IO;
using NitroController;

namespace NitroController.Core.Configuration;

/// <summary>
/// Carries files over from the time the app was called PreySense. The old file is copied, never
/// deleted, so the user can still go back to an older version.
/// </summary>
public static class LegacyFiles
{
    public const string ConfigFileName = "preysense.json";
    private const string AppDataFolder = "PreySense";

    /// <summary>
    /// Returns <paramref name="path"/>, after copying <paramref name="legacyPath"/> there if only the old file exists.
    /// Falls back to the old path if it cannot be copied, so existing settings are never lost.
    /// </summary>
    public static string Adopt(string path, string legacyPath)
    {
        if (File.Exists(path) || !File.Exists(legacyPath)) return path;
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.Copy(legacyPath, path, overwrite: false);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(path)) return path; // Another instance copied it first.
            AppLogger.Error($"Could not carry over '{legacyPath}': {ex.Message}");
            return legacyPath;
        }
    }

    /// <summary>Path of a file in this app's local data folder, carried over from the old folder if needed.</summary>
    public static string LocalAppData(string fileName)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Adopt(Path.Combine(root, "Nitro-Controller", fileName), Path.Combine(root, AppDataFolder, fileName));
    }
}
