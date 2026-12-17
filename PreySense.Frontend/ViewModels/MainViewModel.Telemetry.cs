using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PreySense.Battery;
using PreySense.Core.Services;
using PreySense.Frontend.Services;

namespace PreySense.Frontend.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string _cpuTemperatureText = "N/A";
    [ObservableProperty] private string _gpuTemperatureText = "N/A";
    [ObservableProperty] private double _cpuTempProgress = 0;
    [ObservableProperty] private int _cpuTempSeverity = -1;
    [ObservableProperty] private double _gpuTempProgress = 0;
    [ObservableProperty] private int _gpuTempSeverity = -1;
    [ObservableProperty] private string _cpuFanText = "N/A";
    [ObservableProperty] private string _gpuFanText = "N/A";
    [ObservableProperty] private string _activeGpuDisplayMode = "N/A";
    [ObservableProperty] private string _batteryPowerText = "N/A";
    [ObservableProperty] private string _batteryStateText = "N/A";
    [ObservableProperty] private string _batteryStatusSummaryText = "N/A";
    [ObservableProperty] private BatteryPowerState _batteryPowerState = BatteryPowerState.Unavailable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHybridDrainWarning))]
    private string _hybridDrainWarningText = string.Empty;
    public bool HasHybridDrainWarning => !string.IsNullOrEmpty(HybridDrainWarningText);
    private readonly HybridDrainMonitor _hybridDrainMonitor = new();

    [RelayCommand]
    public async Task MitigateHybridDrainAsync()
    {
        if (_disposed) return;
        byte targetMode = ActivePowerMode switch
        {
            0x05 => ResolveSupportedPowerMode(0x01), // Turbo -> Balanced
            0x04 => ResolveSupportedPowerMode(0x01), // Performance -> Balanced
            _ => ResolveSupportedPowerMode(0x00, preferLowest: true) // Balanced -> Quiet/lowest
        };
        HybridDrainWarningText = string.Empty;
        _hybridDrainMonitor.Reset();
        await SetModeAsync(targetMode.ToString());
        DiagnosticMessage = $"Hybrid drain mitigated: switched to {PowerModeName} to reduce AC adapter load.";
    }

    [RelayCommand]
    public void DismissHybridDrainWarning()
    {
        HybridDrainWarningText = string.Empty;
    }
    private volatile bool _mainWindowTelemetryVisible;
    private int _mainWindowTelemetryRevision;

    internal void SetMainWindowTelemetryVisible(bool visible)
    {
        if (_disposed) visible = false;
        if (_mainWindowTelemetryVisible == visible) return;
        _mainWindowTelemetryVisible = visible;
        _mainWindowTelemetryRevision++;
        if (visible) TelemetryCoordinator.SnapshotAvailable += OnMainWindowTelemetrySnapshot;
        else TelemetryCoordinator.SnapshotAvailable -= OnMainWindowTelemetrySnapshot;
        TelemetryCoordinator.SetDemand(TelemetryDemand.MainWindow, visible);
        // Reopening waits for a new shared sample rather than displaying stale readings.
        CpuTemperatureText = GpuTemperatureText = CpuFanText = GpuFanText = ActiveGpuDisplayMode =
            BatteryPowerText = BatteryStateText = BatteryStatusSummaryText = "N/A";
        CpuTempProgress = GpuTempProgress = 0;
        CpuTempSeverity = GpuTempSeverity = -1;
        BatteryPowerState = BatteryPowerState.Unavailable;
    }

    private void OnMainWindowTelemetrySnapshot(TelemetrySnapshot snapshot)
    {
        if (!_mainWindowTelemetryVisible || _disposed || _dispatcher.HasShutdownStarted) return;
        int revision = _mainWindowTelemetryRevision;
        _dispatcher.BeginInvoke(() =>
        {
            if (revision == _mainWindowTelemetryRevision) ApplyMainWindowTelemetry(snapshot);
        });
    }

    internal void ApplyMainWindowTelemetry(TelemetrySnapshot snapshot)
    {
        if (!_mainWindowTelemetryVisible || _disposed) return;
        static string Format(int? value, string unit) => value is >= 0 ? $"{value}{unit}" : "N/A";
        static string FormatRpm(int? value, string previous) =>
            value is > 9500 ? previous : Format(value, " RPM");
        CpuTemperatureText = Format(snapshot.IsValid ? snapshot.CpuTemp : null, "°C");
        GpuTemperatureText = Format(snapshot.IsValid ? snapshot.GpuTemp : null, "°C");
        (CpuTempProgress, CpuTempSeverity) = ComputeThermalBar(snapshot.IsValid ? snapshot.CpuTemp : null, warmThresholdC: 68, hotThresholdC: 83, maxScaleC: 100);
        (GpuTempProgress, GpuTempSeverity) = ComputeThermalBar(snapshot.IsValid ? snapshot.GpuTemp : null, warmThresholdC: 65, hotThresholdC: 80, maxScaleC: 95);
        CpuFanText = FormatRpm(snapshot.IsValid ? snapshot.CpuRpm : null, CpuFanText);
        GpuFanText = FormatRpm(snapshot.IsValid ? snapshot.GpuRpm : null, GpuFanText);
        ActiveGpuDisplayMode = snapshot.IsValid && !string.IsNullOrWhiteSpace(snapshot.DisplayGpuName)
            ? snapshot.DisplayGpuName : "N/A";

        var battery = FormatBatteryTelemetry(snapshot.IsValid ? snapshot.BatteryPower : null);
        BatteryPowerText = battery.PowerText;
        BatteryStateText = battery.StateText;
        BatteryStatusSummaryText = battery.SummaryText;
        BatteryPowerState = battery.State;
        if (snapshot.IsValid && snapshot.BatteryPower is { } bpReading)
        {
            string? drainWarning = _hybridDrainMonitor.Update(bpReading, DateTimeOffset.UtcNow);
            if (!string.IsNullOrEmpty(drainWarning))
            {
                HybridDrainWarningText = drainWarning;
                DiagnosticMessage = drainWarning;
                AppLogger.Log($"[HybridDrain] {drainWarning}");
                Views.ModeToastWindow.ShowNotice(drainWarning, "ModeTurboBrush");
            }
            else if (!_hybridDrainMonitor.IsActivelyDrainingOnAc && !string.IsNullOrEmpty(HybridDrainWarningText))
            {
                HybridDrainWarningText = string.Empty;
            }
            UpdateBatteryCalibrationProgress(bpReading);
        }
        RetryGpuDiscoveryFromTelemetry(snapshot);
    }

    internal static (double Progress, int Severity) ComputeThermalBar(int? tempC, int warmThresholdC, int hotThresholdC, int maxScaleC)
    {
        if (tempC is not int t || t <= 0)
            return (0.0, -1);
        double progress = Math.Clamp((t - 25.0) / Math.Max(1.0, maxScaleC - 25.0) * 100.0, 4.0, 100.0);
        int severity = t >= hotThresholdC ? 2 : (t >= warmThresholdC ? 1 : 0);
        return (progress, severity);
    }

    internal static (string PowerText, string StateText, string SummaryText, BatteryPowerState State) FormatBatteryTelemetry(BatteryPowerReading? reading)
    {
        if (reading is not { } bp)
            return ("N/A", LocalizationService.Translate("Unavailable"), "N/A", BatteryPowerState.Unavailable);

        string powerText = bp.FormattedWatts;
        string stateText = bp.State switch
        {
            BatteryPowerState.Charging => LocalizationService.Translate("Charging"),
            BatteryPowerState.Discharging => LocalizationService.Translate("Discharging"),
            BatteryPowerState.DischargingOnAc => LocalizationService.Translate("Discharging on AC"),
            BatteryPowerState.Idle => LocalizationService.Translate("Idle"),
            _ => LocalizationService.Translate("Unavailable")
        };

        string summaryText;
        if (bp.BatteryPercent is float pct && !float.IsNaN(pct))
        {
            string pctText = $"{Math.Clamp((int)Math.Round(pct), 0, 100)}%";
            summaryText = bp.IsAcConnected ? $"{pctText} • AC" : pctText;
        }
        else if (bp.IsAcConnected)
        {
            summaryText = "AC";
        }
        else
        {
            summaryText = "N/A";
        }

        return (powerText, stateText, summaryText, bp.State);
    }
}
