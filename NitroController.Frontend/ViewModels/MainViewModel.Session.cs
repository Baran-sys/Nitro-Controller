using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        private bool _sessionHooksAttached;
        private bool _isRestoringSession;
        private ModernStandbyWatcher? _modernStandbyWatcher;
        private long _lastSuspendHandledTicks;
        private long _lastResumeHandledTicks;
        private long _lastSessionUnlockHandledTicks;
        private readonly TaskCompletionSource _applicationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void NotifyApplicationReady() => _applicationReady.TrySetResult();

        private void AttachSessionLifecycleHooks()
        {
            if (_sessionHooksAttached)
                return;

            SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            SystemEvents.SessionSwitch += OnSystemSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
            _modernStandbyWatcher = new ModernStandbyWatcher(
                onSuspend: HandleSystemSuspendOnce,
                onResume: HandleSystemResumeOnce);
            _sessionHooksAttached = true;
        }

        private void DetachSessionLifecycleHooks()
        {
            if (!_sessionHooksAttached)
                return;

            SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            try { _modernStandbyWatcher?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _modernStandbyWatcher = null;
            StopMissedResumeCheck();
            DisposeDisplayPowerWatcher();
            _sessionHooksAttached = false;
        }

        private void HandleSystemSuspendOnce()
        {
            long now = Environment.TickCount64;
            long prev = System.Threading.Interlocked.Exchange(ref _lastSuspendHandledTicks, now);
            // Only the second report of the same suspend is skipped. After a quick resume the fans are ours again.
            if (_fansSuspended && prev > 0 && now - prev < 1500)
                return;

            try
            {
                if (System.Windows.Application.Current is App app)
                    app.NotifySleepState(enteringSleep: true);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try
            {
                ReleaseFansForSuspend();
                _hw.RestoreDirectEcFansToAuto();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"HandleSystemSuspendOnce fan restore: {ex.Message}");
            }
            StartMissedResumeCheck();
        }

        private const int MissedResumeInputDelayMs = 10_000;
        private System.Threading.Timer? _missedResumeTimer;
        private uint _suspendTick;
        internal Func<uint>? LastUserInputTick { get; set; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);

        private void StartMissedResumeCheck()
        {
            _suspendTick = unchecked((uint)Environment.TickCount);
            var timer = new System.Threading.Timer(_ => ResumeIfNotificationWasMissed(), null, 5000, 5000);
            System.Threading.Interlocked.Exchange(ref _missedResumeTimer, timer)?.Dispose();
        }

        private void StopMissedResumeCheck() =>
            System.Threading.Interlocked.Exchange(ref _missedResumeTimer, null)?.Dispose();

        /// <summary>
        /// Ends the fan block when Windows never reports the resume (for example after an aborted suspend).
        /// Only later user input proves that the laptop is in use; without it the firmware keeps the fans.
        /// </summary>
        internal bool ResumeIfNotificationWasMissed()
        {
            if (_disposed || !_fansSuspended)
            {
                StopMissedResumeCheck();
                return false;
            }

            uint lastInput;
            if (LastUserInputTick is { } provider)
            {
                lastInput = provider();
            }
            else
            {
                var info = new LastInputInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LastInputInfo>() };
                if (!GetLastInputInfo(ref info))
                    return false;
                lastInput = info.Time;
            }
            if (unchecked((int)(lastInput - _suspendTick)) < MissedResumeInputDelayMs)
                return false;

            AppLogger.Log("[FanControl] No resume was reported after the suspend, but the laptop is in use; resuming fan control.");
            HandleSystemResumeOnce();
            return true;
        }

        private void HandleSystemResumeOnce()
        {
            long now = Environment.TickCount64;
            long prev = System.Threading.Interlocked.Exchange(ref _lastResumeHandledTicks, now);
            // A resume that ends a suspend is never a duplicate, however soon it follows the last one.
            if (!AllowFansAfterResume() && prev > 0 && now - prev < 1500)
                return;
            StopMissedResumeCheck();

            try
            {
                if (System.Windows.Application.Current is App app)
                    app.NotifySleepState(enteringSleep: false);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            NitroController.Core.Services.CpuUsageMonitor.InvalidateBaseline();
            NitroController.Core.Services.TelemetryCoordinator.InvalidateCurrentSnapshot();
            TriggerDisplayStateRefresh();

            _ = System.Windows.Application.Current?.Dispatcher.InvokeAsync(async () =>
            {
                if (_disposed)
                    return;
                await RestoreSessionSettingsAsync("resume");
                ScheduleStaggeredResumeReapply();
                // The session restore gives up early when the power source is unknown, so the fans need their own pass.
                await Task.Run(RestoreFanMode);
            });
        }

        private void LoadSessionPreferences()
        {
            try
            {
                var cfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent();

                byte mode = (byte)Math.Clamp((int)cfg.Session.ActivePowerMode, 0, 6);
                if (mode is 0 or 1 or 4 or 5 or 6)
                {
                    mode = ResolveSupportedPowerMode(mode);
                    ActivePowerMode = mode;
                    UpdateModeName(mode);
                }

                IsAutoRefreshRateEnabled = cfg.Display.AutoRefreshRate;
                IsBatteryLimitEnabled = cfg.Battery.ChargeLimitEnabled;
                _usbChargingCutoffPercent = cfg.Battery.UsbPowerOffChargingCutoffPercent;
                IsAcerServicesDebloated = cfg.General.AcerServicesDebloated;
                IsTrayIconDisabled = cfg.General.DisableTrayIcon;
                IsGlassEffectEnabled = cfg.General.GlassEffect;
                SelectedGlassBackdropStyle = GlassBackdropModeToLabel(ThemeManager.ParseGlassBackdropMode(cfg.General.GlassBackdropStyle));
                GlassOpacityPercent = ThemeManager.FixedGlassOpacityPercent;
                IsLightTheme = cfg.General.LightTheme;
                IsSmartBoostEnabled = cfg.General.SmartBoostEnabled;
                IsFanDiagnosticsLogEnabled = cfg.General.FanDiagnosticsLogEnabled;
                IsAdaptiveIdlePollingEnabled = cfg.General.AdaptiveIdlePolling;
                IsKeepAwakeEnabled = cfg.General.KeepAwakeEnabled;
                IsHeatWarningEnabled = cfg.General.HeatWarningEnabled;
                IsShowCpuTempInTrayEnabled = cfg.General.ShowCpuTempInTray;
                IsOpenNearTrayEnabled = cfg.General.OpenNearTray;
                IsModeFlashEnabled = cfg.General.ModeFlashEnabled;
                IsWindowPinned = cfg.General.WindowPinned;
                IsGlobalHotkeyEnabled = cfg.General.GlobalToggleShortcutEnabled;
                Services.KeyboardHook.GlobalToggleShortcutEnabled = cfg.General.GlobalToggleShortcutEnabled;
                IsLockKeyOsdEnabled = cfg.General.LockKeyOsdEnabled;
                Services.KeyboardHook.LockKeyOsdEnabled = cfg.General.LockKeyOsdEnabled;
                IsMediaFlyoutEnabled = cfg.General.MediaFlyoutEnabled;
                IsMediaFlyoutAutoShowEnabled = cfg.General.MediaFlyoutAutoShowOnTrackChange;
                if (App.MediaSession is not null)
                {
                    App.MediaSession.Enabled = cfg.General.MediaFlyoutEnabled;
                    App.MediaSession.AutoShowOnTrackChange = cfg.General.MediaFlyoutAutoShowOnTrackChange;
                }
                SelectedModeKeyAction = ModeKeyActionToLabel(cfg.General.ModeKeyAction);
                ModeKeyProgramPath = cfg.General.ModeKeyProgramPath?.Trim() ?? string.Empty;
                SelectedModeToastPosition = ModeToastPositionToLabel(cfg.General.ModeToastPosition);
                SelectedModeToastDuration = ModeToastDurationToLabel(cfg.General.ModeToastDurationMs);
                IsAutoDowngradeOnPowerLossEnabled = cfg.Battery.AutoDowngradeOnPowerLoss;
                TelemetryCoordinator.AdaptiveIdlePollingEnabled = IsAdaptiveIdlePollingEnabled;
                NitroController.Battery.KeepAwakeController.SetUserKeepAwake(IsKeepAwakeEnabled);
                FanDiagnosticLogger.Shared.Enabled = IsFanDiagnosticsLogEnabled;
                UpdateFanDemand();
                SyncSmartBoostEffectiveState();
                UpdateHeatWarningDemand();

                _suppressPowerProfile = true;
                if (cfg.Session.AcPowerMode is 0 or 1 or 4 or 5 or 6)
                    AcPowerModeIndex = ProfileManager.SourceProfileIndex(ResolveSupportedPowerMode(cfg.Session.AcPowerMode));
                byte savedBatMode = cfg.Session.BatteryPowerMode is 0 or 1 or 4 or 5 or 6
                    ? cfg.Session.BatteryPowerMode
                    : ProfileManager.DefaultBatterySourceMode;
                BatteryPowerModeIndex = ProfileManager.SourceProfileIndex(ResolveSupportedPowerMode(savedBatMode, preferLowest: true));

                IsBatteryEnergySaverEnabled = cfg.Battery.BatteryEnergySaver;

                _suppressPowerProfile = false;
            }
            catch (Exception ex)
            {
                _suppressPowerProfile = false;
                AppLogger.Log($"LoadSessionPreferences: {ex.Message}");
            }
        }

        public void PersistSessionSettings(bool includeLighting = true)
        {
            if (_disposed)
                return;
            if (_isRestoringSession)
            {
                _persistAfterRestore = true;
                return;
            }

            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.Session.ActivePowerMode = (byte)ActivePowerMode;
                    cfg.Display.AutoRefreshRate = IsAutoRefreshRateEnabled;
                    cfg.Battery.ChargeLimitEnabled = IsBatteryLimitEnabled;
                    cfg.General.DisableTrayIcon = IsTrayIconDisabled;
                    cfg.General.GlassEffect = IsGlassEffectEnabled;
                    cfg.General.GlassBackdropStyle = ThemeManager.FormatGlassBackdropMode(ThemeManager.ParseGlassBackdropMode(SelectedGlassBackdropStyle));
                    cfg.General.GlassOpacityPercent = ThemeManager.FixedGlassOpacityPercent;
                    cfg.General.LightTheme = IsLightTheme;
                    cfg.General.SmartBoostEnabled = IsSmartBoostEnabled;
                    cfg.General.FanDiagnosticsLogEnabled = IsFanDiagnosticsLogEnabled;
                    cfg.General.AdaptiveIdlePolling = IsAdaptiveIdlePollingEnabled;
                    cfg.General.KeepAwakeEnabled = IsKeepAwakeEnabled;
                    cfg.General.HeatWarningEnabled = IsHeatWarningEnabled;
                    cfg.General.ShowCpuTempInTray = IsShowCpuTempInTrayEnabled;
                    cfg.General.OpenNearTray = IsOpenNearTrayEnabled;
                    cfg.General.ModeFlashEnabled = IsModeFlashEnabled;
                    cfg.General.ModeKeyAction = ModeKeyLabelToConfig(SelectedModeKeyAction);
                    cfg.General.ModeKeyProgramPath = ModeKeyProgramPath;
                    cfg.General.ModeToastPosition = ModeToastLabelToConfig(SelectedModeToastPosition);
                    cfg.General.ModeToastDurationMs = ModeToastDurationLabelToMs(SelectedModeToastDuration);
                    cfg.General.LockKeyOsdEnabled = IsLockKeyOsdEnabled;
                    cfg.General.MediaFlyoutEnabled = IsMediaFlyoutEnabled;
                    cfg.General.MediaFlyoutAutoShowOnTrackChange = IsMediaFlyoutAutoShowEnabled;
                    cfg.Session.AcPowerMode = ProfileManager.SourceProfileMode(AcPowerModeIndex);
                    cfg.Session.BatteryPowerMode = ProfileManager.BatterySourceProfileModeOrDefault(BatteryPowerModeIndex);
                    cfg.Battery.BatteryEnergySaver = IsBatteryEnergySaverEnabled;
                    cfg.Battery.AutoDowngradeOnPowerLoss = IsAutoDowngradeOnPowerLossEnabled;
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"PersistSessionSettings: {ex.Message}");
            }

            if (includeLighting)
                SaveLightingSettings();
        }


        private async Task InitializeSessionAsync()
        {
            await _applicationReady.Task;
            if (_disposed) return;
            _ = ApplyStartupLightingAsync();
            if (_disposed) return;
            // Know about a calibration that kept running while the app was closed before touching the charge limit.
            await RefreshBatteryCalibrationStateAsync();
            if (_disposed) return;
            await RestoreSessionSettingsAsync("startup");
            await ApplyCpuFrequencyCapAsync();
            await ApplyBatteryCoresAsync();
            await _dispatcher.InvokeAsync(InitializeGameMode);
            if (_disposed)
                return;
            int desiredBatteryLimit = IsBatteryLimitEnabled ? 1 : 0;
            int actualBatteryLimit = desiredBatteryLimit;

            await Task.Run(() =>
            {
                try
                {
                    actualBatteryLimit = _hw.GetBatteryChargeLimit();
                    // Never let a transient EC boot reset overwrite the user's saved 80% preference:
                    // re-apply with verification if hardware dropped it.
                    if (desiredBatteryLimit == 1 && actualBatteryLimit != 1 && !IsBatteryCalibrationRunning)
                    {
                        if (_hw.SetBatteryChargeLimit(1))
                            actualBatteryLimit = 1;
                    }
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            });

            if (_disposed)
                return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed)
                    return;

                IsBatteryLimitEnabled = desiredBatteryLimit == 1 || actualBatteryLimit == 1;
                BatteryLimitPercent = IsBatteryLimitEnabled ? 80 : 100;
            });

            _ = RefreshBatteryHealthAsync();
            TriggerDisplayStateRefresh();
        }

        private bool _persistAfterRestore;
        private PowerSourceKind? _powerSourceDuringRestore;

        /// <summary>Does what the user or the charger asked for while the saved settings were still being applied.</summary>
        private void FinishRestoredSession()
        {
            if (_disposed || _isRestoringSession) return;
            if (_persistAfterRestore)
            {
                _persistAfterRestore = false;
                PersistSessionSettings();
            }
            FlushLightingCommits();
            if (_powerSourceDuringRestore is not { } source) return;
            _powerSourceDuringRestore = null;
            // Windows repeats these events; the same source again must not undo a mode chosen meanwhile.
            if (source == PowerSourceKind.Unknown || _lastAcState != (source == PowerSourceKind.Ac))
                ApplyPowerSourceTransition(source);
        }

        public async Task RestoreSessionSettingsAsync(string reason)
        {
            if (_disposed)
                return;

            bool gateHeld = false;
            try
            {
                if (!await TryEnterModeSwitchGateAsync()) return;
                gateHeld = true;
                _isRestoringSession = true;
                AppLogger.Log($"Restoring Nitro-Controller session settings ({reason}).");
                byte mode = ActivePowerMode;
                PowerSourceKind source = PowerSourceKind.Unknown;
                string restoreWarning = string.Empty;
                await Task.Run(() =>
                {
                    try
                    {
                        source = _hw.GetPowerSource();
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }

                    if (source == PowerSourceKind.Unknown)
                    {
                        restoreWarning = "Power source: N/A. Source-specific settings were not applied.";
                        return;
                    }
                    mode = source == PowerSourceKind.Battery
                        ? ResolveSupportedPowerMode(ProfileManager.BatterySourceProfileModeOrDefault(BatteryPowerModeIndex), preferLowest: true)
                        : ResolveSupportedPowerMode(ProfileManager.SourceProfileMode(AcPowerModeIndex));
                    if (IsBatteryEnergySaverEnabled)
                        PowerLimitController.SetEnergySaverOnBattery(true);

                    if (!string.Equals(reason, "startup", StringComparison.OrdinalIgnoreCase))
                        ApplySavedLighting();
                    restoreWarning = ApplyPersistedHardwareSettings(mode);
                    if (_hw.TryGetPowerMode(out byte confirmedMode)) mode = confirmedMode;
                    if (string.Equals(reason, "startup", StringComparison.OrdinalIgnoreCase))
                        ApplyStartupBatteryRefreshRate();
                });

                if (string.Equals(reason, "resume", StringComparison.OrdinalIgnoreCase) && OverlayBridge.ShouldRun)
                    await _dispatcher.InvokeAsync(OverlayBridge.StartIfNeeded);

                await _dispatcher.InvokeAsync(() =>
                {
                    if (_disposed)
                        return;
                    UpdatePowerSourceState(source);
                    ActivePowerMode = mode;
                    UpdateModeName(mode);
                    NotifyModeSelectionsChanged();
                    if (source == PowerSourceKind.Unknown) { DiagnosticMessage = restoreWarning; return; }
                    ScheduleHotkeyLightingRestoreAfterModeSwitch();
                    bool onAc = source == PowerSourceKind.Ac;
                    _lastAcState = onAc;
                    ApplyAutoRefreshForPower(onAc);
                    DiagnosticMessage = reason.Equals("startup", StringComparison.OrdinalIgnoreCase)
                        ? "Saved settings applied."
                        : "Saved settings reapplied after wake.";
                    if (!string.IsNullOrEmpty(restoreWarning))
                        DiagnosticMessage = "Some settings could not be restored: " + restoreWarning;
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"RestoreSessionSettingsAsync ({reason}): {ex.Message}");
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!_disposed) DiagnosticMessage = $"Could not restore settings: {ex.Message}";
                });
            }
            finally
            {
                if (gateHeld)
                {
                    _isRestoringSession = false;
                    ExitModeSwitchGate();
                    _ = _dispatcher.BeginInvoke(FinishRestoredSession);
                }
            }
        }

        private string ApplyPersistedHardwareSettings(byte? modeOverride = null)
        {
            byte mode = modeOverride ?? ActivePowerMode;
            var failures = new System.Collections.Generic.List<string>();
            var restored = RestoreSavedPowerMode(mode);
            if (!restored.Success) failures.Add("Power profile: " + restored.Status);
            if (_hw.TryGetPowerMode(out byte confirmedMode)) mode = confirmedMode;
            TauSeconds = TauForMode(mode);
            if (!ApplyCpuBoostForMode(mode)) failures.Add("CPU boost could not be applied by Windows");
            RestoreFanMode();

            // A full charge or a calibration lifts the limit for now; the saved 80% preference stays.
            if (IsBatteryLimitEnabled && (IsOneTimeFullChargeActive || IsBatteryCalibrationRunning))
                _hw.SetTemporaryBatteryChargeLimit(0);
            else
                _hw.SetBatteryChargeLimit(IsBatteryLimitEnabled ? 1 : 0);
            try { ApplyUsbChargingCutoff(_usbChargingCutoffPercent); }
            catch (Exception ex) { failures.Add(ex.Message); }
            _hw.SetKbdBacklightTimeoutSeconds(ResolveKbdTimeoutSeconds(KbdTimeoutSeconds, !IsAcConnected));
            string warning = string.Join("; ", failures);
            if (failures.Count > 0) AppLogger.Log("Settings restore partial: " + warning);
            return warning;
        }

        private void ApplyStartupBatteryRefreshRate()
        {
            if (!IsAutoRefreshRateEnabled)
                return;

            bool onBattery = false;
            int hz = 0;
            try
            {
                onBattery = _hw.GetPowerSource() == PowerSourceKind.Battery;
                hz = _hw.GetDisplayRefreshRate();
            }
            catch
            {
                return;
            }

            if (onBattery && hz != 60 && !IsPrimaryDisplayExternal())
                _hw.SetDisplayRefreshRate(60);
        }

        private void OnSystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange)
            {
                _ = App.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed)
                        return;
                    try
                    {
                        var source = _hw.GetPowerSource();
                        if (source != PowerSourceKind.Unknown)
                        {
                            ApplyPowerSourceTransition(source);
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Log($"OnSystemPowerModeChanged StatusChange: {ex.Message}");
                    }
                });
                return;
            }

            if (e.Mode == PowerModes.Suspend)
            {
                HandleSystemSuspendOnce();
                return;
            }

            if (e.Mode != PowerModes.Resume)
                return;

            HandleSystemResumeOnce();
        }

        private void OnSystemSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon)
                HandleSessionUnlockOrLogonOnce(e.Reason.ToString());
        }

        internal void HandleSessionUnlockOrLogonOnce(string reason = "SessionUnlock")
        {
            if (_disposed)
                return;

            long now = Environment.TickCount64;
            long prev = System.Threading.Interlocked.Exchange(ref _lastSessionUnlockHandledTicks, now);
            if (prev > 0 && now - prev < 1500)
                return;

            AppLogger.Log($"Session switch ({reason}): reapplying saved keyboard lighting.");
            int initialUserTouch = System.Threading.Volatile.Read(ref _userLightingTouchCount);
            ApplySavedLighting();

            if (_hw is NitroController.Core.Services.MockHardwareService)
                return;

            // Windows logon / unlock handoff and Acer EC can reset keyboard colors a few seconds
            // after SessionUnlock/SessionLogon. Perform one delayed re-sync if the user hasn't edited lighting.
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(4000).ConfigureAwait(false);
                    if (!_disposed && System.Threading.Volatile.Read(ref _userLightingTouchCount) == initialUserTouch)
                    {
                        ApplySavedLighting();
                        AppLogger.Log($"Session switch ({reason}): delayed post-logon lighting re-sync applied.");
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Log($"Session switch ({reason}) delayed lighting re-sync failed: {ex.Message}");
                }
            });
        }

        internal int[]? ResumeReapplyDelaysMs { get; set; }
        private CancellationTokenSource? _resumeReapplyCts;
        private readonly object _resumeReapplyGate = new();

        internal void CancelPendingResumeReapply()
        {
            lock (_resumeReapplyGate)
            {
                if (_resumeReapplyCts != null)
                {
                    try { _resumeReapplyCts.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    _resumeReapplyCts.Dispose();
                    _resumeReapplyCts = null;
                }
            }
        }

        internal void ScheduleStaggeredResumeReapply()
        {
            CancellationToken token;
            lock (_resumeReapplyGate)
            {
                if (_disposed) return;
                CancelPendingResumeReapply();
                _resumeReapplyCts = new CancellationTokenSource();
                token = _resumeReapplyCts.Token;
            }

            int[] absoluteDelays = ResumeReapplyDelaysMs ?? [4000, 12000];
            _ = Task.Run(async () =>
            {
                try
                {
                    int elapsed = 0;
                    for (int i = 0; i < absoluteDelays.Length; i++)
                    {
                        int waitMs = Math.Max(0, absoluteDelays[i] - elapsed);
                        if (waitMs > 0)
                            await Task.Delay(waitMs, token).ConfigureAwait(false);
                        elapsed = Math.Max(elapsed, absoluteDelays[i]);

                        if (token.IsCancellationRequested || _disposed)
                            return;

                        if (!await TryEnterModeSwitchGateAsync().ConfigureAwait(false))
                            return;
                        try
                        {
                            if (token.IsCancellationRequested || _disposed)
                                return;

                            byte targetMode = ActivePowerMode;
                            if (NitroController.Mode.ProfileManager.IsSupportedMode(targetMode))
                            {
                                RestoreSavedPowerMode(targetMode);
                                ScheduleHotkeyLightingRestoreAfterModeSwitch();
                            }
                            if (IsBatteryLimitEnabled && !IsBatteryCalibrationRunning && !IsOneTimeFullChargeActive)
                                _hw.SetBatteryChargeLimit(1);
                            _hw.InvalidateFanTargets();
                            RestoreFanMode();
                        }
                        finally
                        {
                            ExitModeSwitchGate();
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    AppLogger.Log($"Staggered resume reapply failed: {ex.Message}");
                }
            }, token);
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            PersistSessionSettings();
            try
            {
                // Flush static/mode colors + exact brightness to EC/WMI before Windows shuts down
                // so reboot / dual-boot / POST wakes with the saved color & brightness instead of stale effect state.
                if (_hw is ProductionHardwareService prod)
                {
                    prod.LightingEngine.StopAndWait();
                    var cfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent();
                    var kbd = cfg.Lighting.Keyboard;
                    bool isMode = string.Equals(kbd.EffectTag, "MODE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kbd.EffectTag, "HW:Mode", StringComparison.OrdinalIgnoreCase);
                    byte brightness = kbd.IsOff
                        ? (byte)0
                        : (byte)Math.Clamp(isMode ? cfg.Lighting.ModeBrightness : kbd.Brightness, 0, 100);
                    if (isMode)
                    {
                        var (z1, z2, z3, z4) = NitroController.Rgb.ModeKeyLighting.GetZoneColors(
                            ActivePowerMode,
                            new NitroController.Core.Configuration.DeviceLightingConfig { PowerModeColors = cfg.Lighting.PowerModeColors });
                        prod.Wmi.SetZoneColors(new[]
                        {
                            System.Drawing.ColorTranslator.FromHtml(z1),
                            System.Drawing.ColorTranslator.FromHtml(z2),
                            System.Drawing.ColorTranslator.FromHtml(z3),
                            System.Drawing.ColorTranslator.FromHtml(z4)
                        }, brightness);
                    }
                    else
                    {
                        prod.Wmi.SetZoneColors(kbd.BuildEffectiveZoneColors(), brightness);
                    }
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { ReleaseCustomFans(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { _hw.RestoreDirectEcFansToAuto(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { SmartBoost?.Reset(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }
}
