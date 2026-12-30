using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NitroController.Core.Battery;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        public static readonly string[] WindowsPowerModeOverrideOptions =
        {
            "Auto",
            "Best Power Efficiency",
            "Balanced",
            "Best Performance"
        };

        public IReadOnlyList<string> HibernateAfterBatteryOptions { get; } = new[]
        {
            "Off", "15 min", "30 min", "60 min", "120 min"
        };

        public IReadOnlyList<string> BatteryBacklightTimeoutOptions { get; } = new[]
        {
            "Same as AC", "Never", "15s", "30s", "60s"
        };

        private string _selectedHibernateAfterBatteryOption = "Off";
        private string _selectedBatteryBacklightTimeoutOption = "Same as AC";
        private bool _isGlobalModeCycleHotkeyEnabled = true;
        private bool _initializingGHelperFeatures;

        private void InitializeGHelperFeatures()
        {
            _initializingGHelperFeatures = true;
            try
            {
                var cfg = ConfigurationService.Instance.GetCurrent();

                // 1. Per-mode Windows Power Mode overlay resolver
                WindowsPowerPolicy.PerModeOverlayResolver = ResolveWindowsPowerModeOverrideForAcerMode;
                WindowsPowerPolicy.PerModePlanResolver = mode => PowerPlanForMode(mode);

                // 2. Global Mode Cycle Hotkey (Ctrl+Shift+F5)
                _isGlobalModeCycleHotkeyEnabled = cfg.General.GlobalModeCycleHotkeyEnabled;
                KeyboardHook.GlobalModeCycleHotkeyEnabled = _isGlobalModeCycleHotkeyEnabled;

                // 3. Auto-Hibernate on Battery after X minutes of sleep
                int hibMins = BatteryHibernateService.NormalizeMinutes(cfg.Battery.HibernateAfterBatteryMinutes);
                _selectedHibernateAfterBatteryOption = FormatHibernateMinutesOption(hibMins);

                // 4. Separate Battery Keyboard Backlight Timeout
                int batTimeout = cfg.Lighting.Keyboard.BacklightTimeoutBatterySeconds;
                _selectedBatteryBacklightTimeoutOption = FormatBatteryBacklightTimeoutOption(batTimeout);
                ApplyEffectiveBacklightTimeoutForPowerSource(!IsAcConnected);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[GHelperFeatures] Init warning: {ex.Message}");
            }
            finally
            {
                _initializingGHelperFeatures = false;
            }
        }

        #region Auto-Hibernate on Battery

        public string SelectedHibernateAfterBatteryOption
        {
            get => _selectedHibernateAfterBatteryOption;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? "Off" : value;
                if (string.Equals(_selectedHibernateAfterBatteryOption, next, StringComparison.Ordinal))
                    return;
                _selectedHibernateAfterBatteryOption = next;
                OnPropertyChanged();
                if (_initializingGHelperFeatures) return;

                int minutes = ParseHibernateMinutesOption(next);
                try
                {
                    ConfigurationService.Instance.Update(cfg => cfg.Battery.HibernateAfterBatteryMinutes = minutes);
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                _ = Task.Run(() =>
                {
                    if (!BatteryHibernateService.TrySetBatteryHibernateAfterMinutes(minutes, out string? error))
                        AppLogger.Log($"[GHelperFeatures] Auto-Hibernate apply warning: {error}");
                });
            }
        }

        private static string FormatHibernateMinutesOption(int minutes) => minutes switch
        {
            <= 0 => "Off",
            <= 20 => "15 min",
            <= 45 => "30 min",
            <= 90 => "60 min",
            _ => "120 min"
        };

        private static int ParseHibernateMinutesOption(string? option) => option switch
        {
            "15 min" => 15,
            "30 min" => 30,
            "60 min" => 60,
            "120 min" => 120,
            _ => 0
        };

        #endregion

        #region Separate Battery Keyboard Backlight Timeout

        public string SelectedBatteryBacklightTimeoutOption
        {
            get => _selectedBatteryBacklightTimeoutOption;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? "Same as AC" : value;
                if (string.Equals(_selectedBatteryBacklightTimeoutOption, next, StringComparison.Ordinal))
                    return;
                _selectedBatteryBacklightTimeoutOption = next;
                OnPropertyChanged();
                if (_initializingGHelperFeatures) return;

                int seconds = ParseBatteryBacklightTimeoutOption(next);
                try
                {
                    ConfigurationService.Instance.Update(cfg => cfg.Lighting.Keyboard.BacklightTimeoutBatterySeconds = seconds);
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                ApplyEffectiveBacklightTimeoutForPowerSource(!IsAcConnected);
            }
        }

        internal void ApplyEffectiveBacklightTimeoutForPowerSource(bool onBattery)
        {
            try
            {
                var kbd = ConfigurationService.Instance.GetCurrent().Lighting.Keyboard;
                _hw.SetKbdBacklightTimeoutSeconds(ResolveKbdTimeoutSeconds(kbd.BacklightTimeoutSeconds, onBattery));
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        /// <summary>Timeout to send to the hardware: the battery override wins while on battery.</summary>
        private static int ResolveKbdTimeoutSeconds(int acSeconds, bool onBattery) =>
            KeyboardLightingConfig.ResolveEffectiveBacklightTimeoutSeconds(
                onBattery,
                acSeconds,
                ConfigurationService.Instance.GetCurrent().Lighting.Keyboard.BacklightTimeoutBatterySeconds);

        private static string FormatBatteryBacklightTimeoutOption(int seconds) => seconds switch
        {
            < 0 => "Same as AC",
            0 => "Never",
            <= 20 => "15s",
            <= 45 => "30s",
            _ => "60s"
        };

        private static int ParseBatteryBacklightTimeoutOption(string? option) => option switch
        {
            "Never" => 0,
            "15s" => 15,
            "30s" => 30,
            "60s" => 60,
            _ => -1
        };

        #endregion

        #region Global Mode Cycle Hotkey (Ctrl+Shift+F5)

        public bool IsGlobalModeCycleHotkeyEnabled
        {
            get => _isGlobalModeCycleHotkeyEnabled;
            set
            {
                if (_isGlobalModeCycleHotkeyEnabled == value) return;
                _isGlobalModeCycleHotkeyEnabled = value;
                OnPropertyChanged();
                KeyboardHook.GlobalModeCycleHotkeyEnabled = value;
                if (_initializingGHelperFeatures) return;

                try
                {
                    ConfigurationService.Instance.Update(cfg => cfg.General.GlobalModeCycleHotkeyEnabled = value);
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
        }

        #endregion

        #region Per-Mode Windows Power Mode Override

        private static int? ResolveWindowsPowerModeOverrideForAcerMode(byte acerMode)
        {
            try
            {
                var tuning = ConfigurationService.Instance.GetCurrent().Tuning;
                var profile = acerMode switch
                {
                    0x06 => tuning.Eco,
                    0x00 => tuning.Quiet,
                    0x04 => tuning.Performance,
                    0x05 => tuning.Turbo,
                    _ => tuning.Balanced
                };
                return profile.WindowsPowerModeOverride;
            }
            catch
            {
                return null;
            }
        }

        public int GetWindowsPowerModeOverrideIndexForModeIndex(int modeIndex)
        {
            try
            {
                var tuning = ConfigurationService.Instance.GetCurrent().Tuning;
                var profile = modeIndex switch
                {
                    0 => tuning.Eco,
                    1 => tuning.Quiet,
                    3 => tuning.Performance,
                    4 => tuning.Turbo,
                    _ => tuning.Balanced
                };
                return profile.WindowsPowerModeOverride is int ov and >= 0 and <= 2 ? ov + 1 : 0;
            }
            catch
            {
                return 0;
            }
        }

        public void SetWindowsPowerModeOverrideIndexForModeIndex(int modeIndex, int dropdownIndex)
        {
            int? overlay = dropdownIndex is >= 1 and <= 3 ? dropdownIndex - 1 : null;
            try
            {
                ConfigurationService.Instance.Update(cfg =>
                {
                    var profile = modeIndex switch
                    {
                        0 => cfg.Tuning.Eco,
                        1 => cfg.Tuning.Quiet,
                        3 => cfg.Tuning.Performance,
                        4 => cfg.Tuning.Turbo,
                        _ => cfg.Tuning.Balanced
                    };
                    profile.WindowsPowerModeOverride = overlay;
                });

                byte editedMode = modeIndex switch
                {
                    0 => 0x06,
                    1 => 0x00,
                    3 => 0x04,
                    4 => 0x05,
                    _ => 0x01
                };
                if (ActivePowerMode == editedMode)
                {
                    _ = Task.Run(() =>
                    {
                        try { WindowsPowerPolicy.ApplyOverlay(WindowsPowerPolicy.OverlaySchemeForMode(editedMode)); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    });
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        #endregion
    }
}
