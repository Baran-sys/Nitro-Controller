using System;
using System.Threading;
using System.Threading.Tasks;
using NitroController.Battery;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    // A calibration or a one-time full charge takes hours and usually ends with the window closed to the tray,
    // where the main window telemetry that follows it is off. Without this check nothing would notice the end:
    // the laptop would stay awake and the battery would stay without its 80% limit.
    private static readonly TimeSpan BatteryWatchInterval = TimeSpan.FromSeconds(30);
    private Timer? _batteryWatchTimer;
    private BatteryPowerReader? _batteryWatchReader;
    private int _batteryWatchBusy;
    internal Func<BatteryPowerReading>? BatteryWatchReading { get; set; }

    internal bool IsBatteryWatchActive => _batteryWatchTimer is not null;

    partial void OnIsBatteryCalibrationRunningChanged(bool value) => UpdateBatteryWatch();
    partial void OnIsOneTimeFullChargeActiveChanged(bool value) => UpdateBatteryWatch();

    private void UpdateBatteryWatch()
    {
        bool needed = !_disposed && (IsBatteryCalibrationRunning || IsOneTimeFullChargeActive);
        if (needed)
        {
            _batteryWatchTimer ??= new Timer(_ => _ = Task.Run(CheckBatteryCycleInBackground), null,
                BatteryWatchInterval, BatteryWatchInterval);
            return;
        }
        Interlocked.Exchange(ref _batteryWatchTimer, null)?.Dispose();
        Interlocked.Exchange(ref _batteryWatchReader, null)?.Dispose();
    }

    private void CheckBatteryCycleInBackground()
    {
        // While the main window is visible, its telemetry already does this.
        if (_disposed || _mainWindowTelemetryVisible || _dispatcher.HasShutdownStarted) return;
        if (Interlocked.Exchange(ref _batteryWatchBusy, 1) != 0) return;
        try
        {
            var reading = BatteryWatchReading?.Invoke() ?? (_batteryWatchReader ??= new BatteryPowerReader()).Read();
            _dispatcher.BeginInvoke(() => ApplyBatteryWatchReading(reading));
        }
        catch (Exception ex) { AppLogger.Log($"Battery cycle check failed: {ex.Message}"); }
        finally { Volatile.Write(ref _batteryWatchBusy, 0); }
    }

    internal void ApplyBatteryWatchReading(BatteryPowerReading reading)
    {
        if (_disposed || _mainWindowTelemetryVisible) return;
        // Without a battery percentage and state the reading may be a failed one that also says "not on AC".
        if (!reading.HasBattery || reading.BatteryPercent is null) return;
        UpdateBatteryCalibrationProgress(reading);
        CheckOneTimeFullChargeAutoReset(reading);
    }

    /// <summary>The preference is saved before the firmware answers, so put it back when the firmware refuses.</summary>
    private async Task ReportBatteryLimitFailureAsync()
    {
        bool previous = IsBatteryLimitEnabled;
        try
        {
            await Task.Run(() => NitroController.Core.Configuration.ConfigurationService.Instance.Update(
                cfg => cfg.Battery.ChargeLimitEnabled = previous));
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
        // The switch has already moved. Raise the unchanged values again so it moves back.
        OnPropertyChanged(nameof(IsBatteryLimitEnabled));
        OnPropertyChanged(nameof(BatteryLimitPercent));
        DiagnosticMessage = LocalizationService.Translate("Could not update battery charge limit.");
    }
}
