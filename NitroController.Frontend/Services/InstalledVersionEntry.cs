using System;
using System.IO;
using Microsoft.Win32;

namespace NitroController.Frontend.Services;

/// <summary>Setup writes its version to the Windows list of installed apps. An update from inside the app must keep it right.</summary>
internal static class InstalledVersionEntry
{
    /// <summary>AppId of installer\NitroController.iss with the ending that Inno Setup adds.</summary>
    internal const string KeyPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8D6B5F7A-9C3E-4A21-A01E-77F5C1E90A4B}_is1";

    internal static void Update(string? exePath, string version)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            Update(machine, KeyPath, exePath, version);
        }
        catch (Exception ex) { AppLogger.Ignored(ex); } // Only the displayed version is at stake.
    }

    /// <summary>Changes nothing for a portable copy, or for a copy other than the installed one.</summary>
    internal static bool Update(RegistryKey root, string keyPath, string? exePath, string version)
    {
        string? folder = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(folder)) return false;
        using (var entry = root.OpenSubKey(keyPath))
        {
            if (entry?.GetValue("InstallLocation") is not string installed || installed.Length == 0
                || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installed)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase)
                || entry.GetValue("DisplayVersion") as string == version) return false;
        }
        using var writable = root.OpenSubKey(keyPath, writable: true);
        writable?.SetValue("DisplayVersion", version);
        return writable is not null;
    }
}
