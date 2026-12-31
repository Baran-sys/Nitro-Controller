using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NitroController.Frontend.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly Services.SettingsFilter _filter;

        public SettingsWindow()
        {
            InitializeComponent();
            _filter = new Services.SettingsFilter(SettingsGroups);
            Controls.AdvancedSettings.Current.Show = Core.Configuration.ConfigurationService.Instance.GetCurrent().General.ShowAdvancedSettings;
            // Two-way, because the hint in another open window can switch it on as well.
            ShowAdvancedRow.SetBinding(Controls.SettingSwitchRow.IsCheckedProperty, new System.Windows.Data.Binding(nameof(Controls.AdvancedSettings.Show))
            {
                Source = Controls.AdvancedSettings.Current, Mode = System.Windows.Data.BindingMode.TwoWay
            });
            ShowAdvancedRow.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler(ShowAdvanced_Changed));
            ShowAdvancedRow.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler(ShowAdvanced_Changed));
            ApplyFilter();
            Loaded += async (_, _) =>
            {
                if (DataContext is ViewModels.MainViewModel vm)
                {
                    await vm.RefreshStartupPreferenceAsync();
                    _ = vm.RefreshDtsStateAsync();
                }
            };
            UpdateUsbChargingLabel();
            LanguageSelector.SelectedIndex = Services.LocalizationService.LanguageIndex;
            LimitHeight(SystemParameters.WorkArea.Height);
            Services.WindowPlacement.TrackWorkAreaHeight(this, LimitHeight);
        }

        private void LimitHeight(double workAreaHeight)
        {
            MaxHeight = Math.Max(336, workAreaHeight - 40);
            SettingsScroll.MaxHeight = MaxHeight - 96;
        }

        private void ApplyFilter()
        {
            bool searching = SearchBox.Text.Trim().Length > 0;
            bool any = _filter.Apply(SearchBox.Text, ShowAdvancedRow.IsChecked == true);
            SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowAdvancedRow.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            NoSearchResults.Visibility = searching && !any ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
            SettingsScroll.ScrollToTop();
        }

        internal bool IsSearching => SearchBox.Text.Length > 0;

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            // The first Escape clears the search, the next one closes the window as usual.
            if (e.Key == Key.Escape && IsSearching)
            {
                SearchBox.Clear();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                e.Handled = true;
            }
            base.OnPreviewKeyDown(e);
        }

        private void ShowAdvanced_Changed(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
        }

        private void UsbCharging_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            UpdateUsbChargingLabel();
        }

        private void UpdateUsbChargingLabel()
        {
            UsbChargingSlider.ValueText = UsbChargingSlider.Value == 0
                ? Services.LocalizationService.Translate("Disabled") : $"{UsbChargingSlider.Value:0}%";
        }

        private async void UsbCharging_MouseReleased(object sender, MouseButtonEventArgs e) => await CommitUsbChargingAsync();
        private async void UsbCharging_MouseCaptureLost(object sender, MouseEventArgs e) => await CommitUsbChargingAsync();
        private async void UsbCharging_KeyReleased(object sender, KeyEventArgs e) => await CommitUsbChargingAsync();

        private async System.Threading.Tasks.Task CommitUsbChargingAsync()
        {
            if (DataContext is ViewModels.MainViewModel vm)
                await vm.SetUsbChargingAsync((int)UsbChargingSlider.Value);
        }

        private void OpenBatteryHistory_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new BatteryHealthHistoryWindow { Owner = this };
            dialog.ShowDialog();
        }

        private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LanguageSelector.SelectedItem is ComboBoxItem item && item.Tag is string language)
            {
                Services.LocalizationService.SetLanguage(language);
                ApplyFilter();
                UpdateUsbChargingLabel();
            }
        }

        private void BtnOpenLightingModeSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new LightingSettingsWindow
            {
                Owner = this,
                DataContext = DataContext
            };
            dialog.ShowDialog();
        }

        private void BtnOpenHardwareDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            var dialog = new DiagnosticsWindow(vm.HardwareService)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void BtnOpenAutomationRules_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            new AutomationWindow { Owner = this, DataContext = vm.CreateAutomationRules() }.ShowDialog();
        }

        private async void BtnExportDiagnosticBundle_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ViewModels.MainViewModel vm) return;
            await vm.ExportDiagnosticBundleAsync();
        }

    }
}
