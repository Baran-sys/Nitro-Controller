using System;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Core.Hardware;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    internal readonly record struct DriverTuningRequest(byte Mode, int Pl1, int Pl2, int Tau,
        NitroController.Core.Driver.GpuPowerOffsets Offsets, int? ProchotOffsetCelsius = null,
        bool ApplyCpuLimits = true, bool ApplyGpuLimits = true, bool RestoreMsrToStaticFloor = false,
        int? GpuRuntimeLimitWatts = null, NitroController.Core.Driver.GpuPowerOffsets? GpuOffsets = null)
    {
        public DriverTuningRequest(byte Mode, int Pl1, int Pl2, int Tau,
            int? GpuRuntimeLimitWatts = null, int? ProchotOffsetCelsius = null,
            bool ApplyCpuLimits = true, bool RestoreMsrToStaticFloor = false,
            NitroController.Core.Driver.GpuPowerOffsets? GpuOffsets = null)
            : this(Mode, Pl1, Pl2, Tau, GpuOffsets ?? new(0, 0, 0), ProchotOffsetCelsius,
                ApplyCpuLimits, GpuOffsets is not null || GpuRuntimeLimitWatts.HasValue,
                RestoreMsrToStaticFloor, GpuRuntimeLimitWatts, GpuOffsets)
        {
        }
    }
    internal readonly record struct DriverTuningResult(bool Success, string Status, bool OwnCpuLimitUntouched = false);

    internal const string OwnCpuLimitNote = "Applied, but the laptop keeps its own CPU limit for each mode. The lower one counts.";

    /// <summary>
    /// The CPU obeys the lower of two limits. The signed PawnIO module reaches only one of them; the other is the
    /// one Acer sets for each mode, so a higher value here may change nothing.
    /// </summary>
    internal bool OwnCpuLimitUntouched { get; private set; }
    // Allows regression tests to exercise the same automatic/manual orchestration without hardware writes.
    internal Func<DriverTuningRequest, DriverTuningResult>? DriverTuningExecutor { get; set; }
    internal Func<NitroControllerConfig>? TuningConfigurationReader { get; set; }
    internal ConfigurationService? TuningConfigurationStore { get; set; }
    // Prefer an explicit test store, then ProfileManager's test override, then the process singleton.
    private ConfigurationService TuningStore =>
        TuningConfigurationStore ?? ProfileManager.ConfigurationStore ?? ConfigurationService.Instance;

    private void LoadTuningProfilesFromJson()
    {
        var t = TuningStore.GetCurrent().Tuning;
        ProchotOffsetCelsius = t.ProchotOffsetCelsius;
        IsProchotOffsetLocked = t.FactoryProchotOffsetLocked == true;
        IsProchotOffsetEnabled = t.ApplyProchotOffset && !IsProchotOffsetLocked && !IsProchotOffsetReadOnly;

        void ApplyEditor(int index, Action<ModeTuningConfig> assign)
        {
            // Prefer saved values, then factory fallbacks — never invent 0W drafts.
            assign(TuningEditorMode(index));
        }

        ApplyEditor(0, d =>
        {
            CustomEcoPl1 = d.CpuPl1Watts ?? CustomEcoPl1; CustomEcoPl2 = d.CpuPl2Watts ?? CustomEcoPl2;
            CustomEcoTau = d.TauSeconds ?? CustomEcoTau; CustomEcoGpuWatts = d.GpuWatts ?? CustomEcoGpuWatts;
            CustomEcoCpuBoost = d.EffectiveCpuBoostMode ?? CustomEcoCpuBoost;
            CustomEcoGpuCore = d.GpuCoreClockOffsetMhz ?? 0; CustomEcoGpuMemory = d.GpuMemoryClockOffsetMhz ?? 0;
        });
        ApplyEditor(1, d =>
        {
            CustomQuietPl1 = d.CpuPl1Watts ?? CustomQuietPl1; CustomQuietPl2 = d.CpuPl2Watts ?? CustomQuietPl2;
            CustomQuietTau = d.TauSeconds ?? CustomQuietTau; CustomQuietGpuWatts = d.GpuWatts ?? CustomQuietGpuWatts;
            CustomQuietCpuBoost = d.EffectiveCpuBoostMode ?? CustomQuietCpuBoost;
            CustomQuietGpuCore = d.GpuCoreClockOffsetMhz ?? 0; CustomQuietGpuMemory = d.GpuMemoryClockOffsetMhz ?? 0;
        });
        ApplyEditor(2, d =>
        {
            CustomBalancedPl1 = d.CpuPl1Watts ?? CustomBalancedPl1; CustomBalancedPl2 = d.CpuPl2Watts ?? CustomBalancedPl2;
            CustomBalancedTau = d.TauSeconds ?? CustomBalancedTau; CustomBalancedGpuWatts = d.GpuWatts ?? CustomBalancedGpuWatts;
            CustomBalancedCpuBoost = d.EffectiveCpuBoostMode ?? CustomBalancedCpuBoost;
            CustomBalancedGpuCore = d.GpuCoreClockOffsetMhz ?? 0; CustomBalancedGpuMemory = d.GpuMemoryClockOffsetMhz ?? 0;
        });
        ApplyEditor(3, d =>
        {
            CustomPerfPl1 = d.CpuPl1Watts ?? CustomPerfPl1; CustomPerfPl2 = d.CpuPl2Watts ?? CustomPerfPl2;
            CustomPerfTau = d.TauSeconds ?? CustomPerfTau; CustomPerfGpuWatts = d.GpuWatts ?? CustomPerfGpuWatts;
            CustomPerfCpuBoost = d.EffectiveCpuBoostMode ?? CustomPerfCpuBoost;
            CustomPerfGpuCore = d.GpuCoreClockOffsetMhz ?? 0; CustomPerfGpuMemory = d.GpuMemoryClockOffsetMhz ?? 0;
        });
        ApplyEditor(4, d =>
        {
            CustomTurboPl1 = d.CpuPl1Watts ?? CustomTurboPl1; CustomTurboPl2 = d.CpuPl2Watts ?? CustomTurboPl2;
            CustomTurboTau = d.TauSeconds ?? CustomTurboTau; CustomTurboGpuWatts = d.GpuWatts ?? CustomTurboGpuWatts;
            CustomTurboCpuBoost = d.EffectiveCpuBoostMode ?? CustomTurboCpuBoost;
            CustomTurboGpuCore = d.GpuCoreClockOffsetMhz ?? 0; CustomTurboGpuMemory = d.GpuMemoryClockOffsetMhz ?? 0;
        });
    }

    private sealed class TuningModeController(MainViewModel owner) : IAcerPowerModeController
    {
        public bool TryGetAcerPowerMode(out byte mode)
        {
            try { return owner._hw.TryGetPowerMode(out mode) && mode is 0 or 1 or 4 or 5 or 6; }
            catch { mode = 0; return false; }
        }
        public bool SetAcerPowerMode(byte mode) => owner._hw.SetPowerMode(mode);
    }

    private DriverTuningResult ExecuteDriverTuning(DriverTuningRequest request)
    {
        if (request.Mode is not (0 or 1 or 4 or 5 or 6))
            return new(false, "Invalid power mode.");
        if (!request.ApplyCpuLimits && !request.ApplyGpuLimits && request.ProchotOffsetCelsius is null)
            return new(false, "Turn on CPU limits, GPU limits, or PROCHOT first.");
        if (request.ApplyCpuLimits &&
            (request.Pl1 is < 5 or > 300 || request.Pl2 < request.Pl1 || request.Pl2 > 300 || request.Tau is < 0 or > 449))
            return new(false, "CPU limits are out of range.");
        var requestedOffsets = request.GpuOffsets ?? request.Offsets;
        if (request.ApplyGpuLimits && request.GpuRuntimeLimitWatts is null &&
            (requestedOffsets.DeltaWatts is < 0
                || requestedOffsets.DeltaWatts > DriverFactoryCalibration.MaxGpuDeltaWatts
                || requestedOffsets.DeltaWatts % 5 != 0 ||
                !DriverFactoryCalibration.IsLegalGpuDynamicBoost(requestedOffsets.DynamicBoostWatts) ||
                requestedOffsets.PlatformOffsetWatts is < 0 or > 255 || requestedOffsets.PlatformOffsetWatts % 5 != 0))
            return new(false, "GPU limits are out of range.");
        if (request.ProchotOffsetCelsius is < 0 or > 63)
            return new(false, "PROCHOT offset must be between 0 and 63°C.");
        if (DriverTuningExecutor is not null) return DriverTuningExecutor(request);

        if (request.ApplyCpuLimits && IsCpuLimitsManagedElsewhere)
        {
            Core.Diagnostics.ExternalTuningLock.SkipWrite(Core.Diagnostics.ExternalTuningArea.CpuLimits);
            request = request with { ApplyCpuLimits = false };
        }
        if (request.ApplyCpuLimits && AreCpuLimitsUnsupported)
            return new(false, "CPU power limits are not available on AMD processors. Turn CPU limits off and try again.");

        var backend = CpuDriverRuntime.Backend;
        var cpu = CpuDriverRuntime.PowerLimits;
        // Check PROCHOT before any write, so a refusal does not leave the other limits half applied.
        if (request.ProchotOffsetCelsius is int requestedOffset && backend is not null
            && !new CpuProchotController(backend).CanSetOffset(requestedOffset, out string prochotRefusal))
            return new(false, prochotRefusal);

        if (request.ApplyGpuLimits)
        {
            if (backend == null)
                return new(false, "ERM4 platform limits require kernel driver.");
            var gpuOffsets = request.GpuOffsets;
            if (gpuOffsets is null && request.GpuRuntimeLimitWatts is int targetWatts)
            {
                if (!TryResolveGpuTarget(request.Mode, targetWatts, out gpuOffsets, out string status))
                    return new(false, status);
            }
            gpuOffsets ??= request.Offsets;
            var gpu = new AcerProfileApplyTransaction(backend, new TuningModeController(this))
                .Apply(request.Mode, gpuOffsets.DeltaWatts, gpuOffsets.DynamicBoostWatts, (byte)gpuOffsets.PlatformOffsetWatts);
            if (!gpu.Success) return new(false, gpu.Status);
        }
        // Apply/Save with GPU off leaves the current Acer mode alone; mode restores set it first.

        bool ownCpuLimitUntouched = false;
        if (request.ApplyCpuLimits)
        {
            if (backend == null || cpu == null)
                return new(false, "CPU power limits require an active Intel kernel driver.");

            // Allow MSR-only fallback (mchbar == 0) when MCHBAR discovery fails on unsupported
            // host bridges or alongside other tuning tools; ExecuteCombinedTransaction will still
            // fail safely if MMIO is strictly required (e.g. below static floor).
            backend.TryReadMchbar(out ulong mchbar);

            // EC transitions reload CPU limits, so CPU registers must be written last.
            var tuning = TuningStore.GetCurrent().Tuning;
            var result = cpu.ExecuteCombinedTransaction(
                mchbar, request.Pl1, request.Pl2, true, request.Tau,
                tuning.FactoryStaticCpuPl1Watts, tuning.FactoryStaticCpuPl2Watts,
                restoreMsrToStaticFloor: request.RestoreMsrToStaticFloor);
            if (!result.Success)
                return new(false, result.Status);
            ownCpuLimitUntouched = !result.MmioUpdated;
        }

        if (request.ProchotOffsetCelsius is int offset)
        {
            if (backend == null)
                return new(false, "PROCHOT offset requires kernel driver.");
            var prochot = new CpuProchotController(backend);
            if (!prochot.CanSetOffset(offset, out string preflight))
                return new(false, preflight);
            if (!prochot.TrySetOffset(offset, out string prochotStatus))
                return new(false, prochotStatus);
        }
        return new(true, ownCpuLimitUntouched ? OwnCpuLimitNote : "Applied and read back successfully.", ownCpuLimitUntouched);
    }

    internal DriverTuningResult ApplySavedDriverTuning(byte mode)
    {
        var tuning = (TuningConfigurationReader?.Invoke() ?? TuningStore.GetCurrent()).Tuning;
        var profile = mode switch
        {
            0 => tuning.Quiet, 1 => tuning.Balanced, 4 => tuning.Performance,
            5 => tuning.Turbo, 6 => tuning.Eco, _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        int? prochot = tuning.ApplyProchotOffset && !IsProchotOffsetLocked && !IsProchotOffsetReadOnly ? tuning.ProchotOffsetCelsius : null;
        // Limits saved with another CPU or an older driver must not block every mode change.
        bool applyCpu = profile.ApplyCpuLimits && !AreCpuLimitsUnsupported;
        bool applyGpu = profile.ApplyGpuLimits && IsGpuProfileTuningAvailable && !IsGpuProfileWriteUnsupported;
        bool gpuLimitsWereOn = HasMode(_gpuLimitsWrittenModes, mode);
        if (!applyCpu && !applyGpu)
        {
            if (!SelectModeWithOwnGpuLimits(mode, tuning, gpuLimitsWereOn) && !_hw.SetPowerMode(mode))
                return new(false, "Could not switch Acer mode.");
            ApplyGpuClocksForProfile(profile);
            var cleared = RestoreStaticCpuLimits(tuning);
            if (prochot is null)
                return new(true, cleared.Success ? "Acer mode selected." : cleared.Status);
            return ExecuteDriverTuning(new(mode, 0, 0, 0, new NitroController.Core.Driver.GpuPowerOffsets(0, 0, 0), prochot, false, false));
        }
        if (!profile.HasValues)
        {
            bool switched = _hw.SetPowerMode(mode);
            if (!switched) return new(false, "Could not switch Acer mode.");
            ApplyGpuClocksForProfile(profile);
            var cleared = RestoreStaticCpuLimits(tuning);
            return new(true, cleared.Success ? "Acer mode selected." : cleared.Status);
        }
        // GPU apply switches Acer mode itself; CPU/PROCHOT-only restores must switch first.
        if (!applyGpu && !SelectModeWithOwnGpuLimits(mode, tuning, gpuLimitsWereOn) && !_hw.SetPowerMode(mode))
            return new(false, "Could not switch Acer mode.");
        var tuningResult = ExecuteDriverTuning(new(mode,
            profile.CpuPl1Watts ?? 0, profile.CpuPl2Watts ?? 0, profile.TauSeconds ?? 0,
            new NitroController.Core.Driver.GpuPowerOffsets(profile.GpuDeltaWatts ?? 0, profile.GpuDynamicBoostWatts ?? 0, profile.PlatformPowerOffsetWatts ?? 0),
            prochot, applyCpu, applyGpu));
        if (tuningResult.Success && !applyCpu && RestoreStaticCpuLimits(tuning) is { Success: false } notCleared)
            tuningResult = new(true, notCleared.Status);
        if (tuningResult.Success && applyGpu) _gpuLimitsWrittenModes |= 1 << mode;
        if (tuningResult.Success) ApplyGpuClocksForProfile(profile);
        return tuningResult;
    }

    private void ApplyGpuClocksForProfile(ModeTuningConfig profile)
    {
        if (IsGpuClockTuningAvailable)
        {
            if (profile.ApplyGpuClockOffsets)
                Gpu.NvidiaGpuControl.Shared.SetClocks(profile.GpuCoreClockOffsetMhz ?? 0, profile.GpuMemoryClockOffsetMhz ?? 0);
            else
                Gpu.NvidiaGpuControl.Shared.ResetClocks();
        }

        if (profile.ApplyGpuClockLock && !IsGpuProfileTuningAvailable)
        {
            int mhz = profile.GpuFrequencyCeilingMhz
                ?? (profile.GpuClockLockWatts.HasValue ? Gpu.GpuFrequencyCeilingConverter.WattsToFrequencyCeilingMhz(profile.GpuClockLockWatts.Value) : 0);
            if (mhz > 0)
                Gpu.NvidiaGpuControl.Shared.SetGpuClockCeiling(mhz);
            else
                Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling();
        }
        else
        {
            Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling();
        }
    }

    internal DriverTuningResult RestoreSavedPowerMode(byte mode)
    {
        try
        {
            if (IsHardwareTuningEnabled) return ApplySavedDriverTuning(mode);
            return _hw.SetPowerMode(mode) ? new(true, "Acer mode restored.")
                : new(false, "Could not switch Acer mode.");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    partial void OnIsHardwareTuningEnabledChanged(bool value)
    {
        if (_updatingTuningEnabled)
        {
            if (value) _ = ApplyCpuFrequencyCapAsync();
            return;
        }
        if (!value)
        {
            try
            {
                ClearUserTuningProfilesKeepFactory();
                TuningStore.Update(cfg => cfg.General.HardwareTuningEnabled = false);
            }
            catch (Exception ex) { DiagnosticMessage = $"Could not save tuning setting: {ex.Message}"; }
            ResetAllTuningEditorsToFactory();
            SyncSmartBoostEffectiveState();
            DiagnosticMessage = "Tuning disabled.";
            OnPropertyChanged(nameof(CpuSpeedLimitNames));
            OnPropertyChanged(nameof(CpuSpeedLimitIndex));
            _ = ApplyCpuFrequencyCapAsync();
            _ = RestoreStaticCpuLimitsAfterDisableAsync();
            return;
        }
        // Enabling only flips the flag; factory capture happens at startup, never here.
        SetTuningEnabledState(false);
        if (_tuningEnablePending) return;
        TuningEnableTask = EnableTuningAsync();
    }

    private void ClearUserTuningProfilesKeepFactory()
    {
        TuningStore.Update(cfg =>
        {
            foreach (var profile in new[] { cfg.Tuning.Eco, cfg.Tuning.Quiet, cfg.Tuning.Balanced, cfg.Tuning.Performance, cfg.Tuning.Turbo })
            {
                profile.CpuPl1Watts = null;
                profile.CpuPl2Watts = null;
                profile.TauSeconds = null;
                profile.CpuBoost = null;
                profile.CpuBoostMode = null;
                profile.GpuWatts = null;
                profile.GpuDeltaWatts = null;
                profile.GpuDynamicBoostWatts = null;
                profile.PlatformPowerOffsetWatts = null;
                profile.ApplyCpuLimits = false;
                profile.ApplyGpuLimits = false;
                profile.GpuCoreClockOffsetMhz = null;
                profile.GpuMemoryClockOffsetMhz = null;
                profile.ApplyGpuClockOffsets = false;
                profile.ApplyGpuClockLock = false;
                profile.GpuClockLockWatts = null;
                profile.GpuFrequencyCeilingMhz = null;
            }
            cfg.Tuning.CpuMaxFrequencyMhz = null;
            cfg.Tuning.ProchotOffsetCelsius = null;
            cfg.Tuning.ApplyProchotOffset = false;
        });
        if (IsGpuClockTuningAvailable) Gpu.NvidiaGpuControl.Shared.ResetClocks();
        Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling();
    }

    private void ResetAllTuningEditorsToFactory()
    {
        for (int i = 0; i < 5; i++)
            ResetModeToCapturedFactoryDefaults(i);
        var tuning = TuningStore.GetCurrent().Tuning;
        ProchotOffsetCelsius = tuning.FactoryProchotOffsetCelsius;
        IsProchotOffsetLocked = tuning.FactoryProchotOffsetLocked == true;
        IsProchotOffsetEnabled = false;
        if (IsGpuClockTuningAvailable) Gpu.NvidiaGpuControl.Shared.ResetClocks();
    }

    internal async Task<bool> ApplyTuningProfileAsync(byte mode, int pl1, int pl2, int tau,
        NitroController.Core.Driver.GpuPowerOffsets offsets, bool persist, int? prochotOffsetCelsius = null, bool applyProchotOffset = false,
        bool applyCpuLimits = true, bool applyGpuLimits = true, bool persistApplySwitches = true,
        bool restoreMsrToStaticFloor = false,
        int? gpuCoreClock = null, int? gpuMemoryClock = null, bool applyGpuClocks = false,
        int? gpuClockLockWatts = null, int? gpuFrequencyCeilingMhz = null, bool applyGpuClockLock = false,
        int? gpuThermalTargetCelsius = null, bool applyGpuThermalTarget = false)
    {
        applyProchotOffset &= !IsProchotOffsetLocked && !IsProchotOffsetReadOnly;
        if (applyProchotOffset && prochotOffsetCelsius is null)
        {
            DiagnosticMessage = "Enter a PROCHOT offset, or turn its switch off.";
            return false;
        }
        if (!applyCpuLimits && !applyGpuLimits && !applyProchotOffset && !applyGpuClocks && !applyGpuClockLock && !applyGpuThermalTarget)
        {
            DiagnosticMessage = "Turn on CPU limits, GPU limits, GPU clocks, or PROCHOT first.";
            return false;
        }
        if (!IsHardwareTuningEnabled || IsBusy)
        {
            DiagnosticMessage = IsBusy ? "Tuning is busy. Try again in a moment." : "Turn on Hardware Tuning first.";
            AppLogger.Error($"[Tuning] {DiagnosticMessage}");
            return false;
        }
        CancelPendingModeSwitch();
        if (!await TryEnterModeSwitchGateAsync())
        {
            DiagnosticMessage = "Tuning stays off — Nitro-Controller is shutting down.";
            return false;
        }
        // Reset asks for the factory CPU limits, and on AMD nothing ever changed them.
        if (restoreMsrToStaticFloor && AreCpuLimitsUnsupported) applyCpuLimits = false;
        IsBusy = true;
        byte modeBefore = ActivePowerMode;
        OwnCpuLimitUntouched = false;
        try
        {
            AppLogger.Log($"[Tuning] Apply mode=0x{mode:X2} CPU={(applyCpuLimits ? $"{pl1}/{pl2}/τ{tau}" : "off")} GPU={(applyGpuLimits ? $"Δ{offsets.DeltaWatts}/DB{offsets.DynamicBoostWatts}/CP{offsets.PlatformOffsetWatts}" : (applyGpuClockLock ? $"LockCeiling{gpuFrequencyCeilingMhz}MHz/{gpuClockLockWatts}W" : "off"))} Clocks={(applyGpuClocks ? $"{gpuCoreClock}/{gpuMemoryClock}" : "off")}");
            bool modeSelected = false;
            if (!restoreMsrToStaticFloor)
            {
                (var released, modeSelected) = await Task.Run(() =>
                    ReleaseSwitchedOffLimits(mode, applyCpuLimits, applyGpuLimits, applyProchotOffset));
                if (!released.Success) throw new InvalidOperationException(released.Status);
            }
            if (applyCpuLimits || applyGpuLimits || applyProchotOffset)
            {
                var applied = await Task.Run(() => ExecuteDriverTuning(new(mode, pl1, pl2, tau, offsets,
                    applyProchotOffset ? prochotOffsetCelsius : null, applyCpuLimits, applyGpuLimits, restoreMsrToStaticFloor)));
                if (!applied.Success) throw new InvalidOperationException(applied.Status);
                OwnCpuLimitUntouched = applied.OwnCpuLimitUntouched;
                if (applyCpuLimits && !IsCpuLimitsManagedElsewhere) _cpuLimitsWrittenModes |= 1 << mode;
                // Reset writes the laptop's own GPU limits, so nothing is left to undo.
                if (applyGpuLimits) _gpuLimitsWrittenModes = persistApplySwitches ? _gpuLimitsWrittenModes | 1 << mode : _gpuLimitsWrittenModes & ~(1 << mode);
            }
            if (IsGpuClockTuningAvailable)
            {
                if (applyGpuClocks && gpuCoreClock.HasValue && gpuMemoryClock.HasValue)
                    await Task.Run(() => Gpu.NvidiaGpuControl.Shared.SetClocks(gpuCoreClock.Value, gpuMemoryClock.Value));
                else if (!applyGpuClocks)
                    await Task.Run(() => Gpu.NvidiaGpuControl.Shared.ResetClocks());
            }
            if (!IsGpuProfileTuningAvailable)
            {
                if (applyGpuClockLock && gpuFrequencyCeilingMhz.HasValue)
                    await Task.Run(() => Gpu.NvidiaGpuControl.Shared.SetGpuClockCeiling(gpuFrequencyCeilingMhz.Value));
                else
                    await Task.Run(() => Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling());
            }
            if (IsGpuThermalTargetSupported)
            {
                if (applyGpuThermalTarget && gpuThermalTargetCelsius.HasValue)
                {
                    int targetC = gpuThermalTargetCelsius.Value;
                    var res = await Task.Run(() => Gpu.GpuThermalTargetController.Apply(targetC));
                    if (res.Success) _hasCustomGpuThermalTargetApplied = true;
                }
                else if (_hasCustomGpuThermalTargetApplied)
                {
                    await Task.Run(() => Gpu.GpuThermalTargetController.Apply(null));
                    _hasCustomGpuThermalTargetApplied = false;
                }
            }
            ActivePowerMode = await Task.Run(() => _hw.CurrentPowerMode);
            UpdateModeName(ActivePowerMode);
            NotifyModeSelectionsChanged();
            await RestoreFansAfterTuningAsync(applyGpuLimits || modeSelected, modeBefore);
            bool boostOk = await ApplyCpuBoostForModeAsync(mode);
            // Turned off meanwhile: the switch has already cleared the saved limits.
            if (persist && IsHardwareTuningEnabled)
            {
                int boost = CpuBoostModeForMode(mode);
                bool saveCpu = persistApplySwitches && applyCpuLimits;
                bool saveGpu = persistApplySwitches && applyGpuLimits;
                bool saveProchot = persistApplySwitches && applyProchotOffset;
                bool saveClocks = persistApplySwitches && applyGpuClocks;
                bool saveClockLock = persistApplySwitches && applyGpuClockLock;
                TuningStore.Update(cfg =>
                {
                    var profile = mode switch { 0 => cfg.Tuning.Quiet, 1 => cfg.Tuning.Balanced,
                        4 => cfg.Tuning.Performance, 5 => cfg.Tuning.Turbo, 6 => cfg.Tuning.Eco,
                        _ => throw new ArgumentOutOfRangeException(nameof(mode)) };
                    profile.ApplyCpuLimits = saveCpu;
                    profile.ApplyGpuLimits = saveGpu;
                    profile.ApplyGpuClockOffsets = saveClocks;
                    profile.ApplyGpuClockLock = saveClockLock;
                    profile.GpuClockLockWatts = gpuClockLockWatts;
                    profile.GpuFrequencyCeilingMhz = gpuFrequencyCeilingMhz;
                    profile.GpuThermalTargetCelsius = (persistApplySwitches && applyGpuThermalTarget) ? gpuThermalTargetCelsius : null;
                    profile.GpuCoreClockOffsetMhz = gpuCoreClock;
                    profile.GpuMemoryClockOffsetMhz = gpuMemoryClock;
                    profile.CpuPl1Watts = pl1; profile.CpuPl2Watts = pl2; profile.TauSeconds = tau;
                    cfg.Tuning.ProchotOffsetCelsius = prochotOffsetCelsius;
                    cfg.Tuning.ApplyProchotOffset = saveProchot;
                    profile.GpuDeltaWatts = offsets.DeltaWatts; profile.GpuDynamicBoostWatts = offsets.DynamicBoostWatts;
                    profile.PlatformPowerOffsetWatts = offsets.PlatformOffsetWatts;
                    profile.CpuBoostMode = boost;
                    profile.CpuBoost = boost > 0;
                    profile.GpuWatts = offsets.NominalReferenceWatts(GpuBasePowerWatts);
                });
                if (!persistApplySwitches)
                    IsProchotOffsetEnabled = false;
            }
            DiagnosticMessage = boostOk
                ? OwnCpuLimitUntouched ? OwnCpuLimitNote
                : persist ? "Applied and saved." : "Applied and read back successfully."
                : "Applied, but CPU boost failed.";
            AppLogger.Log($"[Tuning] {DiagnosticMessage}");
            return boostOk;
        }
        catch (Exception ex)
        {
            DiagnosticMessage = ex.Message.StartsWith("Apply failed", StringComparison.OrdinalIgnoreCase)
                ? ex.Message
                : $"Could not apply: {ex.Message}";
            AppLogger.Error($"[Tuning] {ex}");
            try { ActivePowerMode = await Task.Run(() => _hw.CurrentPowerMode); UpdateModeName(ActivePowerMode); NotifyModeSelectionsChanged(); await RestoreFansAfterTuningAsync(applyGpuLimits, modeBefore); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return false;
        }
        finally
        {
            IsBusy = false;
            ExitModeSwitchGate();
            // The switch found nothing to undo yet when it was turned off before these limits were written.
            if (!IsHardwareTuningEnabled) await ReleaseTuningAppliedWhileTurningOffAsync();
        }
    }

    private async Task ReleaseTuningAppliedWhileTurningOffAsync()
    {
        await Task.Run(() =>
        {
            if (IsGpuClockTuningAvailable) Gpu.NvidiaGpuControl.Shared.ResetClocks();
            if (!IsGpuProfileTuningAvailable) Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling();
        });
        await RestoreStaticCpuLimitsAfterDisableAsync();
    }

    /// <summary>
    /// GPU limits are written by switching the Acer mode, which hands the fans back to the EC. The mode event is
    /// ignored while tuning is busy, so the fan curve of the resulting mode has to be loaded here.
    /// </summary>
    private async Task RestoreFansAfterTuningAsync(bool gpuLimitsWritten, byte modeBefore)
    {
        if (!gpuLimitsWritten && ActivePowerMode == modeBefore) return;
        await Task.Run(ReloadFansAfterModeSwitch);
    }
}
