using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Views;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        private readonly Services.LatestBackgroundWorker<bool> _energySaverWorker =
            new(PowerLimitController.SetEnergySaverOnBattery, (_, latest) => latest);
        private readonly object _modeSwitchLock = new();
        private readonly object _modeSwitchDebounceLock = new();
        private object ModeSwitchSync => _modeSwitchLock ?? _modeSwitchDebounceLock;
        private readonly SemaphoreSlim _modeSwitchGate = new(1, 1);
        private CancellationTokenSource? _modeSwitchTrailingCts;
        private byte _pendingHardwareMode = 0xFF;
        private byte _lastAppliedHardwareMode = 0xFF;
        private bool _modeSwitchCooldownActive;
        internal Action<byte, string>? ModeToastPresenter { get; set; }

        internal void NotifyConfirmedPowerMode(byte mode)
        {
            ActivePowerMode = mode;
            UpdateModeName(mode);
            NotifyModeSelectionsChanged();
            ScheduleHotkeyLightingRestoreAfterModeSwitch();
            if (ModeToastPresenter is { } presenter) presenter(mode, GetModeTitle(mode));
            else ModeToastWindow.ShowConfirmedMode(mode, GetModeTitle(mode));
        }

        // Power Profiles (0=Quiet, 1=Balanced, 4=Performance, 5=Turbo, 6=Eco)
        [ObservableProperty] private byte _activePowerMode = 0x01; // Balanced
        [ObservableProperty] private string _powerModeName = "Balanced";
        [ObservableProperty] private string _activeModeWattageInfo = "PL1: 55W | PL2: 115W (Factory EC)";

        public bool IsEcoActive => ActivePowerMode == 6;
        public bool IsQuietActive => ActivePowerMode == 0;
        public bool IsBalancedActive => ActivePowerMode == 1;
        public bool IsPerformActive => ActivePowerMode == 4;
        public bool IsTurboActive => ActivePowerMode == 5;

        internal IReadOnlyList<byte> GetSupportedPowerModesSafe()
        {
            try
            {
                var modes = _hw?.GetSupportedPowerModes();
                if (modes is { Count: > 0 })
                    return modes;
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return ProfileManager.AllModes;
        }

        public bool IsPowerModeSupported(byte mode)
        {
            if (!ProfileManager.IsSupportedMode(mode))
                return false;
            var modes = GetSupportedPowerModesSafe();
            for (int i = 0; i < modes.Count; i++)
            {
                if (modes[i] == mode) return true;
            }
            return false;
        }

        internal byte ResolveSupportedPowerMode(byte preferred, bool preferLowest = false)
        {
            if (IsPowerModeSupported(preferred))
                return preferred;
            var supported = GetSupportedPowerModesSafe();
            if (preferLowest)
            {
                foreach (byte candidate in ProfileManager.AllModes)
                {
                    if (IsPowerModeSupported(candidate))
                        return candidate;
                }
            }
            if (IsPowerModeSupported(0x01)) return 0x01; // Balanced
            if (IsPowerModeSupported(0x00)) return 0x00; // Quiet
            return supported.Count > 0 ? supported[0] : (byte)0x01;
        }

        public bool IsEcoModeSupported => IsPowerModeSupported(0x06);
        public bool IsQuietModeSupported => IsPowerModeSupported(0x00);
        public bool IsBalancedModeSupported => IsPowerModeSupported(0x01);
        public bool IsPerformanceModeSupported => IsPowerModeSupported(0x04);
        public bool IsTurboModeSupported => IsPowerModeSupported(0x05);
        public bool IsTurboSupported => IsTurboModeSupported;
        public int SupportedModeTileColumns
        {
            get
            {
                int count = 0;
                foreach (byte mode in ProfileManager.AllModes)
                {
                    if (IsPowerModeSupported(mode))
                        count++;
                }
                return Math.Max(1, count);
            }
        }

        public bool IsEcoOrQuietActive => IsAcConnected ? IsQuietActive : (IsEcoModeSupported ? (IsEcoActive || IsQuietActive) : IsQuietActive);
        public string EcoOrQuietModeName => Services.LocalizationService.Translate((IsAcConnected || !IsEcoModeSupported) ? "Quiet" : "Eco");
        public string EcoOrQuietModeParam => (IsAcConnected || !IsEcoModeSupported) ? "0" : "6";

        public IReadOnlyList<string> SourceProfileNames => ProfileManager.SourceProfileNames;

        public IReadOnlyList<string> AvailableSourceProfileNames => GetSupportedProfileNamesArray();

        internal string[] GetSupportedProfileNamesArray()
        {
            var names = new System.Collections.Generic.List<string>(ProfileManager.AllModes.Count);
            foreach (byte mode in ProfileManager.AllModes)
            {
                if (IsPowerModeSupported(mode))
                    names.Add(ProfileManager.ModeToProfileName(mode));
            }
            if (names.Count == 0)
                return ProfileManager.SourceProfileNames;
            return names.ToArray();
        }

        public string SelectedAcPowerModeName
        {
            get
            {
                byte raw = AcPowerModeIndex >= 0 && AcPowerModeIndex < ProfileManager.SourceProfileNames.Length
                    ? ProfileManager.SourceProfileMode(AcPowerModeIndex)
                    : (byte)0x01;
                return ProfileManager.ModeToProfileName(ResolveSupportedPowerMode(raw));
            }
            set
            {
                int idx = Array.IndexOf(ProfileManager.SourceProfileNames, value);
                if (idx >= 0 && IsPowerModeSupported(ProfileManager.SourceProfileMode(idx)) && AcPowerModeIndex != idx)
                    AcPowerModeIndex = idx;
            }
        }

        public string SelectedBatteryPowerModeName
        {
            get
            {
                byte raw = ProfileManager.BatterySourceProfileModeOrDefault(BatteryPowerModeIndex);
                return ProfileManager.ModeToProfileName(ResolveSupportedPowerMode(raw, preferLowest: true));
            }
            set
            {
                int idx = Array.IndexOf(ProfileManager.SourceProfileNames, value);
                if (idx >= 0 && IsPowerModeSupported(ProfileManager.SourceProfileMode(idx)) && BatteryPowerModeIndex != idx)
                    BatteryPowerModeIndex = idx;
            }
        }

        [ObservableProperty] private int _acPowerModeIndex = ProfileManager.SourceProfileIndex(0x01);
        [ObservableProperty] private int _batteryPowerModeIndex = ProfileManager.SourceProfileIndex(0x06);
        [ObservableProperty] private bool _isBatteryEnergySaverEnabled;

        private bool _suppressPowerProfile;

        // CPU Boost Mode — Windows PERFBOOSTMODE 0–6 (default Enabled)
        [ObservableProperty] private int _cpuBoostMode = 1;
        [ObservableProperty] private string _cpuBoostModeName = "Enabled";

        [RelayCommand(AllowConcurrentExecutions = true)]
        public async Task SetModeAsync(object? modeParam)
        {
            byte mode = modeParam switch
            {
                byte b => b,
                int i when i is >= 0 and <= 255 => (byte)i,
                string s when byte.TryParse(s, out byte parsed) => parsed,
                _ => 0xFF
            };
            if (!IsPowerModeSupported(mode)) return;
            if (mode == PeekPendingOrActiveMode())
                return;

            ActivePowerMode = mode;
            UpdateModeName(mode);
            NotifyModeSelectionsChanged();
            DiagnosticMessage = $"Switching to {GetModeTitle(mode)}...";

            bool applyNow;
            lock (ModeSwitchSync)
            {
                _pendingHardwareMode = mode;
                applyNow = !_modeSwitchCooldownActive;
                if (applyNow)
                    _modeSwitchCooldownActive = true;
            }

            if (!applyNow)
                return;

            // Fixed mode-transition window from the first click; later clicks only update pending.
            ScheduleTrailingModeApply();

            if (!await TryEnterModeSwitchGateAsync()) return;
            try
            {
                byte toApply;
                lock (ModeSwitchSync)
                    toApply = _pendingHardwareMode;
                if (toApply == 0xFF) return;
                bool applied = await ApplyModeSwitchCoreAsync(toApply);
                lock (ModeSwitchSync)
                {
                    // After a failed switch the mode the laptop is in is not known, so the next one is never skipped.
                    _lastAppliedHardwareMode = applied ? toApply : (byte)0xFF;
                    if (_pendingHardwareMode == toApply)
                        _pendingHardwareMode = 0xFF;
                }
            }
            finally
            {
                ExitModeSwitchGate();
            }
        }

        /// <summary>
        /// First click applies immediately. Further clicks only update the pending mode;
        /// after the EC settle window the last pending mode is applied once (timer does not reset).
        /// </summary>
        private void ScheduleTrailingModeApply()
        {
            CancellationToken token;
            lock (ModeSwitchSync)
            {
                if (_modeSwitchTrailingCts != null)
                    return;
                _modeSwitchTrailingCts = new CancellationTokenSource();
                token = _modeSwitchTrailingCts.Token;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(AcerOperatingModeTiming.TransitionDelay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (!await TryEnterModeSwitchGateAsync()) return;
                try
                {
                    if (token.IsCancellationRequested || _disposed) return;

                    CancellationTokenSource? spent;
                    lock (ModeSwitchSync)
                    {
                        spent = _modeSwitchTrailingCts;
                        _modeSwitchTrailingCts = null;
                    }
                    spent?.Dispose();

                    byte toApply;
                    lock (ModeSwitchSync)
                        toApply = _pendingHardwareMode;
                    if (toApply == 0xFF)
                    {
                        lock (ModeSwitchSync)
                            _modeSwitchCooldownActive = false;
                        return;
                    }

                    bool alreadyApplied;
                    lock (ModeSwitchSync)
                        alreadyApplied = toApply == _lastAppliedHardwareMode;
                    bool applied;
                    if (alreadyApplied)
                    {
                        applied = true;
                    }
                    else if (_dispatcher is not null && !_dispatcher.CheckAccess())
                    {
                        var uiTask = await _dispatcher.InvokeAsync(() => ApplyModeSwitchCoreAsync(toApply)).Task.ConfigureAwait(false);
                        applied = await uiTask.ConfigureAwait(false);
                    }
                    else
                    {
                        applied = await ApplyModeSwitchCoreAsync(toApply).ConfigureAwait(false);
                    }

                    bool morePending;
                    lock (ModeSwitchSync)
                    {
                        _lastAppliedHardwareMode = applied ? toApply : (byte)0xFF;
                        if (_pendingHardwareMode == toApply)
                        {
                            _pendingHardwareMode = 0xFF;
                            // A queued switch starts its own cooldown, even if no new click is waiting yet.
                            _modeSwitchCooldownActive = applied;
                            morePending = applied;
                        }
                        else
                        {
                            // Another mode was chosen while applying; keep cooldown and wait again.
                            _modeSwitchCooldownActive = true;
                            morePending = true;
                        }
                    }

                    if (morePending)
                        ScheduleTrailingModeApply();
                }
                catch (OperationCanceledException)
                {
                    lock (ModeSwitchSync)
                        _modeSwitchCooldownActive = false;
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"[PowerMode] Trailing mode apply failed: {ex.Message}");
                    lock (ModeSwitchSync)
                        _modeSwitchCooldownActive = false;
                }
                finally
                {
                    ExitModeSwitchGate();
                }
            });
        }

        internal bool IsModeSelectionPending()
        {
            lock (ModeSwitchSync)
                return _pendingHardwareMode != 0xFF || _modeSwitchCooldownActive;
        }

        // The mode ApplyModeSwitchAsync is applying; the displayed mode only follows when the laptop accepted it.
        private byte? _directSwitchMode;

        internal byte PeekPendingOrActiveMode()
        {
            lock (ModeSwitchSync)
            {
                if (_pendingHardwareMode != 0xFF) return _pendingHardwareMode;
                return _directSwitchMode ?? ActivePowerMode;
            }
        }

        private byte? _modeBeforeTurboToggle;

        /// <summary>
        /// Resolves the next power mode for a physical chassis Mode / Turbo button press
        /// according to the user's configured ModeKeyAction (CycleModes or ToggleTurbo).
        /// </summary>
        internal byte ResolveNextModeKeyTarget(byte current, string? modeKeyAction)
        {
            if (string.Equals(modeKeyAction?.Trim(), "ToggleTurbo", StringComparison.OrdinalIgnoreCase))
            {
                byte turboTarget = IsPowerModeSupported(0x05)
                    ? (byte)0x05
                    : (IsPowerModeSupported(0x04) ? (byte)0x04 : (byte)0xFF);
                if (turboTarget == 0xFF)
                    return CyclePerformanceMode(current);

                if (current == turboTarget)
                {
                    byte restore = _modeBeforeTurboToggle is byte prev && prev != turboTarget && IsPowerModeSupported(prev)
                        ? prev
                        : ResolveSupportedPowerMode(0x01);
                    return restore;
                }

                _modeBeforeTurboToggle = current;
                return turboTarget;
            }

            return CyclePerformanceMode(current);
        }

        /// <summary>
        /// Chassis / turbo key order across supported hardware modes in canonical order:
        /// Eco → Quiet → Balanced → Performance → Turbo → wrap (skipping unsupported modes).
        /// </summary>
        internal byte CyclePerformanceMode(byte current)
        {
            var ordered = new System.Collections.Generic.List<byte>(ProfileManager.AllModes.Count);
            foreach (byte m in ProfileManager.AllModes)
            {
                if (IsPowerModeSupported(m))
                    ordered.Add(m);
            }
            if (ordered.Count == 0)
                return 0x01;
            int idx = ordered.IndexOf(current);
            if (idx < 0)
                return ordered[0];
            return ordered[(idx + 1) % ordered.Count];
        }

        /// <summary>Applies a mode immediately. Returns false when the hardware did not accept it.</summary>
        internal async Task<bool> ApplyModeSwitchAsync(byte mode, bool applyCustomLimits = true)
        {
            lock (ModeSwitchSync) _directSwitchMode = mode;
            CancelPendingModeSwitch();
            if (!await TryEnterModeSwitchGateAsync()) return false;
            try
            {
                bool applied = await ApplyModeSwitchCoreAsync(mode, applyCustomLimits);
                // A mode chosen in the meantime stays pending: it is newer and waits for the gate.
                lock (ModeSwitchSync)
                    _lastAppliedHardwareMode = applied ? mode : (byte)0xFF;
                return applied;
            }
            finally
            {
                lock (ModeSwitchSync)
                    if (_directSwitchMode == mode) _directSwitchMode = null;
                ExitModeSwitchGate();
            }
        }

        private void CancelPendingModeSwitch()
        {
            lock (ModeSwitchSync)
            {
                _modeSwitchTrailingCts?.Cancel();
                _modeSwitchTrailingCts?.Dispose();
                _modeSwitchTrailingCts = null;
                _pendingHardwareMode = 0xFF;
                _modeSwitchCooldownActive = false;
            }
        }

        private async Task<bool> TryEnterModeSwitchGateAsync()
        {
            if (_disposed) return false;
            if (_modeSwitchGate is null) return true;
            try
            {
                await _modeSwitchGate.WaitAsync().ConfigureAwait(true);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            if (_disposed)
            {
                ExitModeSwitchGate();
                return false;
            }

            return true;
        }

        private void ExitModeSwitchGate()
        {
            if (_modeSwitchGate is null) return;
            try { _modeSwitchGate.Release(); }
            catch (ObjectDisposedException) { }
            catch (SemaphoreFullException) { }
        }

        private void DrainAndDisposeModeSwitchGate()
        {
            CancelPendingModeSwitch();
            try
            {
                if (_modeSwitchGate.Wait(TimeSpan.FromSeconds(3)))
                    _modeSwitchGate.Release();
            }
            catch (ObjectDisposedException) { }
            catch (SemaphoreFullException) { }

            try { _modeSwitchGate.Dispose(); }
            catch (ObjectDisposedException) { }
        }

        private int _modeReadbackVersion;
        internal int[]? ModeReadbackDelaysMs { get; set; }

        private async Task<bool> ApplyModeSwitchCoreAsync(byte mode, bool applyCustomLimits = true)
        {
            if (!IsPowerModeSupported(mode)) return false;
            if (applyCustomLimits && IsHardwareTuningEnabled)
            {
                IsBusy = true;
                try
                {
                    var result = await Task.Run(() => ApplySavedDriverTuning(mode));
                    if (!result.Success) throw new InvalidOperationException(result.Status);
                    DiagnosticMessage = result.Status;
                }
                catch (Exception ex)
                {
                    DiagnosticMessage = $"Could not apply automatic tuning: {ex.Message}";
                    await RefreshModeAfterFailedSwitchAsync();
                    return false;
                }
                finally { IsBusy = false; }
            }
            else
            {
                bool changed;
                try { changed = await Task.Run(() => _hw.SetPowerMode(mode)); }
                catch (Exception ex)
                {
                    AppLogger.Error($"Acer mode switch failed: {ex}");
                    DiagnosticMessage = $"Could not switch Acer mode: {ex.Message}";
                    await RefreshModeAfterFailedSwitchAsync();
                    return false;
                }
                if (!changed)
                {
                    DiagnosticMessage = mode == 0x05
                        ? (!IsAcConnected
                            ? "Turbo mode requires AC power."
                            : "Turbo mode was rejected by EC firmware (may be unsupported on this model or require higher battery charge).")
                        : "Could not switch Acer mode.";
                    await RefreshModeAfterFailedSwitchAsync();
                    return false;
                }
            }
            RememberSourceProfile(mode);
            NotifyConfirmedPowerMode(mode);
            if (!await ApplyCpuBoostForModeAsync(mode))
                DiagnosticMessage = "Mode selected, but CPU boost failed.";
            await Task.Run(ReloadFansAfterModeSwitch).ConfigureAwait(true);
            PersistSessionSettings();
            TriggerKeyboardModeFlash(mode);
            ApplyGpuThermalTargetForMode(mode);
            if (mode == 0x05)
                SchedulePowerModeReadbackVerification(mode);
            return true;
        }

        // Runs off the UI thread: the fan gate stays taken while a failing fan write is retried.
        private void ReloadFansAfterModeSwitch()
        {
            ForgetFanStateAfterFirmwareReset();
            RestoreFanMode();
        }

        private bool _hasCustomGpuThermalTargetApplied;

        private void ApplyGpuThermalTargetForMode(byte mode)
        {
            if (_disposed) return;
            try
            {
                var tuning = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().Tuning;
                var profile = mode switch
                {
                    0 => tuning.Quiet,
                    1 => tuning.Balanced,
                    4 => tuning.Performance,
                    5 => tuning.Turbo,
                    6 => tuning.Eco,
                    _ => null
                };
                if (profile is null) return;
                if (profile.GpuThermalTargetCelsius.HasValue)
                {
                    int target = profile.GpuThermalTargetCelsius.Value;
                    _hasCustomGpuThermalTargetApplied = true;
                    _ = Task.Run(() => NitroController.Gpu.GpuThermalTargetController.Apply(target));
                }
                else if (_hasCustomGpuThermalTargetApplied)
                {
                    _hasCustomGpuThermalTargetApplied = false;
                    _ = Task.Run(() => NitroController.Gpu.GpuThermalTargetController.Apply(null));
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        private void SchedulePowerModeReadbackVerification(byte requestedMode)
        {
            int version = System.Threading.Interlocked.Increment(ref _modeReadbackVersion);
            int[] delays = ModeReadbackDelaysMs ?? [1200, 4500];
            _ = VerifyPowerModeStuckAsync(requestedMode, version, delays);
        }

        private async Task VerifyPowerModeStuckAsync(byte requestedMode, int version, int[] delaysMs)
        {
            foreach (int delay in delaysMs)
            {
                if (delay > 0)
                    await Task.Delay(delay).ConfigureAwait(true);
                if (_disposed || version != System.Threading.Volatile.Read(ref _modeReadbackVersion))
                    return;
                if (ActivePowerMode != requestedMode)
                    return;

                byte? actual = null;
                try { actual = await Task.Run(() => _hw.TryGetPowerMode(out byte current) ? (byte?)current : null).ConfigureAwait(true); }
                catch (Exception ex) { AppLogger.Error($"Mode readback check failed: {ex.Message}"); return; }

                if (_disposed || version != System.Threading.Volatile.Read(ref _modeReadbackVersion))
                    return;

                if (actual.HasValue && actual.Value != requestedMode)
                {
                    string reqName = ProfileManager.IsSupportedMode(requestedMode) ? ProfileManager.ModeToProfileName(requestedMode) : $"0x{requestedMode:X2}";
                    string actName = ProfileManager.IsSupportedMode(actual.Value) ? ProfileManager.ModeToProfileName(actual.Value) : $"0x{actual.Value:X2}";
                    AppLogger.Error(
                        $"[PowerMode] EC firmware reverted {reqName} (0x{requestedMode:X2}) back to {actName} (0x{actual.Value:X2}) after {delay} ms " +
                        $"(AC={IsAcConnected}, Model='{NitroController.Core.Hardware.AcerModel.ProductName}').");
                    lock (ModeSwitchSync)
                    {
                        _lastAppliedHardwareMode = actual.Value;
                    }
                    ActivePowerMode = actual.Value;
                    UpdateModeName(actual.Value);
                    NotifyModeSelectionsChanged();
                    _ = Task.Run(ReloadFansAfterModeSwitch);
                    DiagnosticMessage = requestedMode == 0x05
                        ? $"Turbo mode was reverted to {actName} by EC firmware (requires AC power, sufficient battery/adapter capacity, and model support)."
                        : $"{reqName} mode was reverted to {actName} by EC firmware.";
                    return;
                }
            }
        }

        private async Task RefreshModeAfterFailedSwitchAsync()
        {
            byte? actual = null;
            try { actual = await Task.Run(() => _hw.TryGetPowerMode(out byte current) ? (byte?)current : null); }
            catch (Exception ex) { AppLogger.Error($"Could not read Acer mode after failed switch: {ex}"); }
            ActivePowerMode = actual ?? 0xFF;
            UpdateModeName(ActivePowerMode);
            NotifyModeSelectionsChanged();
        }

        internal void ApplyPowerProfileForSource(PowerSourceKind source)
        {
            if (source == PowerSourceKind.Unknown || _suppressPowerProfile || _isRestoringSession || _disposed)
                return;

            // Windows repeats battery events while unplugged. They must not undo the power-loss downgrade.
            if (source == PowerSourceKind.Battery && _prePowerLossAcMode.HasValue && PeekPendingOrActiveMode() == 0x01)
                return;

            byte rawMode = ProfileManager.SourceProfileMode(ProfileIndexFor(source));
            byte mode = ResolveSupportedPowerMode(rawMode, preferLowest: source == PowerSourceKind.Battery);
            if (PeekPendingOrActiveMode() == mode)
            {
                _ = Task.Run(RestoreFanMode);
                return;
            }

            CancelPendingModeSwitch();
            _ = ApplyModeSwitchAsync(mode);
        }

        private int ProfileIndexFor(PowerSourceKind source) => source switch
        {
            PowerSourceKind.Battery => ProfileManager.BatterySourceProfileIndexOrDefault(BatteryPowerModeIndex),
            _ => AcPowerModeIndex
        };

        private void RememberSourceProfile(byte mode)
        {
            if (_suppressPowerProfile)
                return;
            // Power-loss protection picked this mode, not the user: keep their own battery profile.
            if (mode == 0x01 && _prePowerLossAcMode.HasValue && _currentPowerSource == PowerSourceKind.Battery)
                return;

            int index = ProfileManager.SourceProfileIndex(mode);
            _suppressPowerProfile = true;
            switch (_currentPowerSource)
            {
                case PowerSourceKind.Battery:
                    if (BatteryPowerModeIndex != index)
                        BatteryPowerModeIndex = index;
                    break;
                default:
                    if (AcPowerModeIndex != index)
                        AcPowerModeIndex = index;
                    break;
            }
            _suppressPowerProfile = false;
        }

        partial void OnAcPowerModeIndexChanged(int value)
        {
            OnPropertyChanged(nameof(SelectedAcPowerModeName));
            if (_suppressPowerProfile || value < 0)
                return;

            PersistSessionSettings();
            if (_currentPowerSource == PowerSourceKind.Ac)
                ApplyPowerProfileForSource(_currentPowerSource);
        }


        partial void OnBatteryPowerModeIndexChanged(int value)
        {
            OnPropertyChanged(nameof(SelectedBatteryPowerModeName));
            if (_suppressPowerProfile)
                return;

            if (value < 0 || value >= ProfileManager.SourceProfileNames.Length)
            {
                _suppressPowerProfile = true;
                BatteryPowerModeIndex = ProfileManager.SourceProfileIndex(
                    ResolveSupportedPowerMode(ProfileManager.DefaultBatterySourceMode, preferLowest: true));
                _suppressPowerProfile = false;
                PersistSessionSettings();
                if (_currentPowerSource == PowerSourceKind.Battery)
                    ApplyPowerProfileForSource(PowerSourceKind.Battery);
                return;
            }

            PersistSessionSettings();
            if (_currentPowerSource == PowerSourceKind.Battery)
                ApplyPowerProfileForSource(PowerSourceKind.Battery);
        }

        partial void OnIsBatteryEnergySaverEnabledChanged(bool value)
        {
            if (_suppressPowerProfile)
                return;

            PersistSessionSettings();
            _ = _energySaverWorker.Submit(value);
        }

        private void NotifyModeSelectionsChanged()
        {
            OnPropertyChanged(nameof(IsEcoActive));
            OnPropertyChanged(nameof(IsQuietActive));
            OnPropertyChanged(nameof(IsBalancedActive));
            OnPropertyChanged(nameof(IsPerformActive));
            OnPropertyChanged(nameof(IsTurboActive));
            OnPropertyChanged(nameof(IsEcoOrQuietActive));
            OnPropertyChanged(nameof(EcoOrQuietModeName));
            OnPropertyChanged(nameof(EcoOrQuietModeParam));
            OnPropertyChanged(nameof(IsTurboModeSupported));
            OnPropertyChanged(nameof(IsTurboSupported));
            OnPropertyChanged(nameof(SupportedModeTileColumns));
            OnPropertyChanged(nameof(AvailableSourceProfileNames));
            OnPropertyChanged(nameof(SelectedAcPowerModeName));
            OnPropertyChanged(nameof(SelectedBatteryPowerModeName));
        }

        private void UpdateModeName(byte mode)
        {
            PowerModeName = GetModeTitle(mode);
            ActiveModeWattageInfo = "N/A";
        }

        [RelayCommand]
        public async Task SetCpuBoostAsync(string boostModeStr)
        {
            if (!int.TryParse(boostModeStr, out int boostVal))
                return;
            byte mode = ActivePowerMode;
            int index = mode switch { 0x06 => 0, 0x00 => 1, 0x04 => 3, 0x05 => 4, _ => 2 };
            int boost = Math.Clamp(boostVal, 0, 6);
            SetCpuBoostForModeIndex(index, boost);
            try
            {
                TuningStore.Update(cfg =>
                {
                    var profile = mode switch
                    {
                        0 => cfg.Tuning.Quiet,
                        1 => cfg.Tuning.Balanced,
                        4 => cfg.Tuning.Performance,
                        5 => cfg.Tuning.Turbo,
                        6 => cfg.Tuning.Eco,
                        _ => cfg.Tuning.Balanced
                    };
                    profile.CpuBoostMode = boost;
                    profile.CpuBoost = boost > 0;
                });
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            if (!await TryEnterModeSwitchGateAsync()) return;
            try
            {
                if (!_disposed && ActivePowerMode == mode)
                    await ApplyCpuBoostForModeAsync(mode);
            }
            finally { ExitModeSwitchGate(); }
        }

        internal static string GetCpuBoostModeName(int boostMode) =>
            CpuBoostModeNames[Math.Clamp(boostMode, 0, CpuBoostModeNames.Length - 1)];

        partial void OnCpuBoostModeChanged(int value)
        {
            int boost = Math.Clamp(value, 0, 6);
            CpuBoostModeName = GetCpuBoostModeName(boost);

        }
    }
}
