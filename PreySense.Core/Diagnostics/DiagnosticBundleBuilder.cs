using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using PreySense.Core.Configuration;
using PreySense.Core.Services;

namespace PreySense.Core.Diagnostics;

public sealed record DiagnosticBundleResult(
    string ZipPath,
    IReadOnlyList<string> IncludedEntries);

/// <summary>
/// Packages fan telemetry CSV logs, debug.log, hardware diagnostics report, active configuration,
/// and detected external monitoring tools into a single shareable ZIP bundle.
/// </summary>
public static class DiagnosticBundleBuilder
{
    public static DiagnosticBundleResult CreateBundle(
        string outputZipPath,
        string? hardwareReport = null,
        string? fanLogPath = null,
        string? previousFanLogPath = null,
        string? debugLogPath = null,
        string? configPath = null,
        IReadOnlyList<string>? externalTools = null)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath))
            throw new ArgumentException("Output ZIP path cannot be empty.", nameof(outputZipPath));

        string fullOutputPath = Path.GetFullPath(outputZipPath);
        string? outputDir = Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        string resolvedFanLog = fanLogPath ?? FanDiagnosticLogger.Shared.LogFilePath;
        string resolvedPrevFanLog = previousFanLogPath ?? FanDiagnosticLogger.Shared.PreviousLogFilePath;
        string resolvedDebugLog = debugLogPath ?? AppLogger.LogPath;
        string resolvedConfigPath = configPath ?? ConfigurationService.Instance.ConfigPath;
        var tools = externalTools ?? ExternalMonitorDetector.GetRunningTools(forceRefresh: true);

        var included = new List<string>();
        string tempZipPath = fullOutputPath + ".tmp";
        if (File.Exists(tempZipPath))
            File.Delete(tempZipPath);

        try
        {
            using (var zip = ZipFile.Open(tempZipPath, ZipArchiveMode.Create))
            {
                // 1. Summary & External Tools
                var summary = new StringBuilder();
                summary.AppendLine("PreySense Diagnostic Bundle");
                summary.AppendLine($"Generated (UTC):   {DateTime.UtcNow:O}");
                summary.AppendLine($"Generated (Local): {DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz}");
                summary.AppendLine($"OS:                {Environment.OSVersion}");
                summary.AppendLine($"External Tools:    {(tools.Count == 0 ? "None detected" : string.Join(", ", tools))}");
                summary.AppendLine($"FanLog Path:       {resolvedFanLog} ({(File.Exists(resolvedFanLog) ? "present" : "missing")})");
                summary.AppendLine($"DebugLog Path:     {resolvedDebugLog} ({(File.Exists(resolvedDebugLog) ? "present" : "missing")})");
                summary.AppendLine($"Config Path:       {resolvedConfigPath} ({(File.Exists(resolvedConfigPath) ? "present" : "missing")})");
                AddTextEntry(zip, "summary.txt", summary.ToString());
                included.Add("summary.txt");

                // 2. Hardware / Model Report
                if (!string.IsNullOrWhiteSpace(hardwareReport))
                {
                    AddTextEntry(zip, "hardware-report.txt", hardwareReport);
                    included.Add("hardware-report.txt");
                }

                // 3. Active & rotated fanlog.csv
                if (TryAddFileShared(zip, resolvedFanLog, "fanlog.csv"))
                    included.Add("fanlog.csv");
                if (TryAddFileShared(zip, resolvedPrevFanLog, "fanlog.prev.csv"))
                    included.Add("fanlog.prev.csv");

                // 4. debug.log
                if (TryAddFileShared(zip, resolvedDebugLog, "debug.log"))
                    included.Add("debug.log");

                // 5. preysense.json
                if (TryAddFileShared(zip, resolvedConfigPath, "preysense.json"))
                    included.Add("preysense.json");
            }

            File.Move(tempZipPath, fullOutputPath, overwrite: true);
            return new DiagnosticBundleResult(fullOutputPath, included);
        }
        catch
        {
            try
            {
                if (File.Exists(tempZipPath))
                    File.Delete(tempZipPath);
            }
            catch { }
            throw;
        }
    }

    private static void AddTextEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static bool TryAddFileShared(ZipArchive zip, string sourcePath, string entryName)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return false;

        try
        {
            using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using var dest = entry.Open();
            source.CopyTo(dest);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
