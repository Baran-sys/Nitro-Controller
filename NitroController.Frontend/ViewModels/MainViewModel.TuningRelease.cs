using System;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Core.Driver;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    // One bit per power mode: limits this run wrote, also when they were only applied and never saved.
    private int _cpuLimitsWrittenModes;
    private int _gpuLimitsWrittenModes;

    private static bool HasMode(int modes, byte mode) => (modes & (1 << mode)) != 0;

    /// <summary>
    /// Selects the mode. The firmware then loads its own CPU limits, but keeps the GPU limits this app put into its
    /// table, so those are set back to the laptop's own values first.
    /// </summary>
    private bool SelectModeWithOwnGpuLimits(byte mode, TuningConfig tuning, bool gpuLimitsWereOn)
    {
        if (gpuLimitsWereOn && IsGpuProfileTuningAvailable && !IsGpuProfileWriteUnsupported
            && tuning.FactoryDefaults.GetValueOrDefault(NitroController.Mode.ProfileManager.ModeToProfileName(mode)) is { HasGpuLimitValues: true } own)
        {
            var result = ExecuteDriverTuning(new DriverTuningRequest(mode, 0, 0, 0,
                new GpuPowerOffsets(own.GpuDeltaWatts!.Value, own.GpuDynamicBoostWatts!.Value, own.PlatformPowerOffsetWatts!.Value),
                ApplyCpuLimits: false));
            if (result.Success)
            {
                _gpuLimitsWrittenModes &= ~(1 << mode);
                return true;
            }
            AppLogger.Error($"[Tuning] The laptop's own GPU limits could not be set again: {result.Status}");
            return false;
        }
        return _hw.SetPowerMode(mode);
    }

    /// <summary>
    /// Undoes limits of the active mode whose switch is now off. Without this they stayed in the hardware until the
    /// next mode change or restart. <c>ModeSelected</c> says that the firmware has taken the fans back.
    /// </summary>
    internal (DriverTuningResult Result, bool ModeSelected) ReleaseSwitchedOffLimits(
        byte mode, bool keepCpuLimits, bool keepGpuLimits, bool keepProchot)
    {
        if (mode != ActivePowerMode || !NitroController.Mode.ProfileManager.IsSupportedMode(mode)) return (new(true, string.Empty), false);
        var tuning = (TuningConfigurationReader?.Invoke() ?? TuningStore.GetCurrent()).Tuning;
        var saved = ProfileForMode(tuning, mode);
        bool cpuOff = !keepCpuLimits && !AreCpuLimitsUnsupported && !IsCpuLimitsManagedElsewhere && (saved.ApplyCpuLimits || HasMode(_cpuLimitsWrittenModes, mode));
        bool gpuOff = !keepGpuLimits && (saved.ApplyGpuLimits || HasMode(_gpuLimitsWrittenModes, mode));

        // Writing the GPU limits that stay on selects the mode again anyway.
        bool select = gpuOff || (cpuOff && !keepGpuLimits);
        if (select && !SelectModeWithOwnGpuLimits(mode, tuning, gpuOff))
            return (new(false, "Could not apply."), true);
        if (cpuOff)
        {
            var cleared = RestoreStaticCpuLimits(tuning);
            if (!cleared.Success) return (cleared, select);
            _cpuLimitsWrittenModes &= ~(1 << mode);
        }
        if (!keepProchot && tuning.ApplyProchotOffset && !IsProchotOffsetLocked && !IsProchotOffsetReadOnly
            && tuning.FactoryProchotOffsetCelsius is int own)
        {
            var prochot = ExecuteDriverTuning(new DriverTuningRequest(mode, 0, 0, 0, new GpuPowerOffsets(0, 0, 0), own, false, false));
            if (!prochot.Success) return (prochot, select);
        }
        return (new(true, string.Empty), select);
    }

    /// <summary>Apply with every tuning switch off: the laptop goes back to its own limits and clocks.</summary>
    internal async Task<bool> ReleaseTuningAsync(byte mode)
    {
        if (!IsHardwareTuningEnabled || IsBusy || !await TryEnterModeSwitchGateAsync()) return false;
        IsBusy = true;
        byte modeBefore = ActivePowerMode;
        try
        {
            if (mode != ActivePowerMode) return true;
            var (result, modeSelected) = await Task.Run(() =>
            {
                var released = ReleaseSwitchedOffLimits(mode, keepCpuLimits: false, keepGpuLimits: false, keepProchot: false);
                ApplyGpuClocksForProfile(new ModeTuningConfig());
                if (_hasCustomGpuThermalTargetApplied)
                {
                    NitroController.Gpu.GpuThermalTargetController.Apply(null);
                    _hasCustomGpuThermalTargetApplied = false;
                }
                return released;
            });
            await RestoreFansAfterTuningAsync(modeSelected, modeBefore);
            if (!result.Success) DiagnosticMessage = result.Status;
            return result.Success;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"[Tuning] Switching the limits off failed: {ex}");
            DiagnosticMessage = $"Could not apply: {ex.Message}";
            return false;
        }
        finally { IsBusy = false; ExitModeSwitchGate(); }
    }
}
