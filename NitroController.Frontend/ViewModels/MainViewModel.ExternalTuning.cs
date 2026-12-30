using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    private bool _smartBoostReductionWritten;
    private bool _refreshingExternalTuning;
    private ExternalToolNoteViewModel? _gpuClocksNote;
    private ExternalToolNoteViewModel? _cpuLimitsNote;

    public ExternalToolNoteViewModel GpuClocksNote => _gpuClocksNote ??= CreateExternalToolNote(ExternalTuningArea.GpuClocks);
    public ExternalToolNoteViewModel CpuLimitsNote => _cpuLimitsNote ??= CreateExternalToolNote(ExternalTuningArea.CpuLimits);

    internal static bool IsCpuLimitsManagedElsewhere => ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.CpuLimits);

    /// <summary>What the tuning window says after a successful Apply.</summary>
    internal string AppliedNote =>
        ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.GpuClocks) || IsCpuLimitsManagedElsewhere ? UiText.AppliedExceptManagedEn
        : OwnCpuLimitUntouched ? OwnCpuLimitNote
        : "Applied and read back successfully.";

    private ExternalToolNoteViewModel CreateExternalToolNote(ExternalTuningArea area)
    {
        var note = new ExternalToolNoteViewModel(area);
        note.OpenCommand = new AsyncRelayCommand(async () =>
        {
            if (!await ExternalToolWindow.ShowAsync(area))
                DiagnosticMessage = LocalizationService.Format(UiText.ToolNotOpenedEn, note.ToolName);
        });
        note.ChoiceCommand = new AsyncRelayCommand(() => ChooseExternalToolAsync(note));
        return note;
    }

    private async Task ChooseExternalToolAsync(ExternalToolNoteViewModel note)
    {
        if (note.State == ExternalToolNoteState.NotAppliedYet)
            await ReapplyTuningAsync();
        else
        {
            bool manageHere = note.State == ExternalToolNoteState.Managed;
            TuningStore.Update(cfg =>
            {
                if (note.Area == ExternalTuningArea.GpuClocks) cfg.General.ManageGpuClocksWithAfterburner = manageHere;
                else cfg.General.ManageCpuLimitsWithThrottleStop = manageHere;
            });
        }
        await RefreshExternalTuningAsync();
    }

    /// <summary>Reads who manages what and the values active in the hardware. Never wakes a sleeping GPU.</summary>
    public async Task RefreshExternalTuningAsync()
    {
        if (_refreshingExternalTuning || _disposed) return;
        _refreshingExternalTuning = true;
        try
        {
            var (gpu, cpu, canStart) = await Task.Run(() => (ReadNote(ExternalTuningArea.GpuClocks), ReadNote(ExternalTuningArea.CpuLimits),
                ExternalTuningLock.FindClosedProgram(ExternalTuningArea.GpuClocks) is not null));
            GpuClocksNote.Show(gpu.State, gpu.Values, gpu.Running, canStart);
            CpuLimitsNote.Show(cpu.State, cpu.Values, cpu.Running);
        }
        catch (Exception ex) { AppLogger.Error($"[ExternalTuning] {ex.Message}"); }
        finally { _refreshingExternalTuning = false; }
    }

    private static (ExternalToolNoteState State, string Values, bool Running) ReadNote(ExternalTuningArea area)
    {
        bool running = ExternalTuningLock.IsToolRunning(area);
        var state = ExternalToolNoteViewModel.Resolve(running || ExternalTuningLock.IsToolScheduled(area),
            ExternalTuningLock.IsOverridden(area), ExternalTuningLock.HasSkippedWrite(area));
        if (state is ExternalToolNoteState.None or ExternalToolNoteState.NotAppliedYet) return (state, string.Empty, running);
        if (area == ExternalTuningArea.GpuClocks)
            return (state, DescribeGpuClocks(Gpu.NvidiaGpuControl.Shared.ReadVoltageCurve()
                ?? (Gpu.NvidiaGpuControl.Shared.GetClocks(out int core, out int memory) ? new(core, memory, null, null) : null)), running);
        return (state, CpuDriverRuntime.PowerLimitsIfInitialized?.ReadMsrPowerLimits() is { Success: true } live
            ? LocalizationService.Format(UiText.CurrentCpuLimitsEn, live.Pl1Watts, live.Pl2Watts)
            : LocalizationService.Translate(UiText.CpuLimitsUnreadableEn), running);
    }

    internal static string DescribeGpuClocks(Gpu.GpuCurveReading? now)
    {
        if (now is not { } gpu) return LocalizationService.Translate(UiText.GpuClocksUnreadableEn);
        string core = gpu.CoreOffsetMhz.ToString("+0;-0;0"), memory = gpu.MemoryOffsetMhz.ToString("+0;-0;0");
        return gpu is { CapMhz: { } cap, CapMillivolts: { } volts }
            ? LocalizationService.Format(UiText.CurrentGpuUndervoltEn, cap, volts, core, memory)
            : LocalizationService.Format(UiText.CurrentGpuClocksEn, core, memory);
    }

    /// <summary>Writes the saved settings of the current mode again, after another program had been left to manage them.</summary>
    private async Task ReapplyTuningAsync()
    {
        if (IsBusy || !await TryEnterModeSwitchGateAsync()) return;
        IsBusy = true;
        try
        {
            byte mode = ActivePowerMode;
            var result = await Task.Run(() =>
            {
                var restored = RestoreSavedPowerMode(mode);
                ReloadFansAfterModeSwitch();
                return restored;
            });
            bool boostOk = await ApplyCpuBoostForModeAsync(mode);
            if (!result.Success) DiagnosticMessage = result.Status;
            else if (boostOk) DiagnosticMessage = "Saved settings applied.";
        }
        catch (Exception ex)
        {
            AppLogger.Error($"[ExternalTuning] {ex}");
            DiagnosticMessage = $"Could not apply: {ex.Message}";
        }
        finally { IsBusy = false; ExitModeSwitchGate(); }
    }

    /// <summary>
    /// Smart Boost lowers Turbo for a while. ThrottleStop is left alone, except that a reduction written before it
    /// started is still undone.
    /// </summary>
    private void WriteSmartBoost(int mode)
    {
        bool restores = mode == SmartBoost.BasePerfBoostMode;
        if (IsCpuLimitsManagedElsewhere && !(restores && _smartBoostReductionWritten)) return;
        if (PowerLimitController.WriteCpuBoost(mode))
            _smartBoostReductionWritten = !restores;
    }
}
