using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NitroController.Core.Hardware;

namespace NitroController.Core.Diagnostics;

/// <summary>
/// Builds a sanitized, ready-to-paste GitHub Issue Markdown diagnostic report
/// combining system summary, startup device verification checks, and recent
/// <c>[AutoAdapt]</c> log lines.
/// </summary>
public static class GitHubIssueReportBuilder
{
    private const int MaxAutoAdaptLines = 50;

    public static string BuildMarkdown(
        string appVersion,
        string modelName,
        string? biosVersion,
        string? ecVersion,
        DeviceVerificationResult? verification,
        IEnumerable<string>? recentAutoAdaptLines = null,
        string? fanLogSummary = null)
    {
        var sb = new StringBuilder(1024);

        string safeAppVersion = SanitizeCell(appVersion, "Unknown");
        string safeModel = SanitizeCell(modelName, "Unknown");
        string safeBios = SanitizeCell(biosVersion, "Unknown");
        string safeEc = SanitizeCell(ecVersion, "Unknown");
        string safeProfile = SanitizeCell(verification?.FirmwareProfileName, "Unknown");
        string safeModePolicy = HardwareSecurityPolicy.IsAntiCheatSafeMode
            ? "Enabled (Pure Userspace)"
            : "Disabled (Standard)";

        sb.AppendLine("## Nitro-Controller Diagnostic Report");
        sb.AppendLine();
        sb.AppendLine("### System Summary");
        sb.AppendLine("| Field | Value |");
        sb.AppendLine("| --- | --- |");
        sb.AppendLine($"| App Version | {safeAppVersion} |");
        sb.AppendLine($"| Device Model | {safeModel} |");
        sb.AppendLine($"| BIOS Version | {safeBios} |");
        sb.AppendLine($"| EC Version | {safeEc} |");
        sb.AppendLine($"| Firmware Profile | {safeProfile} |");
        sb.AppendLine($"| Anti-Cheat Safe Mode | {safeModePolicy} |");
        sb.AppendLine($"| OS | {SanitizeCell(Environment.OSVersion.VersionString, "Windows")} |");

        if (!string.IsNullOrWhiteSpace(verification?.HardwareFingerprint))
            sb.AppendLine($"| Hardware Fingerprint | `{SanitizeCell(verification.HardwareFingerprint, "unknown")}` |");

        sb.AppendLine();
        sb.AppendLine("### Device Startup Verification");
        if (verification is not null && verification.Checks.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(verification.SummaryLine))
            {
                sb.AppendLine($"> {SanitizeInline(verification.SummaryLine)}");
                sb.AppendLine();
            }

            foreach (var check in verification.Checks)
            {
                string checkbox = check.Status == VerificationCheckStatus.Ok ? "x" : " ";
                string badge = check.Status switch
                {
                    VerificationCheckStatus.Ok => "[PASS]",
                    VerificationCheckStatus.Warning => "[WARN]",
                    VerificationCheckStatus.Unsupported => "[FAIL/UNSUPPORTED]",
                    _ => "[FAIL]"
                };
                string feature = SanitizeInline(check.Feature);
                string detail = SanitizeInline(check.Detail);
                sb.AppendLine($"- [{checkbox}] **{badge}** `{feature}`: {detail}");
            }
        }
        else
        {
            sb.AppendLine("_Device startup verification results are not available._");
        }

        sb.AppendLine();
        sb.AppendLine("### Recent `[AutoAdapt]` Logs");
        var sanitizedLines = (recentAutoAdaptLines ?? [])
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .TakeLast(MaxAutoAdaptLines)
            .Select(l => DiagnosticReportSanitizer.Sanitize(l).TrimEnd())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (sanitizedLines.Count > 0)
        {
            sb.AppendLine("```text");
            foreach (string line in sanitizedLines)
                sb.AppendLine(line);
            sb.AppendLine("```");
        }
        else
        {
            sb.AppendLine("_No recent `[AutoAdapt]` log lines captured._");
        }

        if (!string.IsNullOrWhiteSpace(fanLogSummary))
        {
            sb.AppendLine();
            sb.AppendLine("### Fan Log Summary");
            sb.AppendLine("```text");
            sb.AppendLine(fanLogSummary.Trim());
            sb.AppendLine("```");
        }

        sb.AppendLine();
        sb.AppendLine("### Steps to Reproduce");
        sb.AppendLine("1. ");
        sb.AppendLine("2. ");
        sb.AppendLine("3. ");
        sb.AppendLine();
        sb.AppendLine("### Expected Behavior");
        sb.AppendLine("<!-- Describe what you expected to happen -->");
        sb.AppendLine();
        sb.AppendLine("### Actual Behavior");
        sb.AppendLine("<!-- Describe what actually happened -->");

        return sb.ToString();
    }

    private static string SanitizeCell(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        string sanitized = DiagnosticReportSanitizer.Sanitize(value.Trim());
        return string.IsNullOrWhiteSpace(sanitized)
            ? fallback
            : sanitized.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }

    private static string SanitizeInline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return DiagnosticReportSanitizer.Sanitize(value.Trim())
            .Replace("\r", " ")
            .Replace("\n", " ");
    }
}
