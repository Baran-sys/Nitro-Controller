using System;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    internal Func<TuningConfig, DriverTuningResult>? StaticCpuLimitsRestorer { get; set; }

    // DriverTuningExecutor replaces the hardware in tests, so what this driver can do does not apply there.
    private bool AreCpuLimitsUnsupported => DriverTuningExecutor is null && CpuVendorHelper.IsAmd;
    private bool IsGpuProfileWriteUnsupported => DriverTuningExecutor is null
        && CpuDriverRuntime.Backend is ICpuDriverBackend { SupportsPhysicalMemory: false };

    /// <summary>
    /// Clears the CPU limits that the previous mode left in the CPU. The firmware reloads its own limits on a
    /// mode change but not this register, so Turbo would otherwise keep the low limits set for Quiet.
    /// </summary>
    private DriverTuningResult RestoreStaticCpuLimits(TuningConfig tuning)
    {
        if (StaticCpuLimitsRestorer is not null) return StaticCpuLimitsRestorer(tuning);
        var cpu = CpuDriverRuntime.PowerLimitsIfInitialized;
        if (cpu is not { HasCustomMsrLimits: true }) return new(true, string.Empty);
        if (tuning.FactoryStaticCpuPl1Watts is not int pl1 || tuning.FactoryStaticCpuPl2Watts is not int pl2)
            return new(false, "The CPU limits of the previous mode are still active: no calibrated values to go back to.");
        int tau = tuning.FactoryDefaults?.GetValueOrDefault("Balanced")?.TauSeconds ?? CpuPowerLimitConfiguration.FactoryTauSeconds;
        bool restored = cpu.TryRestoreStaticMsrLimits(pl1, pl2, tau, out string status);
        AppLogger.Log($"[Tuning] {status}");
        return restored ? new(true, status) : new(false, $"The CPU limits of the previous mode are still active: {status}");
    }

    private async Task RestoreStaticCpuLimitsAfterDisableAsync()
    {
        if (StaticCpuLimitsRestorer is null
            && CpuDriverRuntime.PowerLimitsIfInitialized is not { HasCustomMsrLimits: true }) return;
        if (!await TryEnterModeSwitchGateAsync()) return;
        try
        {
            if (IsHardwareTuningEnabled) return;
            var tuning = TuningStore.GetCurrent().Tuning;
            var result = await Task.Run(() => RestoreStaticCpuLimits(tuning));
            if (!result.Success) DiagnosticMessage = result.Status;
        }
        catch (Exception ex) { AppLogger.Error($"[Tuning] Could not clear CPU limits: {ex.Message}"); }
        finally { ExitModeSwitchGate(); }
    }
}
