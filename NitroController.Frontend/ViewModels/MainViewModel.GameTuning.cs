using NitroController.Core.Configuration;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    internal readonly record struct GameTuningPlan(DriverTuningRequest Apply, DriverTuningRequest Restore, int? CpuBoost);
    internal readonly record struct GameGpuProfile(byte Mode, byte Delta, byte Boost, byte Platform);
    internal readonly record struct GameExtrasSnapshot(
        GameFanOverride? Fans,
        bool? PreviousKeyboardOff,
        bool? PreviousLcdOverdrive,
        string? PreviousDtsPresetKey,
        bool AppliedGpuThermalTarget);

    /// <summary>The game's fan mode is saved in the profile of the game's own power mode, so that profile has to get its mode back.</summary>
    internal readonly record struct GameFanOverride(byte PowerMode, FanControlMode Applied, FanControlMode Previous);

    private GameTuningPlan? _activeGameTuning;
    private GameGpuProfile? _gameGpuBefore;
    private CpuBoostPolicySnapshot? _gameBoostBefore;
    private GameExtrasSnapshot? _gameExtrasBefore;
    private byte? _gameRollbackMode;
    internal Func<CpuBoostPolicySnapshot?>? GameBoostPolicyReader { get; set; }
    internal Func<CpuBoostPolicySnapshot, bool>? GameBoostPolicyRestorer { get; set; }
    internal Func<byte, GameGpuProfile?>? GameGpuProfileReader { get; set; }
    internal Func<GameGpuProfile, DriverTuningResult>? GameGpuProfileRestorer { get; set; }
    internal Func<byte, Task<bool>>? GameModeSwitcher { get; set; }

    // The game window hides the sections that are switched off here, since a game would ignore them.
    public bool EnableCpuPowerLimitControl => IsHardwareTuningEnabled && CurrentTuningConfig.EnableCpuPowerLimitControl;
    public bool EnableGpuPowerLimitControl => IsHardwareTuningEnabled && CurrentTuningConfig.EnableGpuPowerLimitControl;
    public bool EnableCpuBoostTuningControl => IsHardwareTuningEnabled && CurrentTuningConfig.EnableCpuBoostTuningControl;
    private TuningConfig CurrentTuningConfig => (TuningConfigurationReader?.Invoke() ?? TuningStore.GetCurrent()).Tuning;

    internal bool TryCreateGameTuningPlan(GameProfile game, out GameTuningPlan plan, out string status)
    {
        plan = default;
        status = "";
        if (!ProfileManager.IsSupportedMode(game.PowerMode)) { status = "Invalid power mode."; return false; }
        var tuning = (TuningConfigurationReader?.Invoke() ?? TuningStore.GetCurrent()).Tuning;
        // With tuning off a game still gets its mode, fans and keyboard light; only the limits are left out.
        bool applyCpu = IsHardwareTuningEnabled && tuning.EnableCpuPowerLimitControl && game.ApplyCpuLimits;
        bool applyGpu = IsHardwareTuningEnabled && tuning.EnableGpuPowerLimitControl && game.ApplyGpuLimits;
        bool applyBoost = IsHardwareTuningEnabled && tuning.EnableCpuBoostTuningControl;
        tuning.FactoryDefaults.TryGetValue(ProfileManager.ModeToProfileName(game.PowerMode), out var factory);
        if ((applyCpu || applyGpu) && (!tuning.HasFactoryDefaults || factory is null))
        { status = "Tuning is unavailable until factory defaults are ready."; return false; }
        factory ??= new();
        var saved = ProfileForMode(tuning, game.PowerMode);
        if (applyCpu && (
            game.CpuPl1Watts is not (>= 5 and <= 300) || game.CpuPl2Watts is not (>= 5 and <= 300) ||
            game.CpuPl2Watts < game.CpuPl1Watts || game.TauSeconds is not (>= 0 and <= 449)))
        { status = "CPU limits are out of range."; return false; }
        if (applyBoost && game.CpuBoostMode is < 0 or > 6)
        { status = "Choose a CPU boost option."; return false; }
        GpuPowerOffsets? gpuOffsets = null;
        if (applyGpu)
        {
            if (game.HasGpuOffsets)
            {
                gpuOffsets = new(game.GpuDeltaWatts!.Value, game.GpuDynamicBoostWatts!.Value, game.PlatformPowerOffsetWatts!.Value);
                if (!gpuOffsets.IsValid || gpuOffsets.DeltaWatts % 5 != 0 || gpuOffsets.PlatformOffsetWatts % 5 != 0
                    || !DriverFactoryCalibration.IsLegalGpuDynamicBoost(gpuOffsets.DynamicBoostWatts))
                { status = "GPU offsets are outside the supported Acer profile range or step."; return false; }
                if (!factory.HasGpuLimitValues) { status = "GPU profile table was not found on this laptop."; return false; }
            }
            else if (game.GpuPowerWatts is not int watts || !TryResolveGpuTarget(game.PowerMode, watts, out _, out status))
            { if (status.Length == 0) status = "Enter supported GPU offsets."; return false; }
        }
        bool restoreCpu = applyCpu || (applyGpu && tuning.EnableCpuPowerLimitControl && saved.ApplyCpuLimits);
        int pl1 = (saved.ApplyCpuLimits ? saved.CpuPl1Watts ?? factory.CpuPl1Watts : factory.CpuPl1Watts) ?? 0;
        int pl2 = (saved.ApplyCpuLimits ? saved.CpuPl2Watts ?? factory.CpuPl2Watts : factory.CpuPl2Watts) ?? 0;
        int tau = (saved.ApplyCpuLimits ? saved.TauSeconds ?? factory.TauSeconds : factory.TauSeconds) ?? 0;
        if (restoreCpu && (pl1 is < 5 or > 300 || pl2 < pl1 || pl2 > 300 || tau is < 0 or > 449))
        { status = "The saved CPU profile cannot be restored."; return false; }
        plan = new(new(game.PowerMode, game.CpuPl1Watts ?? 0, game.CpuPl2Watts ?? 0, game.TauSeconds ?? 0,
                applyGpu && gpuOffsets is null ? game.GpuPowerWatts : null, ApplyCpuLimits: applyCpu, GpuOffsets: gpuOffsets),
            new(game.PowerMode, pl1, pl2, tau, ApplyCpuLimits: restoreCpu,
                RestoreMsrToStaticFloor: !saved.ApplyCpuLimits),
            applyBoost ? game.CpuBoostMode ?? CpuBoostModeForMode(game.PowerMode) : null);
        return true;
    }

    private GameGpuProfile? ReadGameGpuProfile(byte mode)
    {
        var memory = CpuDriverRuntime.Backend;
        if (memory == null || !AcerErm4Table.EnsureResolved(memory, out _)) return null;
        ulong address = AcerProfileApplyTransaction.ProfileAddress(mode);
        if (!memory.ReadPhysicalByte(address, out byte boost) || !memory.ReadPhysicalByte(address + 1, out byte delta)
            || !memory.ReadPhysicalByte(address + 2, out byte platform)
            || delta > DriverFactoryCalibration.MaxGpuDeltaWatts || delta % 5 != 0
            || !DriverFactoryCalibration.IsLegalGpuDynamicBoost(boost) || platform % 5 != 0) return null;
        return new(mode, delta, boost, platform);
    }

    private DriverTuningResult RestoreGameGpuProfile(GameGpuProfile previous)
    {
        var memory = CpuDriverRuntime.Backend;
        if (memory == null) return new(false, "GPU profile table was not found on this laptop.");
        var result = new AcerProfileApplyTransaction(memory, new TuningModeController(this))
            .Apply(previous.Mode, previous.Delta, previous.Boost, previous.Platform);
        return new(result.Success, result.Status);
    }

    private Task<bool> SwitchGameModeAsync(byte mode) => GameModeSwitcher?.Invoke(mode) ?? ApplyModeSwitchCoreAsync(mode);

    internal DriverTuningResult ExecuteGameTuningPlan(GameTuningPlan plan)
    {
        if (plan.Apply.ApplyCpuLimits || plan.Apply.ApplyGpuLimits || plan.Apply.ProchotOffsetCelsius is not null)
        {
            var applied = ExecuteDriverTuning(plan.Apply);
            if (!applied.Success) return applied;
        }
        if (plan.CpuBoost is int boost)
        {
            BumpSmartBoostEpoch();
            SmartBoost.SetBaseMode(boost);
            UpdateSmartBoostDemand();
            if (!(CpuBoostWriter ?? PowerLimitController.SetCpuBoost)(boost))
                return new(false, "Could not apply CPU boost.");
        }
        return new(true, "Applied and read back successfully.");
    }

    internal async Task<bool> ApplyGameProfileWithOverridesAsync(GameProfile game)
    {
        game = game.Copy(); // Do not let an open editor change an in-flight request.
        if (!TryCreateGameTuningPlan(game, out var plan, out string status))
        { GameModeStatus = status; return false; }
        if (!await TryEnterModeSwitchGateAsync()) return false;
        byte originalMode = PeekPendingOrActiveMode();
        bool changedMode = false;
        try
        {
            if (_disposed || _gameModeStopping) return false;
            if (_activeGameTuning.HasValue)
            {
                // Retry a pending cleanup, including same-game resume callbacks, before
                // taking another snapshot. Never replace the only pre-game state.
                byte restore = GameRestoreMode(originalMode);
                if (!await RestoreActiveGameTuningAsync(restore)) return false;
                _gameModeSession.End(originalMode);
                originalMode = restore;
            }
            var gpuBefore = plan.Apply.ApplyGpuLimits
                ? await Task.Run(() => (GameGpuProfileReader ?? ReadGameGpuProfile)(game.PowerMode)) : null;
            if (plan.Apply.ApplyGpuLimits && gpuBefore == null)
            { GameModeStatus = "Could not read the current GPU profile."; return false; }
            var boostBefore = plan.CpuBoost.HasValue ? await Task.Run(GameBoostPolicyReader ?? WindowsCpuBoostPolicy.Read) : null;
            if (plan.CpuBoost.HasValue && boostBefore == null)
            { GameModeStatus = "Could not read the current CPU boost policy."; return false; }
            _activeGameTuning = plan;
            _gameGpuBefore = gpuBefore;
            _gameBoostBefore = boostBefore;
            _gameRollbackMode = originalMode;
            _gameExtrasBefore = CaptureGameExtrasSnapshot(game);
            changedMode = true;
            if (!await SwitchGameModeAsync(game.PowerMode))
                throw new InvalidOperationException(string.IsNullOrEmpty(DiagnosticMessage) ? "Could not switch Acer mode." : DiagnosticMessage);
            var result = await Task.Run(() => ExecuteGameTuningPlan(plan));
            if (!result.Success) throw new InvalidOperationException(result.Status);
            await ApplyGameExtrasAsync(game);
            _gameModeSession.Begin(originalMode, game.PowerMode);
            return true;
        }
        catch (Exception ex)
        {
            string failure = ex.Message;
            bool hadTuning = _activeGameTuning.HasValue;
            bool cleaned = await RestoreActiveGameTuningAsync(originalMode);
            if (changedMode && !hadTuning) cleaned &= await SwitchGameModeAsync(originalMode);
            GameModeStatus = cleaned ? failure : failure + " Previous game settings could not be fully restored.";
            return false;
        }
        finally { ExitModeSwitchGate(); }
    }

    internal DriverTuningResult RestoreGameTuningPlan(GameTuningPlan plan, GameGpuProfile? gpu, CpuBoostPolicySnapshot? boost)
    {
        var errors = new List<string>();
        if (gpu is { } previousGpu)
        {
            try
            {
                var result = (GameGpuProfileRestorer ?? RestoreGameGpuProfile)(previousGpu);
                if (!result.Success) errors.Add(result.Status);
            }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
        try
        {
            if (plan.Restore.ApplyCpuLimits || plan.Restore.ApplyGpuLimits || plan.Restore.ProchotOffsetCelsius is not null)
            {
                var cpu = ExecuteDriverTuning(plan.Restore);
                if (!cpu.Success) errors.Add(cpu.Status);
            }
        }
        catch (Exception ex) { errors.Add(ex.Message); }
        try
        {
            if (plan.CpuBoost is int appliedBoost && boost is { } previous && !(GameBoostPolicyRestorer ?? (snapshot => WindowsCpuBoostPolicy.RestoreTemporary(snapshot, appliedBoost)))(previous))
                errors.Add("Could not restore the previous CPU boost policy.");
        }
        catch (Exception ex) { errors.Add(ex.Message); }
        return new(errors.Count == 0, string.Join(" ", errors));
    }

    private GameExtrasSnapshot CaptureGameExtrasSnapshot(GameProfile game)
    {
        return new GameExtrasSnapshot(
            Fans: Enum.TryParse(game.FanControlModeOverride, ignoreCase: true, out FanControlMode wanted)
                ? new GameFanOverride(game.PowerMode, wanted, FanCurveStorage.Load(game.PowerMode).ControlMode)
                : null,
            PreviousKeyboardOff: game.KeyboardLightingOff.HasValue ? IsKeyboardLightingOff : null,
            PreviousLcdOverdrive: game.LcdOverdriveOverride.HasValue && IsLcdOverdriveSupported ? IsLcdOverdriveEnabled : null,
            PreviousDtsPresetKey: !string.IsNullOrWhiteSpace(game.DtsPresetKey) && IsDtsAvailable ? SelectedDtsPreset?.Key : null,
            AppliedGpuThermalTarget: game.GpuThermalTargetCelsius.HasValue);
    }

    private async Task ApplyGameExtrasAsync(GameProfile game)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(game.FanControlModeOverride)
                && !string.Equals(game.FanControlModeOverride, "Default", StringComparison.OrdinalIgnoreCase))
            {
                await ApplyFanModeToActiveModeAsync(game.FanControlModeOverride);
            }
            if (EnableCpuBoostTuningControl && game.CpuMaxFrequencyMhz is int cpuMhz)
                await SetGameCpuFrequencyAsync(cpuMhz);
            if (game.KeyboardLightingOff is bool kbdOff && _hw.IsRgbAvailable)
                IsKeyboardLightingOff = kbdOff;
            if (game.LcdOverdriveOverride is bool od && IsLcdOverdriveSupported)
                IsLcdOverdriveEnabled = od;
            if (game.GpuThermalTargetCelsius is int targetC)
                _ = Task.Run(() => NitroController.Gpu.GpuThermalTargetController.Apply(targetC));
            if (!string.IsNullOrWhiteSpace(game.DtsPresetKey) && IsDtsAvailable)
            {
                var preset = DtsPresets.FirstOrDefault(p => string.Equals(p.Key, game.DtsPresetKey, StringComparison.OrdinalIgnoreCase));
                if (preset is not null) SelectedDtsPreset = preset;
            }
        }
        catch (Exception ex) { AppLogger.Log($"[GameExtras] Apply failed: {ex.Message}"); }
    }

    private async Task RestoreGameFanModeAsync(GameFanOverride fans)
    {
        var profile = FanCurveStorage.Load(fans.PowerMode);
        // Changed by hand during the game: that choice stays.
        if (profile.ControlMode != fans.Applied || fans.Applied == fans.Previous) return;
        profile.ControlMode = fans.Previous;
        if (!FanCurveStorage.Save(fans.PowerMode, profile))
        {
            AppLogger.Error("[GameExtras] The fan mode from before the game could not be saved.");
            return;
        }
        if (ActivePowerMode == fans.PowerMode) await ApplyFanProfileAsync();
    }

    private async Task RestoreGameExtrasAsync()
    {
        if (_gameExtrasBefore is not { } snap) return;
        _gameExtrasBefore = null;
        try
        {
            if (snap.Fans is { } fans)
                await RestoreGameFanModeAsync(fans);
            if (_gameCpuMaxFrequencyMhz is not null)
                await SetGameCpuFrequencyAsync(null);
            if (snap.PreviousKeyboardOff is bool prevKbdOff && _hw.IsRgbAvailable)
                IsKeyboardLightingOff = prevKbdOff;
            if (snap.PreviousLcdOverdrive is bool prevOd && IsLcdOverdriveSupported)
                IsLcdOverdriveEnabled = prevOd;
            if (snap.AppliedGpuThermalTarget)
                _ = Task.Run(() => NitroController.Gpu.GpuThermalTargetController.Apply(null));
            if (!string.IsNullOrWhiteSpace(snap.PreviousDtsPresetKey) && IsDtsAvailable)
            {
                var preset = DtsPresets.FirstOrDefault(p => string.Equals(p.Key, snap.PreviousDtsPresetKey, StringComparison.OrdinalIgnoreCase));
                if (preset is not null) SelectedDtsPreset = preset;
            }
        }
        catch (Exception ex) { AppLogger.Log($"[GameExtras] Restore failed: {ex.Message}"); }
    }

    private async Task<bool> RestoreActiveGameTuningAsync(byte finalMode)
    {
        if (_activeGameTuning is not { } plan) return true;
        await RestoreGameExtrasAsync();
        var cleanup = await Task.Run(() => RestoreGameTuningPlan(plan, _gameGpuBefore, _gameBoostBefore));
        bool modeRestored;
        try { modeRestored = await SwitchGameModeAsync(finalMode); }
        catch (Exception ex) { GameModeStatus = ex.Message; return false; }
        if (cleanup.Success && modeRestored)
        {
            _activeGameTuning = null; _gameGpuBefore = null; _gameBoostBefore = null;
            _gameRollbackMode = null;
            return true;
        }
        GameModeStatus = cleanup.Success ? "Could not restore the previous power mode." : cleanup.Status;
        return false;
    }

    private byte GameRestoreMode(byte current) => _gameModeSession.RestoreMode(current)
        ?? (_activeGameTuning is { } active && current == active.Apply.Mode ? _gameRollbackMode ?? current : current);
}
