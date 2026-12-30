using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using NitroController.Core.Driver;
using NitroController.Frontend.Controls;
using NitroController.Frontend.ViewModels;
using NitroController.Helpers;

namespace NitroController.Frontend.Views
{
    public partial class ModeSettingsWindow : Window, Services.IUnsavedEdits
    {
        private int _selectedModeIndex = 2; // 0=Eco, 1=Quiet, 2=Balanced, 3=Perf, 4=Turbo
        private bool _isUpdatingUi;
        private readonly Services.DraftSet<int, NitroController.Core.Configuration.ModeTuningConfig> _drafts = new();
        bool Services.IUnsavedEdits.HasUnsavedEdits => _drafts.HasUnsavedEdits;
        private NitroController.Core.Configuration.ModeTuningConfig Draft => _drafts[_selectedModeIndex];
        private readonly System.Windows.Threading.DispatcherTimer _verificationTimer = new()
        {
            Interval = TimeSpan.FromSeconds(3)
        };

        private readonly System.Windows.Threading.DispatcherTimer _externalToolTimer = new()
        {
            Interval = TimeSpan.FromSeconds(3)
        };

        public ModeSettingsWindow()
        {
            InitializeComponent();
            SliderGpuDelta.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderGpuDelta);
            SliderGpuDynamicBoost.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderGpuDynamicBoost);
            SliderPlatformPowerOffset.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderPlatformPowerOffset);
            SliderGpuCoreClock.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderGpuCoreClock);
            SliderGpuMemoryClock.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderGpuMemoryClock);
            SliderGpuThermalTarget.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderGpuThermalTarget);
            SliderTau.PreviewMouseLeftButtonUp += (_, _) => CommitSlider(SliderTau);
            _verificationTimer.Tick += (_, _) =>
            {
                _verificationTimer.Stop();
                SetVerificationText(string.Empty);
            };
            _externalToolTimer.Tick += async (_, _) => await RefreshExternalToolsAsync();
            LimitHeight(SystemParameters.WorkArea.Height);
            Services.WindowPlacement.TrackWorkAreaHeight(this, LimitHeight);
            Loaded += ModeSettingsWindow_Loaded;
            foreach (string name in MainViewModel.CpuBoostModeNames)
                DropdownCpuBoost.Items.Add(name);
            DropdownCpuBoost.SelectionChanged += CpuBoostDropdown_Changed;
            foreach (string name in MainViewModel.WindowsPowerModeOverrideOptions)
                DropdownWindowsPowerMode.Items.Add(name);
            DropdownWindowsPowerMode.SelectionChanged += WindowsPowerModeDropdown_Changed;
            DropdownPowerPlan.SelectionChanged += PowerPlanDropdown_Changed;
            // Plans can be added or removed while this window is open.
            DropdownPowerPlan.ComboBox.DropDownOpened += (_, _) => RefreshPowerPlans();
            Closed += (_, _) =>
            {
                _verificationTimer.Stop();
                _externalToolTimer.Stop();
                if (DataContext is MainViewModel vm)
                    vm.PropertyChanged -= OnTuningVmPropertyChanged;
                DropdownCpuBoost.SelectionChanged -= CpuBoostDropdown_Changed;
                DropdownWindowsPowerMode.SelectionChanged -= WindowsPowerModeDropdown_Changed;
            };
        }

        private void LimitHeight(double workAreaHeight)
        {
            MaxHeight = Math.Max(400, workAreaHeight - 40);
            TuningScroll.MaxHeight = MaxHeight - 292;
        }

        private void SetVerificationText(string text, Brush? foreground = null)
        {
            bool hasText = !string.IsNullOrWhiteSpace(text);
            TuningVerificationText.Text = hasText ? text : string.Empty;
            if (foreground is not null)
                TuningVerificationText.Foreground = foreground;
            TuningVerificationText.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            TuningVerificationText.Margin = hasText ? new Thickness(14, 8, 14, 4) : new Thickness(14, 0, 14, 0);
        }

        private async void ModeSettingsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged -= OnTuningVmPropertyChanged;
                vm.PropertyChanged += OnTuningVmPropertyChanged;
                vm.RefreshGpuTuningAvailability();
                await vm.RefreshProchotLockStateAsync();
            }
            SyncFromViewModel();
            await RefreshExternalToolsAsync();
            if (IsLoaded) _externalToolTimer.Start();
        }

        private async System.Threading.Tasks.Task RefreshExternalToolsAsync()
        {
            if (DataContext is not MainViewModel vm) return;
            await vm.RefreshExternalTuningAsync();
            UpdateApplyLimitPanels();
        }

        private void OnTuningVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.IsHardwareTuningEnabled) && IsLoaded)
            {
                _drafts.Clear();
                LoadModeData();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsProchotOffsetEnabled) && !_isUpdatingUi)
            {
                if (SwitchProchotOffset != null &&
                    SwitchProchotOffset.IsChecked != (DataContext as MainViewModel)?.IsProchotOffsetEnabled)
                {
                    _isUpdatingUi = true;
                    SwitchProchotOffset.IsChecked = (DataContext as MainViewModel)?.IsProchotOffsetEnabled == true;
                    _isUpdatingUi = false;
                }
                UpdateActionButtonsEnabled();
            }
        }

        private static byte ModeByteForEditorIndex(int index) => index switch
        {
            0 => 0x06,
            1 => 0x00,
            2 => 0x01,
            3 => 0x04,
            4 => 0x05,
            _ => 0x01
        };

        private static int EditorIndexForModeByte(byte mode) => mode switch
        {
            0x06 => 0,
            0x00 => 1,
            0x04 => 3,
            0x05 => 4,
            _ => 2
        };

        private void DimUnsupportedModes(MainViewModel vm)
        {
            if (ComboModeSelect == null) return;
            for (int i = 0; i < ComboModeSelect.Items.Count && i < 5; i++)
            {
                if (ComboModeSelect.Items[i] is System.Windows.Controls.ComboBoxItem item)
                {
                    bool supported = vm.IsPowerModeSupported(ModeByteForEditorIndex(i));
                    Controls.FeatureSupport.SetIsSupported(item, supported);
                }
            }
        }

        internal void SyncFromViewModel()
        {
            if (DataContext is MainViewModel vm)
            {
                DimUnsupportedModes(vm);
                byte resolvedMode = vm.ResolveSupportedPowerMode(vm.ActivePowerMode);
                _selectedModeIndex = EditorIndexForModeByte(resolvedMode);
            }

            RowProchotOffset.Value = (DataContext as MainViewModel)?.TuningEditorProchotOffset is int offset ? offset : double.NaN;
            if (SyncAllModesRow != null)
            {
                _isUpdatingUi = true;
                SyncAllModesRow.IsChecked = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.SyncAllTuningModes;
                _isUpdatingUi = false;
            }
            LoadModeData();
        }

        private void ComboModeSelect_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (ComboModeSelect == null || _isUpdatingUi || !IsLoaded || ComboModeSelect.SelectedIndex < 0) return;
            if (DataContext is MainViewModel vm && !vm.IsPowerModeSupported(ModeByteForEditorIndex(ComboModeSelect.SelectedIndex)))
            {
                _isUpdatingUi = true;
                ComboModeSelect.SelectedIndex = _selectedModeIndex;
                _isUpdatingUi = false;
                return;
            }
            _selectedModeIndex = ComboModeSelect.SelectedIndex;
            LoadModeData();
        }

        private static string FormatTau(int seconds)
        {
            string text = CpuPowerLimitConfiguration.FormatTauSelection(seconds);
            return text is "Off" ? Services.LocalizationService.Translate(text) : text;
        }

        private int ReadTauSeconds() =>
            CpuPowerLimitConfiguration.TauSecondsForIndex((int)Math.Round(SliderTau?.Value ?? 0));

        private string GetSelectedModeName() => _selectedModeIndex switch
        {
            0 => "Eco",
            1 => "Quiet",
            2 => "Balanced",
            3 => "Performance",
            4 => "Turbo",
            _ => "Custom"
        };

        private void LoadModeData()
        {
            if (DataContext is not MainViewModel vm) return;
            _isUpdatingUi = true;
            if (!_drafts.ContainsKey(_selectedModeIndex)) _drafts.Load(_selectedModeIndex, vm.TuningEditorMode(_selectedModeIndex));
            SetVerificationText(string.Empty);

            if (ComboModeSelect != null && ComboModeSelect.SelectedIndex != _selectedModeIndex)
            {
                ComboModeSelect.SelectedIndex = _selectedModeIndex;
            }

            int pl1 = Draft.CpuPl1Watts ?? 0;
            int pl2 = Draft.CpuPl2Watts ?? 0;
            int limitedPl1 = vm.LimitPl1ToPlatform(pl1);
            WriteClampedLimitsToEditor(limitedPl1, vm.LimitPl2(limitedPl1, pl2));

            if (SliderTau != null)
            {
                int tau = CpuPowerLimitConfiguration.SnapTauSelection(Draft.TauSeconds ?? 0);
                SliderTau.Maximum = CpuPowerLimitConfiguration.TauSliderMaximum;
                SliderTau.Value = CpuPowerLimitConfiguration.TauStepIndex(tau);
                if (LabelTau != null) LabelTau.Text = FormatTau(tau);
            }

            if (DropdownCpuBoost != null)
                DropdownCpuBoost.SelectedIndex = Math.Clamp(Draft.EffectiveCpuBoostMode ?? vm.CpuBoostForModeIndex(_selectedModeIndex), 0, 6);
            if (DropdownWindowsPowerMode != null)
                DropdownWindowsPowerMode.SelectedIndex = vm.GetWindowsPowerModeOverrideIndexForModeIndex(_selectedModeIndex);
            RefreshPowerPlans();

            SliderGpuDelta.Value = Draft.GpuDeltaWatts ?? 0;
            SliderGpuDynamicBoost.Value = Draft.GpuDynamicBoostWatts ?? 0;
            SliderPlatformPowerOffset.Value = Draft.PlatformPowerOffsetWatts ?? 0;
            if (!Draft.CpuPl1Watts.HasValue) RowPl1.Value = double.NaN;
            if (!Draft.CpuPl2Watts.HasValue) RowPl2.Value = double.NaN;
            if (!Draft.TauSeconds.HasValue && LabelTau is not null) LabelTau.Text = string.Empty;
            if (RowProchotOffset != null)
                RowProchotOffset.Value = vm.TuningEditorProchotOffset is int offset ? offset : double.NaN;
            if (SwitchProchotOffset != null)
                SwitchProchotOffset.IsChecked = vm.IsProchotOffsetEnabled;
            if (SwitchApplyCpuLimits != null)
                SwitchApplyCpuLimits.IsChecked = Draft.ApplyCpuLimits;
            if (vm.IsGpuProfileTuningAvailable)
            {
                if (GpuLimitsPanel != null) GpuLimitsPanel.Visibility = Visibility.Visible;
                if (GpuClockLockPanel != null) GpuClockLockPanel.Visibility = Visibility.Collapsed;
                if (SwitchApplyGpuLimits != null)
                {
                    SwitchApplyGpuLimits.IsEnabled = true;
                    SwitchApplyGpuLimits.IsChecked = Draft.ApplyGpuLimits;
                }
            }
            else
            {
                if (GpuLimitsPanel != null) GpuLimitsPanel.Visibility = Visibility.Collapsed;
                if (GpuClockLockPanel != null) GpuClockLockPanel.Visibility = Visibility.Visible;
                if (SwitchApplyGpuLimits != null)
                {
                    SwitchApplyGpuLimits.IsEnabled = vm.IsGpuClockLockFallbackAvailable;
                    SwitchApplyGpuLimits.IsChecked = Draft.ApplyGpuClockLock && vm.IsGpuClockLockFallbackAvailable;
                }
            }
            if (SliderGpuClockLockPower != null)
            {
                int defaultWatts = GetDefaultClockLockWattsForMode(_selectedModeIndex);
                SliderGpuClockLockPower.Value = Draft.GpuClockLockWatts ?? defaultWatts;
                UpdateGpuClockLockLabels();
            }
            if (SliderGpuCoreClock != null)
                SliderGpuCoreClock.Value = Draft.GpuCoreClockOffsetMhz ?? 0;
            if (SliderGpuMemoryClock != null)
                SliderGpuMemoryClock.Value = Draft.GpuMemoryClockOffsetMhz ?? 0;
            if (SwitchApplyGpuClocks != null)
                SwitchApplyGpuClocks.IsChecked = Draft.ApplyGpuClockOffsets && vm.IsGpuClockTuningAvailable;
            if (SliderGpuThermalTarget != null)
            {
                SliderGpuThermalTarget.Minimum = vm.GpuThermalTargetMinCelsius;
                SliderGpuThermalTarget.Maximum = vm.GpuThermalTargetMaxCelsius;
                SliderGpuThermalTarget.Value = Math.Clamp(
                    Draft.GpuThermalTargetCelsius ?? vm.GpuThermalTargetMaxCelsius,
                    vm.GpuThermalTargetMinCelsius,
                    vm.GpuThermalTargetMaxCelsius);
            }
            if (SwitchApplyGpuThermalTarget != null)
                SwitchApplyGpuThermalTarget.IsChecked = Draft.GpuThermalTargetCelsius.HasValue && vm.IsGpuThermalTargetSupported;
            UpdateGpuDraftLabels();
            UpdateGpuClockLabels();
            UpdateGpuThermalTargetLabel();
            UpdateApplyLimitPanels();
            UpdateActionButtonsEnabled();
            _isUpdatingUi = false;
        }

        private void ApplyLimitsToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || !_drafts.ContainsKey(_selectedModeIndex)) return;
            Draft.ApplyCpuLimits = SwitchApplyCpuLimits?.IsChecked == true;
            bool gpuOk = DataContext is MainViewModel { IsGpuProfileTuningAvailable: true };
            bool fallbackOk = DataContext is MainViewModel { IsGpuClockLockFallbackAvailable: true };
            if (gpuOk)
            {
                Draft.ApplyGpuLimits = SwitchApplyGpuLimits?.IsChecked == true;
                Draft.ApplyGpuClockLock = false;
            }
            else if (fallbackOk)
            {
                Draft.ApplyGpuLimits = false;
                Draft.ApplyGpuClockLock = SwitchApplyGpuLimits?.IsChecked == true;
            }
            bool clocksOk = DataContext is MainViewModel { IsGpuClockTuningAvailable: true };
            Draft.ApplyGpuClockOffsets = clocksOk && SwitchApplyGpuClocks?.IsChecked == true;
            bool thermalOk = DataContext is MainViewModel { IsGpuThermalTargetSupported: true };
            if (thermalOk && SwitchApplyGpuThermalTarget?.IsChecked == true && SliderGpuThermalTarget != null)
                Draft.GpuThermalTargetCelsius = (int)Math.Round(SliderGpuThermalTarget.Value);
            else
                Draft.GpuThermalTargetCelsius = null;
            UpdateGpuThermalTargetLabel();
            UpdateApplyLimitPanels();
            UpdateActionButtonsEnabled();
        }

        private void ProchotOffsetToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm) return;
            bool enabled = SwitchProchotOffset?.IsChecked == true;
            vm.IsProchotOffsetEnabled = enabled;
            if (enabled && vm.ProchotOffsetCelsius is null)
                RowProchotOffset_LostFocus(RowProchotOffset, new RoutedEventArgs());
            UpdateActionButtonsEnabled();
        }

        private void UpdateApplyLimitPanels()
        {
            var tuning = DataContext as MainViewModel;
            bool cpuHere = tuning?.CpuLimitsNote.State != ExternalToolNoteState.Managed;
            bool clocksHere = tuning?.GpuClocksNote.State != ExternalToolNoteState.Managed;
            if (CpuLimitsHeader != null) CpuLimitsHeader.IsEnabled = cpuHere;
            if (GpuClocksHeader != null) GpuClocksHeader.IsEnabled = clocksHere;
            if (DropdownCpuBoost != null) DropdownCpuBoost.IsEnabled = cpuHere;
            if (CpuLimitsPanel != null)
                CpuLimitsPanel.IsEnabled = cpuHere && SwitchApplyCpuLimits?.IsChecked == true;
            bool gpuAvailable = DataContext is MainViewModel { IsGpuProfileTuningAvailable: true };
            if (GpuLimitsPanel != null)
                GpuLimitsPanel.IsEnabled = gpuAvailable && SwitchApplyGpuLimits?.IsChecked == true;
            bool fallbackAvailable = DataContext is MainViewModel { IsGpuClockLockFallbackAvailable: true };
            if (GpuClockLockPanel != null)
                GpuClockLockPanel.IsEnabled = clocksHere && fallbackAvailable && SwitchApplyGpuLimits?.IsChecked == true;
            bool clocksAvailable = DataContext is MainViewModel { IsGpuClockTuningAvailable: true };
            if (GpuClocksPanel != null)
                GpuClocksPanel.IsEnabled = clocksHere && clocksAvailable && SwitchApplyGpuClocks?.IsChecked == true;
            bool thermalAvailable = DataContext is MainViewModel { IsGpuThermalTargetSupported: true };
            if (GpuThermalTargetPanel != null)
                GpuThermalTargetPanel.IsEnabled = thermalAvailable && SwitchApplyGpuThermalTarget?.IsChecked == true;
        }

        private void UpdateActionButtonsEnabled()
        {
            bool tuningEnabled = DataContext is MainViewModel { IsHardwareTuningEnabled: true };
            bool anyLimits = SwitchApplyCpuLimits?.IsChecked == true
                || SwitchApplyGpuLimits?.IsChecked == true
                || SwitchApplyGpuClocks?.IsChecked == true
                || SwitchApplyGpuThermalTarget?.IsChecked == true;
            bool prochotOnly = SwitchProchotOffset?.IsChecked == true;
            bool canAct = tuningEnabled && (anyLimits || prochotOnly || DropdownCpuBoost?.SelectedIndex >= 0);
            if (BtnApply != null) BtnApply.IsEnabled = canAct;
            if (BtnSave != null) BtnSave.IsEnabled = canAct;
            if (BtnReset != null) BtnReset.IsEnabled = tuningEnabled;
        }

        private void CommitSlider(System.Windows.Controls.Slider slider)
        {
            if (_isUpdatingUi || !_drafts.ContainsKey(_selectedModeIndex)) return;
            if (ReferenceEquals(slider, SliderTau))
            {
                Draft.TauSeconds = ReadTauSeconds(); LabelTau.Text = FormatTau(Draft.TauSeconds.Value);
            }
            else if (ReferenceEquals(slider, SliderGpuCoreClock))
            {
                Draft.GpuCoreClockOffsetMhz = SnapGpuCoreClock(slider.Value);
                UpdateGpuClockLabels();
            }
            else if (ReferenceEquals(slider, SliderGpuMemoryClock))
            {
                Draft.GpuMemoryClockOffsetMhz = SnapGpuMemoryClock(slider.Value);
                UpdateGpuClockLabels();
            }
            else if (ReferenceEquals(slider, SliderGpuThermalTarget))
            {
                if (SwitchApplyGpuThermalTarget?.IsChecked == true)
                    Draft.GpuThermalTargetCelsius = (int)Math.Round(slider.Value);
                UpdateGpuThermalTargetLabel();
            }
            else
            {
                if (ReferenceEquals(slider, SliderGpuDelta)) Draft.GpuDeltaWatts = SnapGpuDelta(slider.Value);
                else if (ReferenceEquals(slider, SliderGpuDynamicBoost)) Draft.GpuDynamicBoostWatts = SnapGpuDynamicBoost(slider.Value);
                else Draft.PlatformPowerOffsetWatts = SnapPlatformPowerOffset(slider.Value);
                UpdateGpuDraftLabels();
            }
        }

        public static int SnapGpuCoreClock(double value) =>
            (int)Math.Round(Math.Clamp(value, -200, 250) / 10.0) * 10;

        public static int SnapGpuMemoryClock(double value) =>
            (int)Math.Round(Math.Clamp(value, -500, 1000) / 50.0) * 50;

        private void GpuClocks_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || !_drafts.ContainsKey(_selectedModeIndex)) return;
            // Arrow keys raise no mouse release, so the draft follows the slider itself.
            if (ReferenceEquals(sender, SliderGpuCoreClock)) Draft.GpuCoreClockOffsetMhz = SnapGpuCoreClock(SliderGpuCoreClock.Value);
            if (ReferenceEquals(sender, SliderGpuMemoryClock)) Draft.GpuMemoryClockOffsetMhz = SnapGpuMemoryClock(SliderGpuMemoryClock.Value);
            UpdateGpuClockLabels();
        }

        private void SliderGpuThermalTarget_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || !_drafts.ContainsKey(_selectedModeIndex)) return;
            if (SwitchApplyGpuThermalTarget?.IsChecked == true)
                Draft.GpuThermalTargetCelsius = (int)Math.Round(SliderGpuThermalTarget.Value);
            UpdateGpuThermalTargetLabel();
        }

        private void UpdateGpuThermalTargetLabel()
        {
            if (LabelGpuThermalTarget == null || SliderGpuThermalTarget == null) return;
            int val = (int)Math.Round(SliderGpuThermalTarget.Value);
            LabelGpuThermalTarget.Text = SwitchApplyGpuThermalTarget?.IsChecked == true
                ? $"{val}°C"
                : $"{val}°C ({Services.LocalizationService.Translate("Default")})";
        }

        private void UpdateGpuClockLabels()
        {
            if (LabelGpuCoreClock != null && SliderGpuCoreClock != null)
            {
                int val = SnapGpuCoreClock(SliderGpuCoreClock.Value);
                LabelGpuCoreClock.Text = val > 0 ? $"+{val} MHz" : $"{val} MHz";
            }
            if (LabelGpuMemoryClock != null && SliderGpuMemoryClock != null)
            {
                int val = SnapGpuMemoryClock(SliderGpuMemoryClock.Value);
                LabelGpuMemoryClock.Text = val > 0 ? $"+{val} MHz" : $"{val} MHz";
            }
        }

        private void UpdateGpuDraftLabels()
        {
            LabelGpuDelta.Text = Draft.GpuDeltaWatts.HasValue ? $"{Draft.GpuDeltaWatts} W" : string.Empty;
            LabelGpuDynamicBoost.Text = Draft.GpuDynamicBoostWatts.HasValue ? $"{Draft.GpuDynamicBoostWatts} W" : string.Empty;
            LabelPlatformPowerOffset.Text = Draft.PlatformPowerOffsetWatts.HasValue ? $"{Draft.PlatformPowerOffsetWatts} W" : string.Empty;
            RowGpuPower.Value = Draft.GpuDeltaWatts.HasValue && Draft.GpuDynamicBoostWatts.HasValue
                ? ReadGpuWatts() ?? double.NaN : double.NaN;
        }

        private void SliderGpuClockLockPower_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || !_drafts.ContainsKey(_selectedModeIndex)) return;
            int watts = (int)Math.Round(SliderGpuClockLockPower.Value / 5.0) * 5;
            Draft.GpuClockLockWatts = watts;
            Draft.GpuFrequencyCeilingMhz = NitroController.Gpu.GpuFrequencyCeilingConverter.WattsToFrequencyCeilingMhz(watts);
            UpdateGpuClockLockLabels();
            UpdateActionButtonsEnabled();
        }

        private void UpdateGpuClockLockLabels()
        {
            int watts = Draft.GpuClockLockWatts ?? (int)(SliderGpuClockLockPower?.Value ?? GetDefaultClockLockWattsForMode(_selectedModeIndex));
            int mhz = Draft.GpuFrequencyCeilingMhz ?? NitroController.Gpu.GpuFrequencyCeilingConverter.WattsToFrequencyCeilingMhz(watts);
            if (LabelGpuClockLockPower != null)
                LabelGpuClockLockPower.Text = $"{watts} W";
            if (LabelGpuFrequencyCeiling != null)
                LabelGpuFrequencyCeiling.Text = $"~{mhz} MHz";
        }

        public static int GetDefaultClockLockWattsForMode(int modeIndex) => modeIndex switch
        {
            0 => 45, // Eco
            1 => 55, // Quiet
            2 => 75, // Balanced
            3 => 95, // Performance
            4 => 115, // Turbo
            _ => 75
        };

        private (int pl1, int pl2) ReadClampedLimits(bool preferPl2)
        {
            if (DataContext is not MainViewModel vm)
                return (10, 10);

            int pl1 = vm.LimitPl1ToPlatform((int)Math.Round(RowPl1?.Value ?? 10));
            int pl2 = (int)Math.Round(RowPl2?.Value ?? pl1);
            if (preferPl2 && pl2 < pl1)
                pl1 = vm.LimitPl1ToPlatform(pl2);
            pl2 = vm.LimitPl2(pl1, pl2);
            return (pl1, pl2);
        }

        private void WriteClampedLimitsToEditor(int pl1, int pl2)
        {
            bool wasUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            if (RowPl1 != null) RowPl1.Value = pl1;
            if (RowPl2 != null) RowPl2.Value = pl2;
            _isUpdatingUi = wasUpdating;
        }

        private void StoreModeLimits(int pl1, int pl2)
        {
            if (DataContext is not MainViewModel vm) return;
            switch (_selectedModeIndex)
            {
                case 0: vm.CustomEcoPl1 = pl1; vm.CustomEcoPl2 = pl2; break;
                case 1: vm.CustomQuietPl1 = pl1; vm.CustomQuietPl2 = pl2; break;
                case 2: vm.CustomBalancedPl1 = pl1; vm.CustomBalancedPl2 = pl2; break;
                case 3: vm.CustomPerfPl1 = pl1; vm.CustomPerfPl2 = pl2; break;
                case 4: vm.CustomTurboPl1 = pl1; vm.CustomTurboPl2 = pl2; break;
            }
        }

        private void RowPl1_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm || !vm.IsHardwareTuningEnabled) return;
            Draft.CpuPl1Watts = double.IsFinite(RowPl1.Value) ? (int)RowPl1.Value : null;
            Draft.CpuPl2Watts = double.IsFinite(RowPl2.Value) ? (int)RowPl2.Value : null;
            if (!Draft.CpuPl1Watts.HasValue || !Draft.CpuPl2Watts.HasValue) return;
            var (pl1, pl2) = ReadClampedLimits(preferPl2: false);
            WriteClampedLimitsToEditor(pl1, pl2);
            StoreModeLimits(pl1, pl2);
            Draft.CpuPl1Watts = pl1; Draft.CpuPl2Watts = pl2;
        }

        private void RowProchotOffset_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm) return;
            RowProchotOffset.CommitText(notify: false);
            vm.ProchotOffsetCelsius = double.IsFinite(RowProchotOffset.Value)
                ? (int)Math.Round(RowProchotOffset.Value) : null;
        }

        private void RowPl2_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm || !vm.IsHardwareTuningEnabled) return;
            Draft.CpuPl1Watts = double.IsFinite(RowPl1.Value) ? (int)RowPl1.Value : null;
            Draft.CpuPl2Watts = double.IsFinite(RowPl2.Value) ? (int)RowPl2.Value : null;
            if (!Draft.CpuPl1Watts.HasValue || !Draft.CpuPl2Watts.HasValue) return;
            var (pl1, pl2) = ReadClampedLimits(preferPl2: true);
            WriteClampedLimitsToEditor(pl1, pl2);
            StoreModeLimits(pl1, pl2);
            Draft.CpuPl1Watts = pl1; Draft.CpuPl2Watts = pl2;
        }

        private int? ReadGpuWatts()
        {
            int? baseWatts = (DataContext as MainViewModel)?.GpuBasePowerWatts;
            return ReadGpuOffsets().NominalReferenceWatts(baseWatts);
        }

        private GpuPowerOffsets ReadGpuOffsets() => new(
            SnapGpuDelta(SliderGpuDelta.Value),
            SnapGpuDynamicBoost(SliderGpuDynamicBoost.Value),
            SnapPlatformPowerOffset(SliderPlatformPowerOffset.Value));

        private static int SnapGpuDelta(double watts) =>
            (int)Math.Round(Math.Clamp(watts, 0, NitroController.Core.Hardware.DriverFactoryCalibration.MaxGpuDeltaWatts) / 5, MidpointRounding.AwayFromZero) * 5;

        private static int SnapGpuDynamicBoost(double watts) =>
            (int)Math.Round(Math.Clamp(watts, 0, NitroController.Core.Hardware.DriverFactoryCalibration.MaxGpuDynamicBoostWatts) / 5, MidpointRounding.AwayFromZero) * 5;

        private static int SnapPlatformPowerOffset(double watts) =>
            (int)Math.Round(Math.Clamp(watts, 0, 100) / 5, MidpointRounding.AwayFromZero) * 5;

        private void GpuOffsets_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm || !vm.IsHardwareTuningEnabled) return;
            if (ReferenceEquals(sender, SliderGpuDelta)) Draft.GpuDeltaWatts = SnapGpuDelta(SliderGpuDelta.Value);
            if (ReferenceEquals(sender, SliderGpuDynamicBoost)) Draft.GpuDynamicBoostWatts = SnapGpuDynamicBoost(SliderGpuDynamicBoost.Value);
            if (ReferenceEquals(sender, SliderPlatformPowerOffset)) Draft.PlatformPowerOffsetWatts = SnapPlatformPowerOffset(SliderPlatformPowerOffset.Value);
            UpdateGpuDraftLabels();
            if (Draft.GpuDeltaWatts.HasValue && Draft.GpuDynamicBoostWatts.HasValue && Draft.PlatformPowerOffsetWatts.HasValue)
                StoreGpuWatts(ReadGpuWatts());
        }

        private void StoreGpuWatts(int? watts)
        {
            if (DataContext is not MainViewModel vm) return;
            vm.StoreGpuOffsets(_selectedModeIndex, ReadGpuOffsets());
            switch (_selectedModeIndex)
            {
                case 0: vm.CustomEcoGpuWatts = watts ?? 0; break;
                case 1: vm.CustomQuietGpuWatts = watts ?? 0; break;
                case 2: vm.CustomBalancedGpuWatts = watts ?? 0; break;
                case 3: vm.CustomPerfGpuWatts = watts ?? 0; break;
                case 4: vm.CustomTurboGpuWatts = watts ?? 0; break;
            }
            vm.GpuPowerTargetWatts = watts ?? 0;
        }

        private void RowGpuPower_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm || !vm.IsHardwareTuningEnabled) return;
            int? gpuW = ReadGpuWatts();
            if (RowGpuPower != null) RowGpuPower.Value = gpuW ?? double.NaN;
            StoreGpuWatts(gpuW);
        }

        private void SliderTau_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (SliderTau == null || LabelTau == null) return;
            int val = ReadTauSeconds();
            LabelTau.Text = FormatTau(val);

            if (!_isUpdatingUi && DataContext is MainViewModel vm && vm.IsHardwareTuningEnabled)
            {
                Draft.TauSeconds = val;
                vm.SetTauForModeIndex(_selectedModeIndex, val);
            }
        }

        private async void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            if (!vm.IsHardwareTuningEnabled || vm.IsBusy)
            {
                SetVerificationText(
                    vm.IsBusy
                        ? Services.LocalizationService.Translate("Tuning is busy. Try again in a moment.")
                        : Services.LocalizationService.Translate("Turn on Hardware Tuning first."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }

            string modeName = Services.LocalizationService.Translate(GetSelectedModeName());
            var confirmation = new CustomModalDialog
            {
                Owner = this,
                Title = "Nitro-Controller \u2022 Reset Mode",
                HeaderSubtitle = " \u2022 Reset Mode",
                Message = Services.LocalizationService.Format("Reset {0} to factory power settings and apply them now?", modeName),
                ConfirmText = "Reset & Apply",
                CancelText = "Cancel",
                ShowCancelButton = true
            };
            if (confirmation.ShowDialog() != true)
                return;

            _isUpdatingUi = true;
            vm.ResetModeToCapturedFactoryDefaults(_selectedModeIndex);
            vm.SetWindowsPowerModeOverrideIndexForModeIndex(_selectedModeIndex, 0);
            _ = vm.SetPowerPlanForModeAsync(ModeIndexToByte(_selectedModeIndex), null);
            _drafts[_selectedModeIndex] = vm.FactoryTuningMode(_selectedModeIndex) ?? new();
            Draft.WindowsPowerModeOverride = null;
            Draft.ApplyCpuLimits = false;
            Draft.ApplyGpuLimits = false;
            Draft.ApplyGpuClockOffsets = false;
            Draft.ApplyGpuClockLock = false;
            Draft.GpuClockLockWatts = null;
            Draft.GpuFrequencyCeilingMhz = null;
            Draft.GpuThermalTargetCelsius = null;
            Draft.GpuCoreClockOffsetMhz = 0;
            Draft.GpuMemoryClockOffsetMhz = 0;
            vm.IsProchotOffsetEnabled = false;
            _isUpdatingUi = false;
            LoadModeData();

            // Write factory CPU/GPU/PROCHOT once, then persist with every apply switch off.
            SetVerificationText(string.Empty);
            var (pl1, pl2, tau) = StoreEditorSettings(vm, updateActiveValues: true);
            byte mode = ModeIndexToByte(_selectedModeIndex);
            bool applyProchot = !vm.IsProchotOffsetLocked && vm.ProchotOffsetCelsius is not null;
            BtnApply.IsEnabled = BtnSave.IsEnabled = BtnReset.IsEnabled = false;
            ComboModeSelect.IsEnabled = TuningScroll.IsEnabled = false;
            try
            {
                bool verified = await vm.ApplyTuningProfileAsync(mode, pl1, pl2, tau,
                    ReadGpuOffsets(), persist: true, vm.ProchotOffsetCelsius, applyProchot,
                    applyCpuLimits: true, applyGpuLimits: vm.IsGpuProfileTuningAvailable,
                    persistApplySwitches: false, restoreMsrToStaticFloor: true,
                    gpuCoreClock: 0, gpuMemoryClock: 0, applyGpuClocks: false,
                    gpuClockLockWatts: null, gpuFrequencyCeilingMhz: null, applyGpuClockLock: false);
                Draft.ApplyCpuLimits = false;
                Draft.ApplyGpuLimits = false;
                Draft.ApplyGpuClockOffsets = false;
                Draft.ApplyGpuClockLock = false;
                Draft.GpuClockLockWatts = null;
                Draft.GpuFrequencyCeilingMhz = null;
                Draft.GpuCoreClockOffsetMhz = 0;
                Draft.GpuMemoryClockOffsetMhz = 0;
                vm.IsProchotOffsetEnabled = false;
                if (verified) _drafts.MarkSaved(_selectedModeIndex);
                LoadModeData();
                string message = verified
                    ? Services.LocalizationService.Translate(vm.AppliedNote)
                    : (string.IsNullOrWhiteSpace(vm.DiagnosticMessage)
                        ? Services.LocalizationService.Translate("Could not apply.")
                        : Services.LocalizationService.Translate(vm.DiagnosticMessage));
                SetVerificationText(message, verified
                    ? TryFindResource("SuccessTextBrush") as Brush ?? Brushes.LightGreen
                    : TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                _verificationTimer.Stop();
                if (IsLoaded) _verificationTimer.Start();
            }
            finally
            {
                UpdateActionButtonsEnabled();
                ComboModeSelect.IsEnabled = TuningScroll.IsEnabled = true;
            }
        }

        private async void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            await ApplySelectedModeAsync();
        }

        private async System.Threading.Tasks.Task ApplySelectedModeAsync(bool persist = false)
        {
            if (DataContext is not MainViewModel vm) return;
            if (!vm.IsHardwareTuningEnabled || vm.IsBusy)
            {
                SetVerificationText(
                    vm.IsBusy
                        ? Services.LocalizationService.Translate("Tuning is busy. Try again in a moment.")
                        : Services.LocalizationService.Translate("Turn on Hardware Tuning first."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            SetVerificationText(string.Empty);
            RowPl1.CommitText(notify: false); RowPl2.CommitText(notify: false);
            RowProchotOffset_LostFocus(RowProchotOffset, new RoutedEventArgs());
            bool applyProchot = SwitchProchotOffset?.IsChecked == true;
            vm.IsProchotOffsetEnabled = applyProchot;
            Draft.ApplyCpuLimits = SwitchApplyCpuLimits?.IsChecked == true;
            bool gpuOk = vm.IsGpuProfileTuningAvailable;
            bool fallbackOk = vm.IsGpuClockLockFallbackAvailable;
            Draft.ApplyGpuLimits = gpuOk && SwitchApplyGpuLimits?.IsChecked == true;
            Draft.ApplyGpuClockLock = fallbackOk && SwitchApplyGpuLimits?.IsChecked == true;
            Draft.ApplyGpuClockOffsets = vm.IsGpuClockTuningAvailable && SwitchApplyGpuClocks?.IsChecked == true;
            Draft.CpuPl1Watts = double.IsFinite(RowPl1.Value) ? (int)RowPl1.Value : null;
            Draft.CpuPl2Watts = double.IsFinite(RowPl2.Value) ? (int)RowPl2.Value : null;
            Draft.TauSeconds = ReadTauSeconds();
            Draft.GpuDeltaWatts = SnapGpuDelta(SliderGpuDelta.Value);
            Draft.GpuDynamicBoostWatts = SnapGpuDynamicBoost(SliderGpuDynamicBoost.Value);
            Draft.PlatformPowerOffsetWatts = SnapPlatformPowerOffset(SliderPlatformPowerOffset.Value);
            if (fallbackOk && SliderGpuClockLockPower != null)
            {
                int watts = (int)Math.Round(SliderGpuClockLockPower.Value / 5.0) * 5;
                Draft.GpuClockLockWatts = watts;
                Draft.GpuFrequencyCeilingMhz = NitroController.Gpu.GpuFrequencyCeilingConverter.WattsToFrequencyCeilingMhz(watts);
            }
            Draft.GpuCoreClockOffsetMhz = SnapGpuCoreClock(SliderGpuCoreClock.Value);
            Draft.GpuMemoryClockOffsetMhz = SnapGpuMemoryClock(SliderGpuMemoryClock.Value);
            bool applyGpuThermalTarget = vm.IsGpuThermalTargetSupported && SwitchApplyGpuThermalTarget?.IsChecked == true;
            Draft.GpuThermalTargetCelsius = applyGpuThermalTarget && SliderGpuThermalTarget != null
                ? (int)Math.Round(SliderGpuThermalTarget.Value)
                : null;
            if (applyProchot && vm.ProchotOffsetCelsius is null)
            {
                SetVerificationText(Services.LocalizationService.Translate("Enter a PROCHOT offset, or turn its switch off."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            bool syncAll = SyncAllModesRow?.IsChecked == true;
            if (!Draft.ApplyCpuLimits && !Draft.ApplyGpuLimits && !Draft.ApplyGpuClockOffsets && !Draft.ApplyGpuClockLock && !applyProchot && !applyGpuThermalTarget)
            {
                StoreCpuBoost(vm);
                byte boostMode = ModeIndexToByte(_selectedModeIndex);
                // Before saving: the saved switches say what is still active in the hardware.
                bool released = await vm.ReleaseTuningAsync(boostMode);
                if (syncAll)
                {
                    Draft.ApplyCpuLimits = false;
                    Draft.ApplyGpuLimits = false;
                    Draft.ApplyGpuClockOffsets = false;
                    Draft.ApplyGpuClockLock = false;
                    SyncDraftToAllModes(vm, persist);
                    if (persist)
                        NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.Tuning.ApplyProchotOffset = false);
                }
                else if (persist)
                {
                    NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg =>
                    {
                        cfg.General.SyncAllTuningModes = false;
                        cfg.Tuning.ApplyProchotOffset = false;
                        var p = boostMode switch
                        {
                            0 => cfg.Tuning.Quiet,
                            1 => cfg.Tuning.Balanced,
                            4 => cfg.Tuning.Performance,
                            5 => cfg.Tuning.Turbo,
                            6 => cfg.Tuning.Eco,
                            _ => cfg.Tuning.Balanced
                        };
                        p.CpuBoostMode = Draft.CpuBoostMode;
                        p.CpuBoost = Draft.CpuBoost;
                        p.ApplyCpuLimits = false;
                        p.ApplyGpuLimits = false;
                        p.ApplyGpuClockOffsets = false;
                        p.ApplyGpuClockLock = false;
                        p.GpuThermalTargetCelsius = null;
                    });
                    _drafts.MarkSaved(_selectedModeIndex);
                }
                bool boostOk = (vm.ActivePowerMode != boostMode || await vm.ApplyCpuBoostForModeAsync(boostMode)) && released;
                SetVerificationText(
                    boostOk
                        ? Services.LocalizationService.Translate(vm.AppliedNote)
                        : Services.LocalizationService.Translate("Could not apply."),
                    boostOk
                        ? TryFindResource("SuccessTextBrush") as Brush ?? Brushes.LightGreen
                        : TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                _verificationTimer.Stop();
                if (IsLoaded) _verificationTimer.Start();
                return;
            }
            if (Draft.ApplyCpuLimits && !Draft.HasCpuLimitValues)
            {
                SetVerificationText(Services.LocalizationService.Translate("Set CPU limits and time limit before applying."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            if (Draft.ApplyGpuLimits && !Draft.HasGpuLimitValues)
            {
                SetVerificationText(Services.LocalizationService.Translate("Set GPU offsets before applying."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            if (Draft.ApplyGpuClockLock && !Draft.HasGpuClockLockValues)
            {
                SetVerificationText(Services.LocalizationService.Translate("Set GPU clock lock before applying."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            if (Draft.ApplyGpuClockOffsets && !Draft.HasGpuClockValues)
            {
                SetVerificationText(Services.LocalizationService.Translate("Set GPU clock offsets before applying."),
                    TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);
                return;
            }
            var (pl1, pl2, tau) = StoreEditorSettings(vm, updateActiveValues: true);
            byte mode = ModeIndexToByte(_selectedModeIndex);
            BtnApply.IsEnabled = BtnSave.IsEnabled = BtnReset.IsEnabled = false;
            ComboModeSelect.IsEnabled = TuningScroll.IsEnabled = false;
            try
            {
                bool verified = await vm.ApplyTuningProfileAsync(mode, pl1, pl2, tau,
                    ReadGpuOffsets(), persist, vm.ProchotOffsetCelsius, applyProchot,
                    Draft.ApplyCpuLimits, Draft.ApplyGpuLimits,
                    gpuCoreClock: Draft.GpuCoreClockOffsetMhz,
                    gpuMemoryClock: Draft.GpuMemoryClockOffsetMhz,
                    applyGpuClocks: Draft.ApplyGpuClockOffsets,
                    gpuClockLockWatts: Draft.GpuClockLockWatts,
                    gpuFrequencyCeilingMhz: Draft.GpuFrequencyCeilingMhz,
                    applyGpuClockLock: Draft.ApplyGpuClockLock,
                    gpuThermalTargetCelsius: Draft.GpuThermalTargetCelsius,
                    applyGpuThermalTarget: applyGpuThermalTarget);
                if (verified && syncAll)
                {
                    SyncDraftToAllModes(vm, persist);
                }
                else if (persist)
                {
                    NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.General.SyncAllTuningModes = syncAll);
                    if (verified) _drafts.MarkSaved(_selectedModeIndex);
                }

                string message = verified
                    ? Services.LocalizationService.Translate(vm.AppliedNote)
                    : (string.IsNullOrWhiteSpace(vm.DiagnosticMessage)
                        ? Services.LocalizationService.Translate("Could not apply.")
                        : Services.LocalizationService.Translate(vm.DiagnosticMessage));
                SetVerificationText(message, verified
                    ? TryFindResource("SuccessTextBrush") as Brush ?? Brushes.LightGreen
                    : TryFindResource("WarningTextBrush") as Brush ?? Brushes.OrangeRed);

                _verificationTimer.Stop();
                if (IsLoaded) _verificationTimer.Start();
            }
            finally
            {
                UpdateActionButtonsEnabled();
                ComboModeSelect.IsEnabled = TuningScroll.IsEnabled = true;
            }
        }

        private void SyncDraftToAllModes(MainViewModel vm, bool persist)
        {
            var source = Draft;
            for (int i = 0; i < 5; i++)
            {
                if (!_drafts.TryGetValue(i, out var target))
                {
                    target = new NitroController.Core.Configuration.ModeTuningConfig();
                    _drafts[i] = target;
                }
                if (i != _selectedModeIndex)
                    target.CopyFrom(source);

                if (source.TauSeconds.HasValue) vm.SetTauForModeIndex(i, source.TauSeconds.Value);
                if (source.CpuBoostMode.HasValue) vm.SetCpuBoostForModeIndex(i, source.CpuBoostMode.Value);
            }

            if (persist)
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.General.SyncAllTuningModes = true;
                    foreach (var profile in new[] { cfg.Tuning.Eco, cfg.Tuning.Quiet, cfg.Tuning.Balanced, cfg.Tuning.Performance, cfg.Tuning.Turbo })
                    {
                        profile.CopyFrom(source);
                    }
                });
                _drafts.MarkAllSaved();
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            await ApplySelectedModeAsync(persist: true);
        }
        private (int Pl1, int Pl2, int Tau) StoreEditorSettings(MainViewModel vm, bool updateActiveValues)
        {
            var (pl1, pl2) = ReadClampedLimits(preferPl2: false);
            int tau = ReadTauSeconds();
            WriteClampedLimitsToEditor(pl1, pl2);
            StoreModeLimits(pl1, pl2);
            vm.SetTauForModeIndex(_selectedModeIndex, tau);
            StoreCpuBoost(vm);
            Draft.CpuBoostMode = vm.CpuBoostForModeIndex(_selectedModeIndex);
            Draft.CpuBoost = Draft.CpuBoostMode > 0;
            int? gpuWatts = ReadGpuWatts();
            RowGpuPower.Value = gpuWatts ?? double.NaN;
            StoreGpuWatts(gpuWatts);
            if (!vm.IsGpuProfileTuningAvailable && SliderGpuClockLockPower != null)
            {
                int watts = (int)Math.Round(SliderGpuClockLockPower.Value / 5.0) * 5;
                Draft.GpuClockLockWatts = watts;
                Draft.GpuFrequencyCeilingMhz = NitroController.Gpu.GpuFrequencyCeilingConverter.WattsToFrequencyCeilingMhz(watts);
            }
            if (updateActiveValues)
            {
                vm.Pl1Watts = pl1;
                vm.Pl2Watts = pl2;
            }
            return (pl1, pl2, tau);
        }

        private void StoreCpuBoost(MainViewModel vm)
        {
            int boost = Math.Clamp(DropdownCpuBoost?.SelectedIndex ?? 1, 0, 6);
            vm.SetCpuBoostForModeIndex(_selectedModeIndex, boost);
            Draft.CpuBoostMode = boost;
            Draft.CpuBoost = boost > 0;
        }

        private void CpuBoostDropdown_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm)
                return;
            int boost = Math.Clamp(DropdownCpuBoost.SelectedIndex, 0, 6);
            vm.SetCpuBoostForModeIndex(_selectedModeIndex, boost);
            Draft.CpuBoostMode = boost;
            Draft.CpuBoost = boost > 0;
        }

        private void WindowsPowerModeDropdown_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi || DataContext is not MainViewModel vm)
                return;
            int idx = Math.Clamp(DropdownWindowsPowerMode.SelectedIndex, 0, 3);
            vm.SetWindowsPowerModeOverrideIndexForModeIndex(_selectedModeIndex, idx);
            Draft.WindowsPowerModeOverride = idx is >= 1 and <= 3 ? idx - 1 : null;
        }

        private IReadOnlyList<NitroController.Mode.WindowsPowerPlan> _powerPlans = [];

        private void RefreshPowerPlans()
        {
            bool wasUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                _powerPlans = NitroController.Mode.WindowsPowerPlans.List();
                Guid? active = NitroController.Mode.WindowsPowerPlans.Active();
                Guid? chosen = MainViewModel.PowerPlanForMode(ModeIndexToByte(_selectedModeIndex));
                var names = MainViewModel.PowerPlanChoices(_powerPlans, active);
                if (!DropdownPowerPlan.Items.Cast<string>().SequenceEqual(names))
                {
                    DropdownPowerPlan.Items.Clear();
                    foreach (string name in names) DropdownPowerPlan.Items.Add(name);
                }
                // A plan that was deleted in Windows is no longer selected, which matches what happens.
                int index = _powerPlans.ToList().FindIndex(p => p.Id == chosen);
                DropdownPowerPlan.SelectedIndex = index + 1;
                var used = _powerPlans.FirstOrDefault(p => p.Id == (index >= 0 ? chosen : active));
                DropdownWindowsPowerMode.IsEnabled = used?.HasPowerMode != false;
                PowerModeNote.Visibility = used?.HasPowerMode == false ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _isUpdatingUi = wasUpdating; }
        }

        private async void PowerPlanDropdown_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            int index = DropdownPowerPlan.SelectedIndex;
            if (_isUpdatingUi || DataContext is not MainViewModel vm || index < 0 || index > _powerPlans.Count) return;
            await vm.SetPowerPlanForModeAsync(ModeIndexToByte(_selectedModeIndex), index == 0 ? null : _powerPlans[index - 1].Id);
            RefreshPowerPlans();
        }

        private static byte ModeIndexToByte(int modeIndex) => modeIndex switch
        {
            0 => 0x06,
            1 => 0x00,
            3 => 0x04,
            4 => 0x05,
            _ => 0x01
        };
    }
}
