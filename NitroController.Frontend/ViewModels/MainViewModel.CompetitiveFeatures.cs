using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Automation;
using NitroController.Core.Configuration;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        private bool _isAntiCheatSafeModeEnabled;
        private bool _startupWarningBannerDismissed;
        private bool _hasStartupWarningBanner;
        private string _startupWarningBannerText = string.Empty;
        private bool _hasConflictingAcerServices;

        private bool _isLearningModeKey;
        private string _modeKeyBindingSummary = "Default (Auto-Detect)";
        private bool _hasCustomModeKeyBinding;
        private CancellationTokenSource? _modeKeyLearnCts;
        private readonly object _modeKeyLearnSync = new();

        private bool _isAutomationEnabled;
        private string _automationStatusSummary = string.Empty;
        private readonly AutomationRuleEngine _automationEngine = new();
        private Timer? _automationTimer;
        private int _automationEvalInFlight;

        internal KeyboardHook? KeyboardHookInstance { get; set; }

        private void InitializeCompetitiveFeatures()
        {
            try
            {
                var general = ConfigurationService.Instance.GetCurrent().General;
                _isAntiCheatSafeModeEnabled = general.AntiCheatSafeMode;
                if (_isAntiCheatSafeModeEnabled)
                    CpuDriverRuntime.ApplyAntiCheatSafeMode(true);

                LoadModeKeyBinding(general);

                _isAutomationEnabled = general.AutomationEnabled;
                RefreshAutomationStatusSummary(general.AutomationRules?.Count ?? 0);
                SyncAutomationTimerState();

                InitializeGHelperFeatures();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[CompetitiveFeatures] Init warning: {ex.Message}");
            }
        }

        private void LoadModeKeyBinding(GeneralConfig general)
        {
            HidModeKeyWatcher.CustomModeKeyHidHex = general.CustomModeKeyHidHex;
            KeyboardHook.CustomModeKeyScanCode = general.CustomModeKeyScanCode;
            KeyboardHook.CustomModeKeyVkCode = general.CustomModeKeyVkCode;
            RefreshModeKeyBindingSummary(general.CustomModeKeyHidHex, general.CustomModeKeyScanCode, general.CustomModeKeyVkCode);
        }

        private void DisposeCompetitiveFeatures()
        {
            CancelModeKeyLearn();
            StopAutomationTimer();
        }

        #region Anti-Cheat Safe Mode

        public bool IsAntiCheatSafeModeEnabled
        {
            get => _isAntiCheatSafeModeEnabled;
            set
            {
                if (_isAntiCheatSafeModeEnabled == value)
                    return;

                if (!TrySwitchAntiCheatSafeMode(value))
                {
                    OnPropertyChanged(); // Snap the switch back to the unchanged state.
                    DiagnosticMessage = LocalizationService.Translate("Anti-Cheat Safe Mode could not be changed because the fans are still in use. Set fans to Auto and try again.");
                    return;
                }

                SetProperty(ref _isAntiCheatSafeModeEnabled, value);

                try
                {
                    ConfigurationService.Instance.Update(cfg => cfg.General.AntiCheatSafeMode = value);
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"[AntiCheatSafeMode] Persist failed: {ex.Message}");
                }

                DiagnosticMessage = value
                    ? LocalizationService.Translate("Anti-Cheat Safe Mode enabled (pure userspace; kernel drivers disabled).")
                    : LocalizationService.Translate("Anti-Cheat Safe Mode disabled (kernel drivers re-enabled).");
            }
        }

        /// <summary>Returns false when the fans could not be released; the file then keeps the setting really in use.</summary>
        internal bool ApplyImportedSafeMode()
        {
            bool wanted = ConfigurationService.Instance.GetCurrent().General.AntiCheatSafeMode;
            IsAntiCheatSafeModeEnabled = wanted;
            bool active = IsAntiCheatSafeModeEnabled;
            if (active == wanted) return true;
            ConfigurationService.Instance.Update(cfg => cfg.General.AntiCheatSafeMode = active);
            return false;
        }

        #endregion

        #region CLI IPC Execution

        /// <summary>Closes the app the same way as Exit in the menu, so the fans go back to the firmware.</summary>
        internal Action? ExitRequested { get; set; }

        /// <summary>One line with fixed English names, for scripts. A value that is not being measured is null, never 0.</summary>
        private string StatusJson(HardwareTelemetry fanLoop)
        {
            static int? Known(int value, int smallest) => value >= smallest ? value : null;
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                mode = NitroController.Mode.ProfileManager.ModeToProfileName((byte)ActivePowerMode),
                fan = GetActiveFanControlModeLabel(),
                cpuTempC = Known(fanLoop.CpuTemp, 1),
                gpuTempC = Known(fanLoop.GpuTemp, 1),
                cpuFanRpm = Known(fanLoop.CpuRpm, 0),
                gpuFanRpm = Known(fanLoop.GpuRpm, 0),
                safeMode = IsAntiCheatSafeModeEnabled,
                pluggedIn = PluggedInForLog,
                keyboardLight = !IsKeyboardLightingOff,
                brightness = RgbBrightness
            });
        }

        public async Task<string> ExecuteCliCommandAsync(CliCommand cmd)
        {
            if (cmd is null)
                return "ERROR: Null command.";
            if (_disposed)
                return "ERROR: Application is shutting down.";

            try
            {
                return await _dispatcher.InvokeAsync(async () =>
                {
                    if (_disposed)
                        return "ERROR: Application is shutting down.";

                    switch (cmd.Kind)
                    {
                        case CliCommandKind.Status:
                            // The window's own texts are empty while it is hidden, which is when scripts ask.
                            var temperatures = TelemetryCoordinator.GetFanTemperaturesSnapshot();
                            if (cmd.Value == CliCommandParser.JsonFormat) return StatusJson(temperatures);
                            string cpuText = temperatures.CpuTemp > 0 ? $"{temperatures.CpuTemp}°C" : CpuTemperatureText;
                            string gpuText = temperatures.GpuTemp > 0 ? $"{temperatures.GpuTemp}°C" : GpuTemperatureText;
                            return $"Mode={PowerModeName} Fan={GetActiveFanControlModeLabel()} CPU={cpuText} GPU={gpuText} RGB={(IsKeyboardLightingOff ? "Off" : "On")} Brightness={RgbBrightness}%";

                        case CliCommandKind.SetMode:
                        {
                            byte? modeByte = (cmd.Value ?? string.Empty).Trim().ToLowerInvariant() switch
                            {
                                "silent" or "quiet" => 0x00,
                                "balanced" => 0x01,
                                "performance" => 0x04,
                                "turbo" => 0x05,
                                "eco" => 0x06,
                                _ => null
                            };
                            if (!modeByte.HasValue)
                                return $"ERROR: Invalid mode '{cmd.Value}'.";
                            if (!IsPowerModeSupported(modeByte.Value))
                                return $"ERROR: Mode={cmd.Value} is not supported on this device.";
                            // Not SetModeAsync: it only queues the mode while a previous switch settles.
                            return await ApplyModeSwitchAsync(modeByte.Value)
                                ? $"OK: Mode={cmd.Value}"
                                : $"ERROR: Mode={cmd.Value} was not applied. {DiagnosticMessage}";
                        }

                        case CliCommandKind.SetFan:
                        {
                            string fanMode = string.IsNullOrWhiteSpace(cmd.Value) ? "Auto" : cmd.Value.Trim();
                            return await ApplyQuickFanModeAsync(fanMode)
                                ? $"OK: Fan={fanMode}"
                                : $"ERROR: Fan={fanMode} could not be set.";
                        }

                        case CliCommandKind.SetRgb:
                        {
                            bool off = string.Equals(cmd.Value, "off", StringComparison.OrdinalIgnoreCase);
                            IsKeyboardLightingOff = off;
                            return $"OK: RGB={(off ? "off" : "on")}";
                        }

                        case CliCommandKind.SetBrightness:
                        {
                            if (!int.TryParse(cmd.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int brightness)
                                || brightness < 0 || brightness > 100)
                                return $"ERROR: Invalid brightness '{cmd.Value}'.";

                            if (brightness > 0 && IsKeyboardLightingOff)
                                IsKeyboardLightingOff = false;
                            RgbBrightness = brightness;
                            return $"OK: Brightness={brightness}";
                        }

                        case CliCommandKind.SetBatteryLimit:
                        {
                            int limitMode = cmd.Value == "80" ? 1 : 0;
                            await SetBatteryLimitPercentAsync(cmd.Value);
                            int live = await Task.Run(() => _hw.GetBatteryChargeLimit());
                            return live == limitMode
                                ? $"OK: BatteryLimit={cmd.Value}%"
                                : $"ERROR: Firmware did not accept BatteryLimit={cmd.Value}%.";
                        }

                        case CliCommandKind.SetSafeMode:
                        {
                            bool on = cmd.Value == "on";
                            IsAntiCheatSafeModeEnabled = on;
                            return IsAntiCheatSafeModeEnabled == on
                                ? $"OK: SafeMode={cmd.Value}"
                                : $"ERROR: SafeMode={cmd.Value} was not applied. {DiagnosticMessage}";
                        }

                        case CliCommandKind.Exit:
                            if (ExitRequested is not { } exit)
                                return "ERROR: The app cannot exit now.";
                            // The answer has to reach the caller before the pipe closes.
                            _ = Task.Delay(500).ContinueWith(_ => exit(), TaskScheduler.Default);
                            return "OK: Exiting";

                        case CliCommandKind.Help:
                            return CliCommandParser.GetHelpText();

                        default:
                            return $"ERROR: {cmd.Error ?? "Unsupported command."}";
                    }
                }).Task.Unwrap();
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[CLI] Command '{cmd.Kind}' failed: {ex.Message}");
                return $"ERROR: {ex.Message}";
            }
        }

        #endregion

        #region Startup Verification / Conflicting Acer Services Banner

        public bool HasStartupWarningBanner
        {
            get => _hasStartupWarningBanner;
            private set => SetProperty(ref _hasStartupWarningBanner, value);
        }

        public string StartupWarningBannerText
        {
            get => _startupWarningBannerText;
            private set => SetProperty(ref _startupWarningBannerText, value);
        }

        public bool HasConflictingAcerServices
        {
            get => _hasConflictingAcerServices;
            private set => SetProperty(ref _hasConflictingAcerServices, value);
        }

        public void RefreshStartupVerificationBanner()
        {
            var result = LastDeviceVerification;
            if (result is null || _startupWarningBannerDismissed)
            {
                HasConflictingAcerServices = false;
                StartupWarningBannerText = string.Empty;
                HasStartupWarningBanner = false;
                return;
            }

            var warnings = result.Checks
                .Where(c => c.Status == VerificationCheckStatus.Warning)
                .ToList();

            if (warnings.Count == 0)
            {
                HasConflictingAcerServices = false;
                StartupWarningBannerText = string.Empty;
                HasStartupWarningBanner = false;
                return;
            }

            var conflictCheck = warnings.FirstOrDefault(
                c => string.Equals(c.Feature, "VendorServiceConflict", StringComparison.OrdinalIgnoreCase));

            HasConflictingAcerServices = conflictCheck is not null;
            StartupWarningBannerText = conflictCheck is not null
                ? conflictCheck.Detail
                : string.Join(" • ", warnings.Select(w => $"{w.Feature}: {w.Detail}"));
            HasStartupWarningBanner = true;
        }

        [RelayCommand]
        private async Task StopConflictingServicesAsync()
        {
            if (_disposed) return;
            IsBusy = true;
            try
            {
                bool ok = await Task.Run(() =>
                {
                    bool stopped = AcerServiceDebloater.StopAndDisableAll();
                    return stopped && AcerServiceDebloater.GetRunningConflictingServices().Count == 0;
                });

                if (_disposed) return;
                _startupWarningBannerDismissed = false;
                IsAcerServicesDebloated = AcerServiceDebloater.AreAllServicesDisabled();
                DebloaterStatusText = IsAcerServicesDebloated
                    ? "Acer OEM Services: Stopped & Disabled (~400MB Saved)"
                    : "Acer OEM Services: Active";

                await RunStartupDeviceVerificationAsync();
                if (ok)
                    DiagnosticMessage = "Conflicting Acer services stopped and disabled.";
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[DeviceVerify] StopConflictingServices failed: {ex.Message}");
                DiagnosticMessage = $"Failed to stop conflicting services: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void DismissStartupWarning()
        {
            _startupWarningBannerDismissed = true;
            HasStartupWarningBanner = false;
        }

        #endregion

        #region Mode / Nitro Key Learn

        public bool IsLearningModeKey
        {
            get => _isLearningModeKey;
            private set
            {
                if (SetProperty(ref _isLearningModeKey, value))
                {
                    OnPropertyChanged(nameof(LearnModeKeyActionText));
                    OnPropertyChanged(nameof(ShowModeKeyBindingSummary));
                }
            }
        }

        public string LearnModeKeyActionText => IsLearningModeKey
            ? LocalizationService.Translate("Listening...")
            : LocalizationService.Translate("Learn");

        public string ModeKeyBindingSummary
        {
            get => _modeKeyBindingSummary;
            private set => SetProperty(ref _modeKeyBindingSummary, value);
        }

        public bool HasCustomModeKeyBinding
        {
            get => _hasCustomModeKeyBinding;
            private set
            {
                if (SetProperty(ref _hasCustomModeKeyBinding, value))
                    OnPropertyChanged(nameof(ShowModeKeyBindingSummary));
            }
        }

        /// <summary>These two lines are built once as a whole, so a new language needs them built again.</summary>
        private void RefreshLocalizedSummaries()
        {
            if (!HasCustomModeKeyBinding) RefreshModeKeyBindingSummary(null, null, null);
            RefreshAutomationStatusSummary(NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.AutomationRules?.Count ?? 0);
        }

        private void RefreshModeKeyBindingSummary(string? hidHex, int? scanCode, int? vkCode)
        {
            if (!string.IsNullOrWhiteSpace(hidHex))
            {
                HasCustomModeKeyBinding = true;
                ModeKeyBindingSummary = $"HID: {hidHex.Trim()}";
            }
            else if (scanCode.HasValue || vkCode.HasValue)
            {
                HasCustomModeKeyBinding = true;
                string scText = scanCode.HasValue ? $"SC 0x{scanCode.Value:X2}" : "";
                string vkText = vkCode.HasValue ? $"VK 0x{vkCode.Value:X2}" : "";
                ModeKeyBindingSummary = string.Join(" / ", new[] { scText, vkText }.Where(s => s.Length > 0));
            }
            else
            {
                HasCustomModeKeyBinding = false;
                ModeKeyBindingSummary = LocalizationService.Translate("Default (Auto-Detect)");
            }
        }

        [RelayCommand]
        private void StartModeKeyLearn()
        {
            if (_disposed) return;

            if (IsLearningModeKey)
            {
                CancelModeKeyLearn();
                return;
            }

            CancellationTokenSource cts;
            lock (_modeKeyLearnSync)
            {
                _modeKeyLearnCts?.Cancel();
                _modeKeyLearnCts?.Dispose();
                cts = new CancellationTokenSource();
                _modeKeyLearnCts = cts;
            }

            CancellationToken stopped = cts.Token;
            int captured = 0;
            IsLearningModeKey = true;

            void OnHidCaptured(string hex)
            {
                if (Interlocked.Exchange(ref captured, 1) != 0)
                    return;
                CancelModeKeyLearnListenersOnly();
                HidModeKeyWatcher.CustomModeKeyHidHex = hex;
                KeyboardHook.CustomModeKeyScanCode = null;
                KeyboardHook.CustomModeKeyVkCode = null;
                try
                {
                    ConfigurationService.Instance.Update(cfg =>
                    {
                        cfg.General.CustomModeKeyHidHex = hex;
                        cfg.General.CustomModeKeyScanCode = null;
                        cfg.General.CustomModeKeyVkCode = null;
                    });
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    IsLearningModeKey = false;
                    RefreshModeKeyBindingSummary(hex, null, null);
                });
            }

            void OnKeyCaptured(int scanCode, int vkCode)
            {
                if (Interlocked.Exchange(ref captured, 1) != 0)
                    return;
                CancelModeKeyLearnListenersOnly();
                HidModeKeyWatcher.CustomModeKeyHidHex = null;
                KeyboardHook.CustomModeKeyScanCode = scanCode;
                KeyboardHook.CustomModeKeyVkCode = vkCode;
                try
                {
                    ConfigurationService.Instance.Update(cfg =>
                    {
                        cfg.General.CustomModeKeyHidHex = null;
                        cfg.General.CustomModeKeyScanCode = scanCode;
                        cfg.General.CustomModeKeyVkCode = vkCode;
                    });
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed) return;
                    IsLearningModeKey = false;
                    RefreshModeKeyBindingSummary(null, scanCode, vkCode);
                });
            }

            _hidModeKeyWatcher.BeginKeyLearn(OnHidCaptured);
            KeyboardHookInstance?.BeginKeyLearn(OnKeyCaptured);

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stopped).ConfigureAwait(false);
                    if (Interlocked.Exchange(ref captured, 1) == 0)
                    {
                        CancelModeKeyLearnListenersOnly();
                        _ = _dispatcher.BeginInvoke(() =>
                        {
                            if (!_disposed)
                                IsLearningModeKey = false;
                        });
                    }
                }
                catch (OperationCanceledException) { }
            });
        }

        private void CancelModeKeyLearnListenersOnly()
        {
            try { _hidModeKeyWatcher.CancelKeyLearn(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { KeyboardHookInstance?.CancelKeyLearn(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            lock (_modeKeyLearnSync)
            {
                try { _modeKeyLearnCts?.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { _modeKeyLearnCts?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                _modeKeyLearnCts = null;
            }
        }

        private void CancelModeKeyLearn()
        {
            CancelModeKeyLearnListenersOnly();
            if (!_disposed)
            {
                if (_dispatcher.CheckAccess())
                    IsLearningModeKey = false;
                else
                    _ = _dispatcher.BeginInvoke(() => { if (!_disposed) IsLearningModeKey = false; });
            }
        }

        [RelayCommand]
        private void ClearModeKeyBinding()
        {
            CancelModeKeyLearn();
            HidModeKeyWatcher.CustomModeKeyHidHex = null;
            KeyboardHook.CustomModeKeyScanCode = null;
            KeyboardHook.CustomModeKeyVkCode = null;
            try
            {
                ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.General.CustomModeKeyHidHex = null;
                    cfg.General.CustomModeKeyScanCode = null;
                    cfg.General.CustomModeKeyVkCode = null;
                });
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            RefreshModeKeyBindingSummary(null, null, null);
        }

        #endregion

        #region Automation Rules

        public bool IsAutomationEnabled
        {
            get => _isAutomationEnabled;
            set
            {
                if (!SetProperty(ref _isAutomationEnabled, value))
                    return;

                _automationEngine.ResetState();
                int ruleCount = 0;
                try
                {
                    ConfigurationService.Instance.Update(cfg =>
                    {
                        cfg.General.AutomationEnabled = value;
                        ruleCount = cfg.General.AutomationRules?.Count ?? 0;
                    });
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"[Automation] Persist failed: {ex.Message}");
                }

                RefreshAutomationStatusSummary(ruleCount);
                SyncAutomationTimerState();
                if (value)
                    EvaluateAutomationRules(forceReevaluate: true);
            }
        }

        internal AutomationRulesViewModel CreateAutomationRules() => new(
            AvailableSourceProfileNames,
            AvailableRefreshRates.Where(rate => rate.EndsWith(" Hz", StringComparison.Ordinal)).ToArray(),
            () => RefreshAutomationStatusSummary(
                ConfigurationService.Instance.GetCurrent().General.AutomationRules?.Count ?? 0));

        private void SyncAutomationTimerState()
        {
            if (_disposed || !_isAutomationEnabled)
            {
                StopAutomationTimer();
                return;
            }
            if (_automationTimer == null)
            {
                _automationTimer = new Timer(_ =>
                {
                    if (_disposed || !_isAutomationEnabled) return;
                    if (Interlocked.Exchange(ref _automationEvalInFlight, 1) != 0) return;
                    try { EvaluateAutomationRules(); }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    finally { Interlocked.Exchange(ref _automationEvalInFlight, 0); }
                }, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
            }
        }

        private void StopAutomationTimer()
        {
            var timer = Interlocked.Exchange(ref _automationTimer, null);
            try { timer?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        public bool ShowModeKeyBindingSummary => HasCustomModeKeyBinding || IsLearningModeKey;

        public string AutomationStatusSummary
        {
            get => _automationStatusSummary;
            private set => SetProperty(ref _automationStatusSummary, value);
        }

        private void RefreshAutomationStatusSummary(int ruleCount)
        {
            string state = IsAutomationEnabled
                ? LocalizationService.Translate("Enabled")
                : LocalizationService.Translate("Disabled");
            AutomationStatusSummary = $"{state} ({ruleCount})";
        }

        internal Func<bool?> ExternalDisplayProvider { get; set; } = NitroController.Helpers.ExternalDisplay.IsConnected;

        internal bool IsExternalDisplayConnected() => ExternalDisplayProvider() ?? HasMultipleMonitors;

        public void EvaluateAutomationRules(bool forceReevaluate = false)
        {
            if (_disposed || !IsAutomationEnabled)
                return;

            List<AutomationRule> rules;
            try
            {
                var general = ConfigurationService.Instance.GetCurrent().General;
                if (!general.AutomationEnabled || general.AutomationRules is not { Count: > 0 })
                    return;
                rules = general.AutomationRules;
            }
            catch
            {
                return;
            }

            IReadOnlyCollection<string> runningProcesses = Array.Empty<string>();
            if (rules.Any(r => r is { Enabled: true, Trigger: AutomationTriggerType.ProcessRunning }))
            {
                runningProcesses = SnapshotRunningProcesses();
            }

            bool hasExternalMonitor = rules.Any(r => r is { Enabled: true, Trigger: AutomationTriggerType.ExternalMonitorConnected })
                && IsExternalDisplayConnected();

            var context = new AutomationContext(
                IsOnAcPower: IsAcConnected,
                HasExternalMonitor: hasExternalMonitor,
                LocalTime: TimeOnly.FromDateTime(DateTime.Now),
                RunningProcesses: runningProcesses);

            var triggered = AutomationRuleEngine.WithoutOverruled(
                _automationEngine.Evaluate(rules, context, forceReevaluate), rules, context);
            if (triggered.Count == 0)
                return;

            foreach (var rule in triggered)
                ApplyAutomationAction(rule);
        }

        private void ApplyAutomationAction(AutomationRule rule)
        {
            _ = _dispatcher.BeginInvoke(async () =>
            {
                if (_disposed) return;
                try
                {
                    switch (rule.Action)
                    {
                        case AutomationActionType.SetPowerMode:
                        {
                            byte? modeByte = (rule.ActionParameter ?? string.Empty).Trim().ToLowerInvariant() switch
                            {
                                "silent" or "quiet" or "0" => 0x00,
                                "balanced" or "1" => 0x01,
                                "performance" or "4" => 0x04,
                                "turbo" or "5" => 0x05,
                                "eco" or "6" => 0x06,
                                _ => null
                            };
                            if (modeByte.HasValue)
                                await SetModeAsync(modeByte.Value);
                            break;
                        }
                        case AutomationActionType.SetRefreshRate:
                        {
                            if (int.TryParse(rule.ActionParameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hz) && hz > 0)
                                await SetRefreshRateAsync(hz);
                            break;
                        }
                        case AutomationActionType.SetRgbEnabled:
                        {
                            bool enable = rule.ActionParameter.Trim().Equals("on", StringComparison.OrdinalIgnoreCase)
                                || rule.ActionParameter.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
                                || rule.ActionParameter.Trim() == "1";
                            IsKeyboardLightingOff = !enable;
                            break;
                        }
                        case AutomationActionType.SetRgbBrightness:
                        {
                            if (int.TryParse(rule.ActionParameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out int brightness))
                                RgbBrightness = Math.Clamp(brightness, 0, 100);
                            break;
                        }
                        case AutomationActionType.SetFanMode:
                        {
                            if (!string.IsNullOrWhiteSpace(rule.ActionParameter))
                                await ApplyQuickFanModeAsync(rule.ActionParameter.Trim());
                            break;
                        }
                        case AutomationActionType.SleepDgpu:
                        {
                            if (ShowIgpuOnlyTile && SetGpuMuxModeCommand.CanExecute("igpu"))
                                SetGpuMuxModeCommand.Execute("igpu");
                            break;
                        }
                    }
                    AppLogger.Log($"[Automation] Executed rule '{rule.Name}' ({rule.Trigger} -> {rule.Action}={rule.ActionParameter}).");
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"[Automation] Rule '{rule.Name}' failed: {ex.Message}");
                }
            });
        }

        private static IReadOnlyCollection<string> SnapshotRunningProcesses()
        {
            var names = new List<string>();
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try { names.Add(p.ProcessName); }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return names;
        }

        #endregion
    }
}
