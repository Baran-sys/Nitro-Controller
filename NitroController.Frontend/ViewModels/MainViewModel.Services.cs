using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        // Acer OEM Services Debloater
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsAcerServicesEnabled))]
        private bool _isAcerServicesDebloated = false;
        [ObservableProperty] private string _debloaterStatusText = "Acer OEM Services: Active";
        public bool IsAcerServicesEnabled => !IsAcerServicesDebloated;

        // Battery Care Limit, Health & Calibration
        [ObservableProperty] private bool _isBatteryLimitEnabled = true;
        [ObservableProperty] private int _batteryLimitPercent = 80;
        [ObservableProperty] private string _batteryHealthSummary = "Health: Reading...";
        [ObservableProperty] private bool _isAutoDowngradeOnPowerLossEnabled = false;
        [ObservableProperty] private bool _isBatteryCalibrationSupported = false;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(BatteryCalibrationActionText))]
        private bool _isBatteryCalibrationRunning = false;
        [ObservableProperty] private string _batteryCalibrationStatusText = string.Empty;
        private readonly NitroController.Battery.BatteryCalibrationEtaEstimator _batteryCalibrationEta = new();
        private DateTimeOffset _lastCalibrationHardwareCheckUtc = DateTimeOffset.MinValue;
        public string BatteryCalibrationActionText => LocalizationService.Translate(IsBatteryCalibrationRunning ? "Stop" : "Start");

        public async Task RefreshBatteryCalibrationStateAsync()
        {
            if (_disposed || _hw is null) return;
            try
            {
                var (supported, active) = await Task.Run(() =>
                {
                    bool ok = _hw.TryGetBatteryCalibrationStatus(out bool sup, out bool act);
                    return (ok && sup, ok && sup && act);
                });
                if (_disposed) return;
                IsBatteryCalibrationSupported = supported;
                IsBatteryCalibrationRunning = active;
                if (active)
                {
                    NitroController.Battery.KeepAwakeController.SetCalibrationWakeLock(true);
                    if (string.IsNullOrEmpty(BatteryCalibrationStatusText))
                        BatteryCalibrationStatusText = "Calibration active — keep AC connected.";
                }
                else
                {
                    NitroController.Battery.KeepAwakeController.SetCalibrationWakeLock(false);
                    BatteryCalibrationStatusText = string.Empty;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"RefreshBatteryCalibrationStateAsync failed: {ex.Message}");
                IsBatteryCalibrationSupported = false;
            }
        }

        [RelayCommand]
        public Task ToggleBatteryCalibrationAsync() => InBatteryLimitOrderAsync(ToggleBatteryCalibrationCoreAsync);

        private async Task ToggleBatteryCalibrationCoreAsync()
        {
            if (_disposed || !IsBatteryCalibrationSupported) return;
            bool start = !IsBatteryCalibrationRunning;
            if (start && !IsAcConnected)
            {
                DiagnosticMessage = "Connect the AC adapter before starting battery calibration.";
                BatteryCalibrationStatusText = DiagnosticMessage;
                return;
            }

            IsBusy = true;
            try
            {
                // Temporarily release 80% charge limit on hardware before starting calibration so
                // the EC can complete the full 100% -> 5% -> 100% cycle (without altering saved user preference).
                if (start && IsBatteryLimitEnabled)
                {
                    await Task.Run(() => _hw.SetTemporaryBatteryChargeLimit(0));
                }

                bool ok = await Task.Run(() => _hw.SetBatteryCalibration(start));
                if (_disposed) return;
                if (!ok)
                {
                    if (start && IsBatteryLimitEnabled)
                        _ = Task.Run(() => _hw.SetBatteryChargeLimit(1));
                    DiagnosticMessage = start
                        ? "Could not start battery calibration on firmware."
                        : "Could not stop battery calibration on firmware.";
                    return;
                }

                IsBatteryCalibrationRunning = start;
                NitroController.Battery.KeepAwakeController.SetCalibrationWakeLock(start);
                _batteryCalibrationEta.Reset();
                _lastCalibrationHardwareCheckUtc = DateTimeOffset.UtcNow;

                if (start)
                {
                    BatteryCalibrationStatusText = "Calibration active — charging/discharging cycle in progress (system stays awake; screen may sleep).";
                    DiagnosticMessage = "Battery calibration started (system will stay awake).";
                }
                else
                {
                    BatteryCalibrationStatusText = string.Empty;
                    DiagnosticMessage = "Battery calibration stopped.";
                    if (IsBatteryLimitEnabled)
                        _ = Task.Run(() => _hw.SetBatteryChargeLimit(1));
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"ToggleBatteryCalibrationAsync({start}) failed: {ex.Message}");
                DiagnosticMessage = $"Battery calibration error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        internal void UpdateBatteryCalibrationProgress(NitroController.Battery.BatteryPowerReading? reading)
        {
            if (!IsBatteryCalibrationRunning || _disposed) return;
            var now = DateTimeOffset.UtcNow;

            if (reading is { } bp)
            {
                // A failed reading also says "not on AC", but then it has no percentage.
                if (!bp.IsAcConnected && bp.BatteryPercent is not null)
                {
                    // AC adapter was disconnected mid-calibration: cleanly abort and restore limit.
                    IsBatteryCalibrationRunning = false;
                    NitroController.Battery.KeepAwakeController.SetCalibrationWakeLock(false);
                    _batteryCalibrationEta.Reset();
                    BatteryCalibrationStatusText = LocalizationService.Translate("Calibration cancelled — AC adapter disconnected.");
                    DiagnosticMessage = BatteryCalibrationStatusText;
                    _ = Task.Run(() =>
                    {
                        _hw.SetBatteryCalibration(false);
                        if (IsBatteryLimitEnabled) _hw.SetBatteryChargeLimit(1);
                    });
                    return;
                }

                if (bp.BatteryPercent is float pct && !float.IsNaN(pct))
                {
                    double clampedPct = Math.Clamp(pct, 0.0, 100.0);
                    // During calibration on AC, EC deliberately discharges while plugged in (DischargingOnAc).
                    bool isDischargingPhase = bp.State is NitroController.Battery.BatteryPowerState.Discharging
                        or NitroController.Battery.BatteryPowerState.DischargingOnAc;
                    double target = isDischargingPhase ? 5.0 : 100.0;
                    var eta = _batteryCalibrationEta.Update(clampedPct, target, now);
                    string phase = LocalizationService.Translate(isDischargingPhase ? "Discharging" : "Charging");
                    string etaPart = eta is { TotalMinutes: >= 1 } t
                        ? $" • ETA ~{(int)t.TotalHours}h {t.Minutes:00}m"
                        : string.Empty;
                    BatteryCalibrationStatusText = $"{LocalizationService.Translate("Calibration active")} ({phase}, {clampedPct:0}%{etaPart})";
                }
            }

            // Re-poll firmware calibration flag every 30s so completion releases wake-lock automatically.
            if ((now - _lastCalibrationHardwareCheckUtc).TotalSeconds >= 30.0)
            {
                _lastCalibrationHardwareCheckUtc = now;
                _ = Task.Run(() =>
                {
                    if (_hw.TryGetBatteryCalibrationStatus(out bool sup, out bool active) && (!sup || !active))
                    {
                        _dispatcher.BeginInvoke(() =>
                        {
                            if (_disposed || !IsBatteryCalibrationRunning) return;
                            IsBatteryCalibrationRunning = false;
                            NitroController.Battery.KeepAwakeController.SetCalibrationWakeLock(false);
                            BatteryCalibrationStatusText = string.Empty;
                            DiagnosticMessage = "Battery calibration completed.";
                            if (IsBatteryLimitEnabled)
                                _ = Task.Run(() => _hw.SetBatteryChargeLimit(1));
                            _ = RefreshBatteryHealthAsync();
                        });
                    }
                });
            }
        }

        partial void OnIsAutoDowngradeOnPowerLossEnabledChanged(bool value)
        {
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.Battery.AutoDowngradeOnPowerLoss = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value
                ? "Power-loss protection enabled (auto-downgrades Turbo/Performance on AC loss)."
                : "Power-loss protection disabled.";
        }

        [RelayCommand]
        public async Task RefreshBatteryHealthAsync()
        {
            if (_disposed) return;
            try
            {
                var health = await Task.Run(() =>
                {
                    var snapshot = NitroController.Battery.BatteryHealthReader.Read();
                    try { NitroController.Battery.BatteryHealthHistoryStore.Instance.Record(snapshot); }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    return snapshot;
                });
                if (_disposed) return;
                BatteryHealthSummary = health.FormatSummary();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"BatteryHealthReader failed: {ex.Message}");
                BatteryHealthSummary = "Battery health: Unavailable";
            }
        }

        // Platform Features
        private int _smartBoostEpoch;
        private LatestBackgroundWorker<(int Mode, int Epoch)>? _smartBoostWorker;
        private LatestBackgroundWorker<(int Mode, int Epoch)> SmartBoostWorker => _smartBoostWorker ??= new(
            req =>
            {
                if (req.Epoch == System.Threading.Volatile.Read(ref _smartBoostEpoch))
                    WriteSmartBoost(req.Mode);
            },
            (_, latest) => latest);

        private NitroController.Core.Services.SmartBoostController? _smartBoost;
        public NitroController.Core.Services.SmartBoostController SmartBoost =>
            _smartBoost ??= new(mode => SmartBoostWorker.Submit((mode, System.Threading.Volatile.Read(ref _smartBoostEpoch))));
        [ObservableProperty] private bool _isSmartBoostEnabled = true;

        internal bool IsEffectiveSmartBoostEnabled => IsHardwareTuningEnabled && IsSmartBoostEnabled;

        internal void BumpSmartBoostEpoch() => System.Threading.Interlocked.Increment(ref _smartBoostEpoch);

        internal void SyncSmartBoostEffectiveState()
        {
            bool enabled = IsEffectiveSmartBoostEnabled;
            SmartBoost.IsEnabled = enabled;
            UpdateSmartBoostDemand();
            if (!enabled)
            {
                // Bump epoch first so any queued throttling step is dropped, then restore base mode on the fresh epoch.
                BumpSmartBoostEpoch();
                SmartBoost.Reset();
            }
        }

        internal void UpdateSmartBoostDemand()
        {
            bool active = !_disposed && IsEffectiveSmartBoostEnabled && SmartBoost.BasePerfBoostMode > 0;
            NitroController.Core.Services.TelemetryCoordinator.SetDemand(NitroController.Core.Services.TelemetryDemand.SmartBoost, active);
        }

        partial void OnIsSmartBoostEnabledChanged(bool value)
        {
            SyncSmartBoostEffectiveState();
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.SmartBoostEnabled = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value ? "Smart Boost enabled." : "Smart Boost disabled.";
        }

        [ObservableProperty] private bool _isRunOnStartupEnabled = false;
        [ObservableProperty] private string _bootLightingNote = string.Empty;
        [ObservableProperty] private bool _isBootSoundEnabled = false;
        [ObservableProperty] private bool _isTrayIconDisabled = false;
        [ObservableProperty] private bool _isFanDiagnosticsLogEnabled = false;
        [ObservableProperty] private bool _isAdaptiveIdlePollingEnabled = true;
        [ObservableProperty] private bool _isKeepAwakeEnabled = false;
        [ObservableProperty] private bool _isShowCpuTempInTrayEnabled = false;
        [ObservableProperty] private bool _isModeFlashEnabled = true;
        [ObservableProperty] private bool _isWindowPinned = false;
        [ObservableProperty] private bool _isOpenNearTrayEnabled = false;
        [ObservableProperty] private bool _isWinKeyLocked = false;
        [ObservableProperty] private bool _isGlobalHotkeyEnabled = true;
        [ObservableProperty] private bool _isLockKeyOsdEnabled = true;
        [ObservableProperty] private bool _isMediaFlyoutEnabled = true;
        [ObservableProperty] private bool _isMediaFlyoutAutoShowEnabled = false;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OneTimeFullChargeActionText))]
        private bool _isOneTimeFullChargeActive = false;

        public string OneTimeFullChargeActionText => LocalizationService.Translate(IsOneTimeFullChargeActive ? "Cancel" : "Start");
        public bool IsRgbControlSupported => _hw?.IsRgbAvailable ?? false;

        [RelayCommand]
        public void ToggleWindowPinned()
        {
            IsWindowPinned = !IsWindowPinned;
        }

        partial void OnIsWindowPinnedChanged(bool value)
        {
            if (_disposed) return;
            try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.WindowPinned = value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = LocalizationService.Translate(value ? "Window pinned open." : "Window auto-hide restored.");
        }

        partial void OnIsWinKeyLockedChanged(bool value)
        {
            Services.KeyboardHook.WinKeyLocked = value;
            if (_disposed) return;
            DiagnosticMessage = LocalizationService.Translate(value ? "Windows key locked." : "Windows key unlocked.");
        }

        partial void OnIsGlobalHotkeyEnabledChanged(bool value)
        {
            Services.KeyboardHook.GlobalToggleShortcutEnabled = value;
            if (_disposed) return;
            try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.GlobalToggleShortcutEnabled = value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        partial void OnIsLockKeyOsdEnabledChanged(bool value)
        {
            Services.KeyboardHook.LockKeyOsdEnabled = value;
            if (_disposed) return;
            try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.LockKeyOsdEnabled = value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        partial void OnIsMediaFlyoutEnabledChanged(bool value)
        {
            if (App.MediaSession is not null)
                App.MediaSession.Enabled = value;
            if (_disposed) return;
            try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.MediaFlyoutEnabled = value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        partial void OnIsMediaFlyoutAutoShowEnabledChanged(bool value)
        {
            if (App.MediaSession is not null)
                App.MediaSession.AutoShowOnTrackChange = value;
            if (_disposed) return;
            try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.MediaFlyoutAutoShowOnTrackChange = value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        // One at a time and in the order asked for, or the laptop may keep an older choice than the one shown.
        private readonly SemaphoreSlim _batteryLimitGate = new(1, 1);

        private async Task InBatteryLimitOrderAsync(Func<Task> change)
        {
            await _batteryLimitGate.WaitAsync();
            try { await change(); }
            finally { _batteryLimitGate.Release(); }
        }

        [RelayCommand]
        public Task ToggleOneTimeFullChargeAsync() => InBatteryLimitOrderAsync(ToggleOneTimeFullChargeCoreAsync);

        private async Task ToggleOneTimeFullChargeCoreAsync()
        {
            if (_disposed) return;
            bool enable = !IsOneTimeFullChargeActive;
            if (enable && !IsAcConnected && _hw.GetPowerSource() == NitroController.Core.Services.PowerSourceKind.Battery)
            {
                DiagnosticMessage = LocalizationService.Translate("Connect the AC adapter to start a one-time 100% charge.");
                return;
            }

            IsBusy = true;
            // Set flag before calling into EC/WMI so Windows PowerModes.StatusChange fired as charging
            // begins cannot race and immediately re-apply the 80% limit.
            IsOneTimeFullChargeActive = enable;
            try
            {
                bool ok = await Task.Run(() => WriteBatteryLimit(!enable && IsBatteryLimitEnabled));
                if (_disposed) return;
                if (!ok)
                {
                    IsOneTimeFullChargeActive = !enable;
                    DiagnosticMessage = LocalizationService.Translate("Could not update battery charge limit.");
                    return;
                }

                // Keep persisted 80% preference intact when temporarily releasing the limit for a one-time full charge.
                if (enable && IsBatteryLimitEnabled)
                {
                    try { NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = true); }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }

                BatteryLimitPercent = enable || !IsBatteryLimitEnabled ? 100 : 80;
                DiagnosticMessage = LocalizationService.Translate(enable
                    ? "One-time 100% charge active — will return to 80% automatically when full or unplugged."
                    : "One-time 100% charge cancelled; 80% limit restored.");
            }
            catch
            {
                IsOneTimeFullChargeActive = !enable;
                throw;
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>A calibration has to reach 100%, so until it ends the 80% limit is only saved.</summary>
        private bool WriteBatteryLimit(bool enabled)
        {
            if (!enabled || !IsBatteryCalibrationRunning) return _hw.SetBatteryChargeLimit(enabled ? 1 : 0);
            if (!_hw.SetTemporaryBatteryChargeLimit(0)) return false;
            ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = true);
            return true;
        }

        internal void CompleteOneTimeFullChargeReset()
        {
            if (!IsOneTimeFullChargeActive || _disposed) return;
            IsOneTimeFullChargeActive = false;
            if (IsBatteryLimitEnabled)
            {
                BatteryLimitPercent = 80;
                _ = Task.Run(() => WriteBatteryLimit(true));
                DiagnosticMessage = LocalizationService.Translate("One-time 100% charge complete — 80% battery limit restored.");
            }
        }

        internal void CheckOneTimeFullChargeAutoReset(NitroController.Battery.BatteryPowerReading reading)
        {
            if (!IsOneTimeFullChargeActive || _disposed) return;
            if (!reading.HasBattery && reading.BatteryPercent is null) return;
            bool fullReached = reading.BatteryPercent is float pct && !float.IsNaN(pct) && pct >= 99.0f;
            bool unplugged = reading.HasBattery && !reading.IsAcConnected;
            if (!fullReached && !unplugged) return;

            CompleteOneTimeFullChargeReset();
        }

        internal string GetActiveFanControlModeLabel()
        {
            var profile = NitroController.Mode.FanCurveStorage.Load((byte)ActivePowerMode);
            return profile.ControlMode switch
            {
                NitroController.Mode.FanControlMode.Max => "Max",
                NitroController.Mode.FanControlMode.Custom => "Custom",
                _ => "Auto"
            };
        }

        /// <summary>Saves and applies a fan mode. Returns false when the hardware did not accept it.</summary>
        public async Task<bool> ApplyQuickFanModeAsync(string modeName)
        {
            // Fan settings belong to a mode: wait for a running switch, or the mode being left would get this one.
            if (!await TryEnterModeSwitchGateAsync()) return false;
            ExitModeSwitchGate();
            return await ApplyFanModeToActiveModeAsync(modeName);
        }

        /// <summary>For callers that already hold the mode switch gate.</summary>
        private async Task<bool> ApplyFanModeToActiveModeAsync(string modeName)
        {
            if (_disposed) return false;
            var mode = modeName switch
            {
                "Max" => NitroController.Mode.FanControlMode.Max,
                "Custom" => NitroController.Mode.FanControlMode.Custom,
                _ => NitroController.Mode.FanControlMode.Auto
            };
            byte active = (byte)ActivePowerMode;
            var profile = NitroController.Mode.FanCurveStorage.Load(active);
            profile.ControlMode = mode;
            // Applying would load the old mode again and look like success.
            if (!NitroController.Mode.FanCurveStorage.Save(active, profile))
            {
                DiagnosticMessage = "Fan mode could not be changed. The settings file cannot be written.";
                return false;
            }
            try
            {
                await ApplyFanProfileAsync();
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"ApplyQuickFanModeAsync({modeName}): {ex.Message}");
                return false;
            }
        }

        public IReadOnlyList<string> ModeToastPositionOptions { get; } =
            new[] { "Bottom Center", "Top Center", "Top Right", "Bottom Right", "Off" };

        public IReadOnlyList<string> ModeToastDurationOptions { get; } =
            new[] { "1.0 s", "1.8 s", "2.5 s", "3.5 s" };

        [ObservableProperty] private string _selectedModeToastPosition = "Bottom Center";
        [ObservableProperty] private string _selectedModeToastDuration = "1.8 s";

        internal static string ModeToastPositionToLabel(string? configValue) => configValue?.Trim() switch
        {
            "TopCenter" => "Top Center",
            "TopRight" => "Top Right",
            "BottomRight" => "Bottom Right",
            "Off" => "Off",
            _ => "Bottom Center"
        };

        internal static string ModeToastLabelToConfig(string? label) => label?.Trim() switch
        {
            "Top Center" => "TopCenter",
            "Top Right" => "TopRight",
            "Bottom Right" => "BottomRight",
            "Off" => "Off",
            _ => "BottomCenter"
        };

        internal static string ModeToastDurationToLabel(int ms) => ms switch
        {
            <= 1300 => "1.0 s",
            <= 2100 => "1.8 s",
            <= 3000 => "2.5 s",
            _ => "3.5 s"
        };

        internal static int ModeToastDurationLabelToMs(string? label) => label?.Trim() switch
        {
            "1.0 s" => 1000,
            "2.5 s" => 2500,
            "3.5 s" => 3500,
            _ => 1800
        };

        partial void OnSelectedModeToastPositionChanged(string value)
        {
            if (_disposed) return;
            string cfgVal = ModeToastLabelToConfig(value);
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.ModeToastPosition = cfgVal);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        partial void OnSelectedModeToastDurationChanged(string value)
        {
            if (_disposed) return;
            int ms = ModeToastDurationLabelToMs(value);
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.ModeToastDurationMs = ms);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        [RelayCommand]
        public void ToggleKeepAwake()
        {
            IsKeepAwakeEnabled = !IsKeepAwakeEnabled;
        }
        internal Action<bool>? TrayIconVisibilityHandler { get; set; }
        internal Action<bool>? TrayCpuTempDisplayHandler { get; set; }

        partial void OnIsAdaptiveIdlePollingEnabledChanged(bool value)
        {
            NitroController.Core.Services.TelemetryCoordinator.AdaptiveIdlePollingEnabled = value;
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.AdaptiveIdlePolling = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value ? "Adaptive idle polling enabled (3s when cool & hidden)." : "Adaptive idle polling disabled (1s fixed).";
        }

        partial void OnIsKeepAwakeEnabledChanged(bool value)
        {
            NitroController.Battery.KeepAwakeController.SetUserKeepAwake(value);
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.KeepAwakeEnabled = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value ? "Keep Awake enabled (screen & system stay on)." : "Keep Awake disabled.";
        }

        partial void OnIsShowCpuTempInTrayEnabledChanged(bool value)
        {
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.ShowCpuTempInTray = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            TrayCpuTempDisplayHandler?.Invoke(value);
            DiagnosticMessage = value ? "Tray icon now shows live CPU temperature." : "Tray icon restored to Nitro-Controller logo.";
        }

        partial void OnIsOpenNearTrayEnabledChanged(bool value)
        {
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.OpenNearTray = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        partial void OnIsModeFlashEnabledChanged(bool value)
        {
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.ModeFlashEnabled = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value ? "Keyboard mode-change flash enabled." : "Keyboard mode-change flash disabled.";
        }

        partial void OnIsFanDiagnosticsLogEnabledChanged(bool value)
        {
            NitroController.Core.Services.FanDiagnosticLogger.Shared.Enabled = value;
            UpdateFanDemand();
            if (_disposed) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.FanDiagnosticsLogEnabled = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            DiagnosticMessage = value ? "Fan diagnostic log enabled." : "Fan diagnostic log disabled.";
        }

        private bool _confirmingTrayDisable;

        partial void OnIsTrayIconDisabledChanged(bool value)
        {
            if (_disposed) return;
            if (value && !_isRestoringSession && !_confirmingTrayDisable && System.Windows.Application.Current?.MainWindow is { IsVisible: true } mw)
            {
                _confirmingTrayDisable = true;
                try
                {
                    var dialog = new Views.CustomModalDialog
                    {
                        Owner = mw,
                        Title = $"Nitro-Controller — {LocalizationService.Translate("Disable Tray Icon")}",
                        HeaderSubtitle = $" — {LocalizationService.Translate("Disable Tray Icon")}",
                        Message = LocalizationService.Translate("Hiding the system tray icon removes the taskbar shortcut. You can still reopen Nitro-Controller using the Nitro/Predator hotkey or by launching NitroController.exe again.\n\nHide the tray icon?"),
                        ConfirmText = LocalizationService.Translate("Disable Tray Icon"),
                        CancelText = LocalizationService.Translate("Cancel"),
                        ShowCancelButton = true
                    };
                    if (dialog.ShowDialog() != true)
                    {
                        IsTrayIconDisabled = false;
                        return;
                    }
                }
                finally
                {
                    _confirmingTrayDisable = false;
                }
            }
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.DisableTrayIcon = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            TrayIconVisibilityHandler?.Invoke(!value);
            DiagnosticMessage = value
                ? LocalizationService.Translate("Tray icon disabled.")
                : LocalizationService.Translate("Tray icon enabled.");
        }

        private int _startupPreferenceRevision;
        private int _startupPreferenceReads;
        private bool _startupPreferenceWriteInProgress;
        public bool CanChangeRunOnStartup => _startupPreferenceReads == 0 && !_startupPreferenceWriteInProgress;

        private Task? _startupPreferenceRefresh;
        internal Func<bool>? StartupPreferenceReader { get; set; }

        internal Task RefreshStartupPreferenceAsync()
        {
            if (_disposed) return Task.CompletedTask;
            // Opening Settings during initial discovery shares the active query.
            if (_startupPreferenceRefresh is { IsCompleted: false }) return _startupPreferenceRefresh;
            return _startupPreferenceRefresh = RefreshStartupPreferenceCoreAsync();
        }

        private async Task RefreshStartupPreferenceCoreAsync()
        {
            _startupPreferenceReads++;
            OnPropertyChanged(nameof(CanChangeRunOnStartup));
            try
            {
                int revision = _startupPreferenceRevision;
                var read = StartupPreferenceReader ?? StartupTaskService.ReconcileExistingTask;
                bool enabled = await Task.Run(read);
                if (!_disposed && revision == _startupPreferenceRevision)
                {
                    IsRunOnStartupEnabled = enabled;
                    BootLightingNote = UiText.BootLightingNote(enabled, StartupTaskService.BootLightingState);
                }
            }
            catch (Exception ex) { AppLogger.Error($"Startup preference read failed: {ex}"); }
            finally
            {
                _startupPreferenceReads--;
                OnPropertyChanged(nameof(CanChangeRunOnStartup));
            }
        }

        [RelayCommand]
        public void ExportSettings()
        {
            if (_disposed) return;
            try
            {
                var sfd = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Export Nitro-Controller Settings",
                    Filter = "JSON Files (*.json)|*.json",
                    FileName = "nitro-controller-backup.json",
                    DefaultExt = ".json"
                };

                if (sfd.ShowDialog() == true)
                {
                    NitroController.Core.Configuration.ConfigurationService.Instance.ExportToFile(sfd.FileName);
                    DiagnosticMessage = "Settings exported successfully.";
                }
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Export failed: {ex.Message}";
            }
        }

        [RelayCommand]
        public async Task ExportDiagnosticBundleAsync()
        {
            if (_disposed) return;
            try
            {
                var sfd = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Export Nitro-Controller Diagnostic Bundle",
                    Filter = "ZIP Archives (*.zip)|*.zip",
                    FileName = $"NitroController_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.zip",
                    DefaultExt = ".zip"
                };

                if (sfd.ShowDialog() != true)
                    return;

                IsBusy = true;
                DiagnosticMessage = "Building diagnostic bundle...";
                string zipPath = sfd.FileName;
                var verification = LastDeviceVerification;
                var result = await Task.Run(() =>
                {
                    string hwReport = NitroController.Core.Diagnostics.HardwareDiagnosticsReportBuilder
                        .BuildSanitizedReport(_hw, NitroController.Core.Services.TelemetryCoordinator.CurrentSnapshot, verification);
                    return NitroController.Core.Diagnostics.DiagnosticBundleBuilder.CreateBundle(
                        zipPath,
                        hardwareReport: hwReport,
                        deviceVerification: verification);
                });
                DiagnosticMessage = $"Diagnostic bundle saved ({result.IncludedEntries.Count} files).";
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Diagnostic bundle export failed: {ex}");
                DiagnosticMessage = $"Diagnostic export failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task CheckForUpdatesAsync()
        {
            if (_disposed) return;
            await Services.UpdateCheckService.CheckForUpdatesAsync(isManualCheck: true);
        }

        /// <summary>
        /// Shows everything the settings file now says. A value left as it was would be written over the imported one by
        /// the next save, at the latest when the app closes. The tuning switch stays as it is, also after a restart: limits of another laptop are not applied unasked.
        /// </summary>
        internal void ReloadImportedSettings()
        {
            ConfigurationService.Instance.Update(cfg => cfg.General.HardwareTuningEnabled = IsHardwareTuningEnabled);
            _lightingDebouncer.Cancel(); // An edit still waiting to be saved belongs to the old settings.
            LoadCoverLightingSettings();
            LoadRgbSettings();
            LoadSelectedLightingDevice();
            LoadTuningProfilesFromJson();
            bool energySaverWasOn = IsBatteryEnergySaverEnabled;
            LoadSessionPreferences();
            // Restoring the session only turns it on.
            if (energySaverWasOn && !IsBatteryEnergySaverEnabled) _ = _energySaverWorker.Submit(false);
            ReloadGameProfiles();
            var general = ConfigurationService.Instance.GetCurrent().General;
            LocalizationService.SetLanguage(general.Language);
            LoadModeKeyBinding(general);
            IsAutomationEnabled = general.AutomationEnabled;
            _automationEngine.ResetState();
            RefreshAutomationStatusSummary(general.AutomationRules?.Count ?? 0);
            InitializeGHelperFeatures();
            OnPropertyChanged(nameof(IsGlobalModeCycleHotkeyEnabled));
            OnPropertyChanged(nameof(SelectedHibernateAfterBatteryOption));
            OnPropertyChanged(nameof(SelectedBatteryBacklightTimeoutOption));
        }

        [RelayCommand]
        public async Task ImportSettingsAsync()
        {
            if (_disposed) return;
            try
            {
                var ofd = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Import Nitro-Controller Settings",
                    Filter = "JSON Files (*.json)|*.json",
                    Multiselect = false
                };

                if (ofd.ShowDialog() == true)
                {
                    IsBusy = true;
                    DiagnosticMessage = "Importing settings...";
                    await Task.Run(() => NitroController.Core.Configuration.ConfigurationService.Instance.ImportFromFile(ofd.FileName));
                    bool tuningStaysOff = !IsHardwareTuningEnabled
                        && ConfigurationService.Instance.GetCurrent().General.HardwareTuningEnabled;
                    ReloadImportedSettings();
                    _ = Task.Run(RefreshLcdOverdriveState);
                    OverlayBridge.StartIfNeeded();
                    // Before anything is restored, so an imported Safe Mode closes the drivers first.
                    bool safeModeApplied = ApplyImportedSafeMode();
                    await RestoreSessionSettingsAsync("import");
                    OnPropertyChanged(nameof(CpuSpeedLimitNames));
                    OnPropertyChanged(nameof(CpuSpeedLimitIndex));
                    await ApplyCpuFrequencyCapAsync();
                    OnPropertyChanged(nameof(BatteryCoreIndex));
                    await ApplyBatteryCoresAsync();
                    DiagnosticMessage = safeModeApplied
                        ? tuningStaysOff
                            ? "Settings imported. Tuning stays off; check the limits before you turn it on."
                            : "Settings imported successfully."
                        : LocalizationService.Translate("Anti-Cheat Safe Mode could not be changed because the fans are still in use. Set fans to Auto and try again.");
                }
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Import failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task ToggleAcerServicesDebloaterAsync()
        {
            IsBusy = true;
            bool disable = !IsAcerServicesDebloated;
            DiagnosticMessage = disable ? "Debloating Acer OEM Services..." : "Restoring Acer Services...";
            try
            {
                var (ok, disabled) = await Task.Run(() =>
                {
                    bool done = disable
                        ? NitroController.Core.Services.AcerServiceDebloater.StopAndDisableAll()
                        : NitroController.Core.Services.AcerServiceDebloater.EnableAndStartAll();
                    return (done, NitroController.Core.Services.AcerServiceDebloater.IsShownAsDisabled(disable));
                });
                ShowAcerServicesResult(disable, ok, disabled);
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>The switch follows what the services really are, not what was asked for.</summary>
        internal void ShowAcerServicesResult(bool disable, bool ok, bool disabled)
        {
            IsAcerServicesDebloated = disabled;
            DebloaterStatusText = disabled
                ? "Acer OEM Services: Stopped & Disabled (~400MB Saved)"
                : "Acer OEM Services: Active";
            DiagnosticMessage = (disable, ok && disabled == disable) switch
            {
                (true, true) => "Acer Services Debloated",
                (false, true) => "Acer Services Restored",
                (true, false) => AcerServicesNotAllStopped,
                (false, false) => AcerServicesNotAllRestored
            };
        }

        internal const string AcerServicesNotAllStopped = "Some Acer services could not be stopped. The log says which.";
        internal const string AcerServicesNotAllRestored = "Some Acer services could not be restored. The log says which.";

        [RelayCommand]
        public async Task ToggleRunOnStartupAsync()
        {
            if (_disposed) return;
            _startupPreferenceRevision++;
            _startupPreferenceWriteInProgress = true;
            OnPropertyChanged(nameof(CanChangeRunOnStartup));
            try
            {
                bool enable = IsRunOnStartupEnabled;
                var result = await Task.Run(() =>
                {
                    bool success = StartupTaskService.SetStartupEnabled(enable);
                    // Create already verifies XML readback; a successful delete is serialized with repair.
                    return (success, enabled: success ? enable : StartupTaskService.IsStartupEnabled(),
                        replaceable: success && enable && StartupTaskService.IsStartupExeReplaceable());
                });
                if (_disposed) return;
                IsRunOnStartupEnabled = result.enabled;
                BootLightingNote = UiText.BootLightingNote(result.enabled, StartupTaskService.BootLightingState);
                bool success = result.success && result.enabled == enable;
                if (success)
                {
                    DiagnosticMessage = !enable ? "Run on Startup: Disabled"
                        : result.replaceable ? LocalizationService.Translate(UiText.StartupFromReplaceableFolderEn)
                        : "Run on Startup: Enabled (Elevated Task)";
                }
                else
                {
                    IsRunOnStartupEnabled = result.enabled;
                    DiagnosticMessage = "Startup config failed: check permissions";
                }
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Startup config failed: {ex.Message}";
            }
            finally
            {
                _startupPreferenceWriteInProgress = false;
                OnPropertyChanged(nameof(CanChangeRunOnStartup));
            }
        }

        [ObservableProperty] private bool _isBootSoundSupported = false;

        [RelayCommand]
        public async Task ToggleBootSoundAsync()
        {
            if (_disposed || !IsBootSoundSupported) return;
            bool enabled = !IsBootSoundEnabled;
            try
            {
                await Task.Run(() => _hw.SetBootSound(enabled));
                if (_disposed) return;
                IsBootSoundEnabled = enabled;
                DiagnosticMessage = enabled ? "Predator Boot Sound & Animation: Enabled" : "Predator Boot Sound: Muted";
            }
            catch (Exception ex) { DiagnosticMessage = $"Boot sound update failed: {ex.Message}"; }
        }

        [RelayCommand]
        public Task ToggleBatteryLimitAsync() => InBatteryLimitOrderAsync(ToggleBatteryLimitCoreAsync);

        private async Task ToggleBatteryLimitCoreAsync()
        {
            if (_disposed) return;
            bool enabled = !IsBatteryLimitEnabled;
            try
            {
                bool ok = await Task.Run(() => WriteBatteryLimit(enabled));
                if (_disposed) return;
                if (!ok) { await ReportBatteryLimitFailureAsync(); return; }
                IsOneTimeFullChargeActive = false;
                IsBatteryLimitEnabled = enabled;
                BatteryLimitPercent = enabled ? 80 : 100;
                DiagnosticMessage = enabled ? "Battery Care Limit Active (80%)" : "Battery Charge Limit Disabled (100%)";
            }
            catch (Exception ex) { DiagnosticMessage = $"Battery limit update failed: {ex.Message}"; }
        }

        [RelayCommand]
        public Task SetBatteryLimitPercentAsync(object? param) => InBatteryLimitOrderAsync(() => SetBatteryLimitPercentCoreAsync(param));

        private async Task SetBatteryLimitPercentCoreAsync(object? param)
        {
            int percent = param switch
            {
                int i => i,
                double d => (int)Math.Round(d),
                string s when int.TryParse(s, out int parsed) => parsed,
                _ => 80
            };

            if (_disposed) return;
            bool enable = percent <= 80;
            try
            {
                bool ok = await Task.Run(() => WriteBatteryLimit(enable));
                if (_disposed) return;
                if (!ok) { await ReportBatteryLimitFailureAsync(); return; }
                IsOneTimeFullChargeActive = false;
                percent = enable ? 80 : 100; // The firmware knows only these two limits.
                BatteryLimitPercent = percent;
                IsBatteryLimitEnabled = enable;
                DiagnosticMessage = enable ? $"Battery Care Limit: {percent}% (Preserving Health)" : "Battery Charge Limit: 100% (Full Capacity)";
            }
            catch (Exception ex) { DiagnosticMessage = $"Battery limit update failed: {ex.Message}"; }
        }

    }
}
