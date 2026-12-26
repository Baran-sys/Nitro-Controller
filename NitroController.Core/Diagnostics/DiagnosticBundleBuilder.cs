using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using NitroController.Core.Configuration;
using NitroController.Core.Services;

namespace NitroController.Core.Diagnostics;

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
        IReadOnlyList<string>? externalTools = null,
        string? previousDebugLogPath = null,
        DeviceVerificationResult? deviceVerification = null)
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
        string resolvedPrevDebugLog = previousDebugLogPath
            ?? (debugLogPath is not null
                ? ResolvePreviousLogPath(debugLogPath)
                : AppLogger.PreviousLogPath);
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
                summary.AppendLine("Nitro-Controller Diagnostic Bundle");
                summary.AppendLine($"Generated (UTC):   {DateTime.UtcNow:O}");
                summary.AppendLine($"Generated (Local): {DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz}");
                summary.AppendLine($"OS:                {Environment.OSVersion}");
                summary.AppendLine($"External Tools:    {(tools.Count == 0 ? "None detected" : string.Join(", ", tools))}");
                summary.AppendLine($"FanLog Path:       {resolvedFanLog} ({(File.Exists(resolvedFanLog) ? "present" : "missing")})");
                summary.AppendLine($"DebugLog Path:     {resolvedDebugLog} ({(File.Exists(resolvedDebugLog) ? "present" : "missing")})");
                summary.AppendLine($"PrevDebugLog Path: {resolvedPrevDebugLog} ({(File.Exists(resolvedPrevDebugLog) ? "present" : "missing")})");
                summary.AppendLine($"Config Path:       {resolvedConfigPath} ({(File.Exists(resolvedConfigPath) ? "present" : "missing")})");
                if (deviceVerification is not null)
                {
                    summary.AppendLine($"Device Verify:     {deviceVerification.SummaryLine}");
                    summary.AppendLine($"Hardware ID:       {deviceVerification.HardwareFingerprint}");
                }
                AddTextEntry(zip, "summary.txt", summary.ToString());
                included.Add("summary.txt");

                // 2. Hardware / Model Report
                if (!string.IsNullOrWhiteSpace(hardwareReport))
                {
                    AddTextEntry(zip, "hardware-report.txt", hardwareReport);
                    included.Add("hardware-report.txt");
                }

                // 2b. Startup Device Verification Report
                if (deviceVerification is not null)
                {
                    AddTextEntry(zip, "device-verification.txt", FormatDeviceVerificationReport(deviceVerification));
                    included.Add("device-verification.txt");
                }

                // 3. Active & rotated fanlog.csv
                if (TryAddFileShared(zip, resolvedFanLog, "fanlog.csv"))
                    included.Add("fanlog.csv");
                if (TryAddFileShared(zip, resolvedPrevFanLog, "fanlog.prev.csv"))
                    included.Add("fanlog.prev.csv");

                // 4. Active & rotated debug.log
                if (TryAddFileShared(zip, resolvedDebugLog, "debug.log"))
                    included.Add("debug.log");
                if (TryAddFileShared(zip, resolvedPrevDebugLog, "debug.prev.log"))
                    included.Add("debug.prev.log");

                // 5. nitro-controller.json
                if (TryAddFileShared(zip, resolvedConfigPath, "nitro-controller.json"))
                    included.Add("nitro-controller.json");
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
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            throw;
        }
    }

    private static string ResolvePreviousLogPath(string logPath)
    {
        string dir = Path.GetDirectoryName(logPath) ?? AppDomain.CurrentDomain.BaseDirectory;
        string name = Path.GetFileNameWithoutExtension(logPath);
        string ext = Path.GetExtension(logPath);
        if (string.IsNullOrEmpty(ext)) ext = ".log";
        return Path.Combine(dir, $"{name}.prev{ext}");
    }

    private static string FormatDeviceVerificationReport(DeviceVerificationResult verification)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("=== Nitro-Controller Startup Device Verification ===");
        sb.AppendLine($"Model:            {verification.ModelName}");
        sb.AppendLine($"Firmware Profile: {verification.FirmwareProfileName}");
        sb.AppendLine($"Fingerprint:      {verification.HardwareFingerprint}");
        sb.AppendLine($"First/Changed:    {verification.IsFirstRunOrHardwareChanged}");
        sb.AppendLine($"Core Checks OK:   {verification.AllCoreChecksPassed}");
        sb.AppendLine($"Summary:          {verification.SummaryLine}");
        sb.AppendLine();
        sb.AppendLine("--- Feature Checks ---");
        foreach (var check in verification.Checks)
        {
            sb.AppendLine($"- {check.Feature}: {check.Status} ({check.Detail})");
        }
        return DiagnosticReportSanitizer.Sanitize(sb.ToString());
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
