using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Core.Diagnostics;

public enum VerificationCheckStatus
{
    Ok = 0,
    Warning = 1,
    Unsupported = 2
}

public sealed record DeviceFeatureCheck(
    string Feature,
    VerificationCheckStatus Status,
    string Detail);

public sealed record DeviceStartupCheckInput(
    string ModelName,
    string BaseBoardProduct,
    string BiosVersion,
    string EcVersion,
    bool WmiApgeSubscribed,
    bool WmiGenericSubscribed,
    int HidModeKeyReaders,
    bool KeyboardHookInstalled,
    bool IsRgbSupported,
    bool HasFanCalibration,
    string? PreviousHardwareFingerprint,
    IReadOnlyList<string>? RunningConflictingServices = null);

public sealed record DeviceVerificationResult(
    string HardwareFingerprint,
    string ModelName,
    string FirmwareProfileName,
    bool IsFirstRunOrHardwareChanged,
    IReadOnlyList<DeviceFeatureCheck> Checks,
    string SummaryLine,
    string DetailedLogReport)
{
    public bool AllCoreChecksPassed =>
        Checks.All(c => c.Status != VerificationCheckStatus.Warning);
}

/// <summary>
/// Non-intrusive startup hardware identification and feature self-verification.
/// Runs on first launch (or hardware/BIOS change) and on startup to confirm that
/// power modes, fan control, physical Mode/Turbo key channels, keyboard lighting,
/// display/MUX, and battery control are healthy on the detected Acer device.
/// </summary>
public static class DeviceStartupVerifier
{
    public static string BuildHardwareFingerprint(
        string? modelName,
        string? baseBoardProduct,
        string? biosVersion,
        string? ecVersion)
    {
        static string Clean(string? s) => string.IsNullOrWhiteSpace(s) ? "unknown" : s.Trim();
        return $"{Clean(modelName)}|{Clean(baseBoardProduct)}|{Clean(biosVersion)}|{Clean(ecVersion)}";
    }

    public static DeviceVerificationResult Verify(
        IHardwareService hardware,
        DeviceStartupCheckInput input)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(input);

        string modelDisplay = string.IsNullOrWhiteSpace(input.ModelName) ? "Unknown Acer Device" : input.ModelName.Trim();
        string fingerprint = BuildHardwareFingerprint(input.ModelName, input.BaseBoardProduct, input.BiosVersion, input.EcVersion);
        bool isFirstOrChanged = !string.Equals(
            input.PreviousHardwareFingerprint?.Trim(),
            fingerprint,
            StringComparison.OrdinalIgnoreCase);

        var fwProfile = AcerFirmwareProfile.For(input.ModelName, input.BiosVersion, ecHidPresent: input.HidModeKeyReaders > 0);
        string fwProfileName = fwProfile.ModelCode is not null
            ? $"{fwProfile.ModelCode}{(fwProfile.IsDynamicallyDetected ? " [Auto]" : "")} ({(fwProfile.FixedFanSpeeds ? "FixedDuty" : "BoostOverAuto")})"
            : "Generic (BoostOverAuto)";

        var checks = new List<DeviceFeatureCheck>(7);

        // 1. Power Modes
        try
        {
            var supported = hardware.GetSupportedPowerModes();
            bool hasMode = hardware.TryGetPowerMode(out byte activeMode);
            if (supported.Count > 0 && hasMode)
            {
                string activeName = ProfileManager.IsSupportedMode(activeMode)
                    ? ProfileManager.ModeToProfileName(activeMode)
                    : $"0x{activeMode:X2}";
                checks.Add(new DeviceFeatureCheck(
                    "PowerModes",
                    VerificationCheckStatus.Ok,
                    $"{supported.Count} modes supported, active={activeName}"));
            }
            else if (supported.Count > 0)
            {
                checks.Add(new DeviceFeatureCheck(
                    "PowerModes",
                    VerificationCheckStatus.Warning,
                    $"{supported.Count} modes reported, active mode readback unavailable"));
            }
            else
            {
                checks.Add(new DeviceFeatureCheck(
                    "PowerModes",
                    VerificationCheckStatus.Warning,
                    "No supported power modes detected"));
            }
        }
        catch (Exception ex)
        {
            checks.Add(new DeviceFeatureCheck("PowerModes", VerificationCheckStatus.Warning, $"Probe failed: {ex.Message}"));
        }

        // 2. Physical Mode / Turbo Key & Hotkeys
        var activeChannels = new List<string>(4);
        if (input.WmiApgeSubscribed) activeChannels.Add("WMI:APGeEvent");
        if (input.WmiGenericSubscribed) activeChannels.Add("WMI:AcerGenericEvent");
        if (input.HidModeKeyReaders > 0) activeChannels.Add($"HID({input.HidModeKeyReaders})");
        if (input.KeyboardHookInstalled) activeChannels.Add("KeyboardHook");

        if (activeChannels.Count > 0)
        {
            checks.Add(new DeviceFeatureCheck(
                "ModeKey",
                VerificationCheckStatus.Ok,
                $"Active listeners: {string.Join(", ", activeChannels)}"));
        }
        else
        {
            checks.Add(new DeviceFeatureCheck(
                "ModeKey",
                VerificationCheckStatus.Warning,
                "No WMI, HID, or KeyboardHook listener active for physical Mode/Turbo key"));
        }

        // 3. Fan Control & Thermal Limits
        try
        {
            var limits = hardware.GetThermalLimits();
            string ecMode = hardware.IsDirectEcFanControlSupported
                ? "Direct-EC + WMI"
                : "WMI Closed-Loop";
            string calState = input.HasFanCalibration ? "calibrated" : "uncalibrated";
            checks.Add(new DeviceFeatureCheck(
                "FanControl",
                VerificationCheckStatus.Ok,
                $"{ecMode}, {calState}, limits CPU {limits.CpuLimitC}°C / GPU {limits.GpuLimitC}°C"));
        }
        catch (Exception ex)
        {
            checks.Add(new DeviceFeatureCheck("FanControl", VerificationCheckStatus.Warning, $"Probe failed: {ex.Message}"));
        }

        // 4. Keyboard / RGB Lighting
        checks.Add(new DeviceFeatureCheck(
            "KeyboardLighting",
            input.IsRgbSupported ? VerificationCheckStatus.Ok : VerificationCheckStatus.Unsupported,
            input.IsRgbSupported ? "RGB lighting backend ready" : "No RGB lighting controller detected"));

        // 5. Display & GPU MUX
        try
        {
            var rates = hardware.GetSupportedRefreshRates();
            int? mux = hardware.GetGpuMuxMode();
            string muxText = hardware.IsDdsAvailable
                ? "DDS"
                : (mux is 0 or 1 or 2 ? $"Firmware MUX ({mux})" : "Standard");
            string rateText = rates.Count > 0 ? $"{rates.Count} refresh rates" : "default rate";
            checks.Add(new DeviceFeatureCheck(
                "DisplayAndMux",
                VerificationCheckStatus.Ok,
                $"{rateText}, {muxText}"));
        }
        catch (Exception ex)
        {
            checks.Add(new DeviceFeatureCheck("DisplayAndMux", VerificationCheckStatus.Warning, $"Probe failed: {ex.Message}"));
        }

        // 6. Battery Control
        try
        {
            int limit = hardware.GetBatteryChargeLimit();
            checks.Add(new DeviceFeatureCheck(
                "BatteryControl",
                limit >= 0 ? VerificationCheckStatus.Ok : VerificationCheckStatus.Unsupported,
                limit >= 0 ? $"Charge limit readable (state={limit})" : "Battery charge limit not exposed"));
        }
        catch (Exception ex)
        {
            checks.Add(new DeviceFeatureCheck("BatteryControl", VerificationCheckStatus.Warning, $"Probe failed: {ex.Message}"));
        }

        // 7. Conflicting Acer Vendor Services
        var conflicts = input.RunningConflictingServices?
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (conflicts is { Count: > 0 })
        {
            checks.Add(new DeviceFeatureCheck(
                "VendorServiceConflict",
                VerificationCheckStatus.Warning,
                $"Conflicting Acer services running: {string.Join(", ", conflicts)} (may contend for EC/ModeKey/RGB)"));
        }
        else
        {
            checks.Add(new DeviceFeatureCheck(
                "VendorServiceConflict",
                VerificationCheckStatus.Ok,
                "No conflicting Acer vendor services detected"));
        }

        int okCount = checks.Count(c => c.Status == VerificationCheckStatus.Ok);
        int warnCount = checks.Count(c => c.Status == VerificationCheckStatus.Warning);
        string summaryLine = warnCount == 0
            ? $"{modelDisplay} verified ({okCount}/{checks.Count} features active, profile: {fwProfileName})"
            : $"{modelDisplay} verified with {warnCount} warning(s) ({okCount}/{checks.Count} features active, profile: {fwProfileName})";

        var sb = new StringBuilder(512);
        sb.AppendLine($"[DeviceVerify] {(isFirstOrChanged ? "First-run / new device detected" : "Startup check")}: {summaryLine}");
        sb.AppendLine($"[DeviceVerify] Fingerprint: {fingerprint}");
        foreach (var check in checks)
            sb.AppendLine($"[DeviceVerify]   - {check.Feature}: {check.Status} ({check.Detail})");

        return new DeviceVerificationResult(
            HardwareFingerprint: fingerprint,
            ModelName: modelDisplay,
            FirmwareProfileName: fwProfileName,
            IsFirstRunOrHardwareChanged: isFirstOrChanged,
            Checks: checks,
            SummaryLine: summaryLine,
            DetailedLogReport: sb.ToString().TrimEnd());
    }
}
