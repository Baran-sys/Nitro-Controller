using System.Diagnostics;
using System.Dynamic;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NitroController.Core.Diagnostics;
using NitroController.Core.Services;
using NitroController.Frontend.Controls;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Frontend.Views;

namespace NitroController.Tests;

/// <summary>Basic/advanced settings, settings search, and picking a ready-made fan curve.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SimpleSettingsTests
{
    [TestMethod]
    [DataRow("PİL", "pil")]
    [DataRow("Işık", "isik")]
    [DataRow("Éclairage", "eclairage")]
    public void Search_IgnoresCaseAndAccents(string text, string query) =>
        Assert.AreEqual(query, SettingsFilter.Fold(text));

    [TestMethod]
    public void SettingsWindow_HidesAdvancedSettings_ButSearchFindsThem() =>
        RunIsolated(nameof(SettingsWindow_HidesAdvancedSettings_ButSearchFindsThem), () =>
        {
            LocalizationService.SetLanguage("tr-TR", persist: false);
            var window = new SettingsWindow { DataContext = SupportedLaptop(), Left = -3000, Top = -3000, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                var search = (TextBox)window.FindName("SearchBox");
                var advanced = (SettingSwitchRow)window.FindName("ShowAdvancedRow");

                // Found although its group was never opened, so the row has not checked for support yet.
                Search("overdrive");
                CollectionAssert.AreEqual(new[] { "LCD Overdrive" }, Shown(window));
                Search("dts");
                CollectionAssert.AreEqual(new[] { LocalizationService.Translate("DTS Audio Preset") }, Shown(window), "The unsupported 'enable' row must stay hidden.");
                Search("");
                Assert.HasCount(5, ((Panel)window.FindName("SettingsGroups")).Children.OfType<Expander>().Where(g => g.Visibility == Visibility.Visible));

                string[] basic = Shown(window);
                CollectionAssert.Contains(basic, LocalizationService.Translate("Battery Limit"));
                CollectionAssert.DoesNotContain(basic, LocalizationService.Translate("Adaptive Idle Polling"));
                Snapshot(window, "settings-basic");

                Search("tanilama");
                CollectionAssert.IsSubsetOf(new[] { LocalizationService.Translate("Fan Diagnostic Log"), LocalizationService.Translate("Hardware Diagnostics") }, Shown(window));
                Snapshot(window, "settings-search");
                Search("battery limit"); // English names still work.
                CollectionAssert.Contains(Shown(window), LocalizationService.Translate("Battery Limit"));
                Search("zzzz");
                Assert.IsEmpty(Shown(window));
                Assert.AreEqual(Visibility.Visible, ((TextBlock)window.FindName("NoSearchResults")).Visibility);

                Search("");
                Assert.AreEqual(string.Join("\n", basic), string.Join("\n", Shown(window)), "Clearing the search must bring back the same list.");
                Assert.IsFalse(((Expander)window.FindName("AdvancedDiagnosticsExpander")).IsExpanded);

                advanced.IsChecked = true;
                window.UpdateLayout();
                string[] all = Shown(window);
                Assert.IsGreaterThan(basic.Length + 15, all.Length);
                CollectionAssert.AllItemsAreUnique(all);
                Snapshot(window, "settings-advanced");

                void Search(string text) { search.Text = text; window.UpdateLayout(); }
            }
            finally { window.Close(); }
        });

    [TestMethod]
    public void FanPreset_WaitsForApply_AndGoesAwayWhenSwitchingToAuto() =>
        RunIsolated(nameof(FanPreset_WaitsForApply_AndGoesAwayWhenSwitchingToAuto), () =>
        {
            LocalizationService.SetLanguage("tr-TR", persist: false);
            var window = new FanCurveWindow { Left = -3000, Top = -3000, ShowInTaskbar = false };
            try
            {
                window.LoadProfile();
                window.Show();
                window.UpdateLayout();
                var custom = (RadioButton)window.FindName("CustomOption");
                var auto = (RadioButton)window.FindName("AutoOption");
                var cool = (RadioButton)window.FindName("PresetCool");
                var curve = (WpfFanCurveControl)window.FindName("Curve");
                string saved = File.Exists(NitroController.Core.Configuration.ConfigurationService.Instance.ConfigPath)
                    ? File.ReadAllText(NitroController.Core.Configuration.ConfigurationService.Instance.ConfigPath) : "";
                int[] own = [.. curve.Temperatures];
                Assert.IsTrue(auto.IsChecked);
                Assert.IsFalse(((IUnsavedEdits)window).HasUnsavedEdits);

                cool.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
                Assert.IsTrue(custom.IsChecked == true && cool.IsChecked == true);
                CollectionAssert.AreEqual(new[] { 40, 50, 60, 70, 78, 85 }, curve.Temperatures.ToArray());
                string after = File.Exists(NitroController.Core.Configuration.ConfigurationService.Instance.ConfigPath)
                    ? File.ReadAllText(NitroController.Core.Configuration.ConfigurationService.Instance.ConfigPath) : "";
                Assert.AreEqual(saved, after, "Picking a preset must not save anything.");
                Assert.IsTrue(((IUnsavedEdits)window).HasUnsavedEdits, "A hidden window with an unapplied preset must not be closed.");
                Snapshot(window, "fan-preset");

                auto.IsChecked = true;
                CollectionAssert.AreEqual(own, curve.Temperatures.ToArray(), "The user's own curve must come back.");
                Assert.IsFalse(cool.IsChecked);

                custom.IsChecked = true;
                curve.SelectedIndex = 1;
                curve.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window)!, 0, System.Windows.Input.Key.Delete) { RoutedEvent = UIElement.KeyDownEvent });
                CollectionAssert.AreEqual(own.Where((_, i) => i != 1).ToArray(), curve.Temperatures.ToArray(), "Delete removes the selected point.");
                Assert.AreEqual(-1, curve.SelectedIndex);
            }
            finally { window.Close(); }
        });

    [TestMethod]
    public void FanWindow_ShowsTheLastReadingsAsSoonAsItOpens() => RunIsolated(nameof(FanWindow_ShowsTheLastReadingsAsSoonAsItOpens), () =>
    {
        TelemetryCoordinator.Reset();
        long now = Stopwatch.Frequency;
        TelemetryCoordinator.ConfigureMetricSampler((_, _) => TelemetrySnapshot.Empty with
            { TimestampTicks = now, IsValid = true, CpuTemp = 65, GpuTemp = 50, CpuRpm = 3000, GpuRpm = 2100 }, () => now);
        TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, true);
        TelemetryCoordinator.Poll();
        var window = new FanCurveWindow { Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            Assert.AreEqual("65°C", ((TextBlock)window.FindName("CpuTemperatureReading")).Text);
            Assert.AreEqual("2100 RPM", ((TextBlock)window.FindName("GpuFanReading")).Text);
        }
        finally { window.Close(); TelemetryCoordinator.Reset(); }
    });

    private static ExpandoObject SupportedLaptop()
    {
        var laptop = new ExpandoObject();
        var values = (IDictionary<string, object?>)laptop;
        foreach (string name in new[] { "IsRgbControlSupported", "IsBatteryLimitEnabled", "IsBatteryCalibrationSupported", "IsUsbChargingSupported",
            "IsLcdOverdriveSupported", "IsDtsAvailable", "IsBootSoundSupported", "CanChangeRunOnStartup" }) values[name] = true;
        values["BatteryHealthSummary"] = "Pil sağlığı: %94";
        foreach (string name in new[] { "BatteryCalibrationStatusText", "UsbChargingStatus", "DtsStatusText" }) values[name] = "";
        return laptop;
    }

    [TestMethod]
    public void UnsupportedFeatures_StayListedButDimmed() => RunIsolated(nameof(UnsupportedFeatures_StayListedButDimmed), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        var laptop = SupportedLaptop();
        var values = (IDictionary<string, object?>)laptop;
        foreach (string name in new[] { "IsBatteryCalibrationSupported", "IsUsbChargingSupported", "CanChangeUsbCharging",
            "IsLcdOverdriveSupported", "IsDtsAvailable", "IsBootSoundSupported" }) values[name] = false;
        var window = new SettingsWindow { DataContext = laptop, Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            ((SettingSwitchRow)window.FindName("ShowAdvancedRow")).IsChecked = true;
            foreach (Expander group in ((Panel)window.FindName("SettingsGroups")).Children.OfType<Expander>()) group.IsExpanded = true;
            window.UpdateLayout();
            LocalizationService.LocalizeWindow(window);
            var rows = Rows<UserControl>((DependencyObject)window.Content).Where(r => r.IsVisible).ToList();
            foreach (string title in new[] { "Battery Calibration", "USB Power-Off Charging", "LCD Overdrive", "DTS Audio Preset", "Boot Sound" })
            {
                var row = rows.Single(r => r.GetType().GetProperty("Title")?.GetValue(r) as string == LocalizationService.Translate(title));
                Assert.IsFalse(row.IsEnabled, title);
                Assert.IsLessThan(1.0, row.Opacity, title);
                Assert.AreEqual(LocalizationService.Translate(FeatureSupport.DefaultReason), row.ToolTip, title);
            }
            Snapshot(window, "settings-unsupported");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void MainWindow_DimsModesTheLaptopDoesNotHave() => RunIsolated(nameof(MainWindow_DimsModesTheLaptopDoesNotHave), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        var window = new NitroController.Frontend.MainWindow(new NoDdsLaptop()) { Left = -3000, Top = -3000 };
        var vm = (NitroController.Frontend.ViewModels.MainViewModel)window.DataContext;
        vm.SystemModelProvider = () => "Nitro AN515-58";
        try
        {
            window.Show();
            window.UpdateLayout();
            LocalizationService.LocalizeWindow(window);
            var buttons = Rows<Button>((DependencyObject)window.Content).ToList();
            Button Tile(string command, object? parameter) => buttons.Single(b => Equals(b.CommandParameter, parameter)
                && b.Command == vm.GetType().GetProperty(command)!.GetValue(vm));
            Button hybrid = Tile("SetGpuMuxModeCommand", "0"), optimus = Tile("SetGpuMuxModeCommand", "2"), eco = Tile("SetModeCommand", "6");
            foreach (Button tile in new[] { hybrid, optimus, eco })
            {
                Assert.IsTrue(tile.IsVisible);
                Assert.IsFalse(tile.IsEnabled);
            }
            Assert.AreEqual(LocalizationService.Translate(vm.HybridGpuBlockedReason), hybrid.ToolTip);
            Assert.AreNotEqual(vm.HybridGpuBlockedReason, hybrid.ToolTip, "The reason must be translated.");
            foreach (Button tile in new[] { Tile("SetGpuMuxModeCommand", "1"), Tile("SetGpuMuxModeCommand", "igpu"), Tile("SetBiosDiscreteGpuCommand", null), Tile("SetModeCommand", "1") })
                Assert.IsTrue(tile.IsEnabled);
            Snapshot(window, "main-no-dds");
        }
        finally
        {
            // Close alone hides it in the tray, and its window events would outlive this thread.
            typeof(NitroController.Frontend.MainWindow).GetField("_isExplicitExit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
            window.Close();
        }
    });

    [TestMethod]
    public void TuningWindow_DimsWhatTheLaptopDoesNotHave() => RunIsolated(nameof(TuningWindow_DimsWhatTheLaptopDoesNotHave), () =>
        AssertDimmed(vm => new ModeSettingsWindow { DataContext = vm }, "tuning-unsupported", window =>
        {
            var modes = (ComboBox)window.FindName("ComboModeSelect");
            var eco = (ComboBoxItem)modes.Items[0]!;
            Assert.IsTrue(eco.Visibility == Visibility.Visible && !eco.IsEnabled);
            Assert.IsTrue(((ComboBoxItem)modes.Items[1]!).IsEnabled);
            Assert.IsLessThan(1.0, ((UIElement)window.FindName("GpuThermalTargetSection")).Opacity);
            return (FrameworkElement)window.FindName("SwitchApplyGpuThermalTarget");
        }));

    [TestMethod]
    public void FanWindow_DimsWhatTheLaptopDoesNotHave() => RunIsolated(nameof(FanWindow_DimsWhatTheLaptopDoesNotHave), () =>
        AssertDimmed(vm => new FanCurveWindow { DataContext = vm }, "fan-unsupported",
            window => (FrameworkElement)window.FindName("UseDirectEcFanControlRow")));

    [TestMethod]
    public void LightingWindow_DimsOnlyTheLogoTab() => RunIsolated(nameof(LightingWindow_DimsOnlyTheLogoTab), () =>
        AssertDimmed(vm => new KeyboardWindow { DataContext = vm }, "keyboard-no-logo", window =>
        {
            var tabs = (LabeledTabSwitcher)window.FindName("TabLightingTarget");
            Assert.IsTrue(((FrameworkElement)tabs.Template.FindName("PART_LeftRadio", tabs)).IsEnabled);
            Assert.AreEqual(0, tabs.SelectedIndex);
            return (FrameworkElement)tabs.Template.FindName("PART_RightRadio", tabs);
        }));

    private static void AssertDimmed(Func<NitroController.Frontend.ViewModels.MainViewModel, Window> create,
        string snapshot, Func<Window, FrameworkElement> find)
    {
        AdvancedSettings.Current.Show = true;
        NitroController.Gpu.GpuThermalTargetController.LimitsReader = () => null;
        Window window = create(new NitroController.Frontend.ViewModels.MainViewModel(new NoDdsLaptop()));
        window.Left = window.Top = -3000;
        window.ShowInTaskbar = false;
        try
        {
            window.Show();
            foreach (Expander folder in Rows<Expander>((DependencyObject)window.Content)) folder.IsExpanded = true;
            // Loaded handlers read the laptop's features, and the view model loads the saved language.
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            LocalizationService.SetLanguage("tr-TR", persist: false);
            window.UpdateLayout();
            LocalizationService.LocalizeWindow(window);
            ((NitroController.Frontend.ViewModels.MainViewModel)window.DataContext).RefreshLocalizedText();
            FrameworkElement element = find(window);
            Assert.IsTrue(element.IsVisible);
            Assert.IsFalse(element.IsEnabled);
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            string reason = FeatureSupport.GetReason(element) ?? FeatureSupport.DefaultReason;
            Assert.AreEqual(LocalizationService.Translate(reason), element.ToolTip);
            Assert.AreNotEqual(reason, element.ToolTip, "The reason must be translated.");
            Snapshot(window, snapshot);
        }
        finally { window.Close(); }
    }

    [TestMethod]
    public void TranslatedDropdowns_KeepTheirChoiceWhenTheLanguageChanges() => RunIsolated(nameof(TranslatedDropdowns_KeepTheirChoiceWhenTheLanguageChanges), () =>
    {
        AdvancedSettings.Current.Show = true;
        var vm = new NitroController.Frontend.ViewModels.MainViewModel(new MockHardwareService());
        LocalizationService.SetLanguage("en-US", persist: false);
        var settings = new SettingsWindow { DataContext = vm, Left = -3000, Top = -3000, ShowInTaskbar = false };
        var tuning = new ModeSettingsWindow { DataContext = vm, Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            settings.Show();
            tuning.Show();
            var cores = Rows<SettingDropdownRow>((DependencyObject)settings.Content).Single(row => row.ItemsSource is not null
                && row.ItemsSource.Cast<object>().Contains(UiText.CoresPreferEn));
            var speed = (SettingDropdownRow)tuning.FindName("DropdownCpuSpeedLimit");
            static bool Shown(SettingDropdownRow row) => Equals(((ComboBox)row.FindName("InnerComboBox")).SelectionBoxItem, row.ItemsSource.Cast<object>().First());
            foreach (string language in new[] { "tr-TR", "fr-FR" })
            {
                LocalizationService.SetLanguage(language, persist: false);
                LocalizationService.LocalizeWindow(settings);
                LocalizationService.LocalizeWindow(tuning);
                vm.RefreshLocalizedText();
                Assert.IsTrue(PumpUntil(() => Shown(cores) && Shown(speed)), "The choice was lost.");
                foreach (var row in new[] { cores, speed })
                    Assert.AreEqual(row.ItemsSource.Cast<object>().First(), ((ComboBox)row.FindName("InnerComboBox")).SelectionBoxItem, language);
                Snapshot(tuning, "speed-" + language);
                Assert.AreEqual(LocalizationService.Translate(UiText.CoresPreferEn), cores.ItemsSource.Cast<object>().ElementAt(1));
                Assert.AreEqual(LocalizationService.Translate(UiText.NoLimitEn), speed.ItemsSource.Cast<object>().First());
            }
        }
        finally { tuning.Close(); settings.Close(); }
    });

    [TestMethod]
    public void ToolWindows_OpenRightAfterEachOther_WithoutFreezing() => RunIsolated(nameof(ToolWindows_OpenRightAfterEachOther_WithoutFreezing), () =>
    {
        var window = new NitroController.Frontend.MainWindow(new MockHardwareService()) { Left = -3000, Top = -3000 };
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        T Open<T>() where T : Window
        {
            typeof(NitroController.Frontend.MainWindow).GetMethod("ShowToolWindow", Hidden)!.MakeGenericMethod(typeof(T)).Invoke(window, null);
            return Application.Current.Windows.OfType<T>().Single();
        }
        var clock = Stopwatch.StartNew();
        long last = 0, longest = 0;
        var beat = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
        beat.Tick += (_, _) => { longest = Math.Max(longest, clock.ElapsedMilliseconds - last); last = clock.ElapsedMilliseconds; };
        void Pump(int ms)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            end.Tick += (_, _) => { end.Stop(); frame.Continue = false; };
            end.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        try
        {
            window.Show();
            Pump(500);
            last = clock.ElapsedMilliseconds;
            beat.Start();
            foreach (int pause in new[] { 0, 50, 250, 600 })
            {
                var tuning = Open<ModeSettingsWindow>();
                Pump(400);
                tuning.Close();
                if (pause > 0) Pump(pause);
                var fans = Open<FanCurveWindow>();
                Pump(400);
                Assert.IsTrue(fans.IsVisible);
                fans.Close();
                Pump(pause + 20);
            }
            Console.WriteLine($"Longest freeze: {longest} ms");
            Assert.IsLessThan(5000, longest);
        }
        finally
        {
            typeof(NitroController.Frontend.MainWindow).GetField("_isExplicitExit", Hidden)!.SetValue(window, true);
            window.Close();
        }
    });

    private sealed class NoDdsLaptop : MockHardwareService, IHardwareService
    {
        bool IHardwareService.IsDdsAvailable => true;
        bool IHardwareService.IsDdsSupported() => false;
        NitroController.Gpu.DdsStatus? IHardwareService.GetDdsStatus() => null; // the driver answers with an error
        int? IHardwareService.GetGpuMuxMode() => 0;
        bool IHardwareService.IsCoverLightingAvailable => false;
        IReadOnlyList<byte> IHardwareService.GetSupportedPowerModes() => [0x00, 0x01, 0x04, 0x05];
    }

    private static IEnumerable<T> Rows<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T found) { yield return found; yield break; }
        foreach (object child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject next)
                foreach (T row in Rows<T>(next)) yield return row;
    }

    [TestMethod]
    public void FanWindow_DimsCoolBoostWhereItIsMissing() => RunIsolated(nameof(FanWindow_DimsCoolBoostWhereItIsMissing), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        dynamic model = new ExpandoObject();
        model.IsCoolBoostOn = false;
        model.CanUseCoolBoost = false;
        model.CoolBoostBlockedReason = null;
        var window = new FanCurveWindow { DataContext = model, Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            var row = (SettingSwitchRow)window.FindName("CoolBoostRow");
            Assert.IsTrue(row.IsVisible);
            Assert.IsFalse(row.IsEnabled);
            Assert.IsLessThan(1.0, row.Opacity);
            Assert.AreEqual(LocalizationService.Translate(FeatureSupport.DefaultReason), row.ToolTip);
            Snapshot(window, "coolboost-missing");

            model.CoolBoostBlockedReason = NitroController.Frontend.ViewModels.MainViewModel.CoolBoostReason(NitroController.Core.Hardware.CoolBoostSupport.Unconfirmed);
            StringAssert.StartsWith((string)row.ToolTip, "Acer bu modelde");

            model.CanUseCoolBoost = true;
            model.IsCoolBoostOn = true;
            Assert.IsTrue(row.IsEnabled);
            Assert.AreEqual(1.0, row.Opacity);
            Assert.IsTrue(row.IsChecked);
            StringAssert.StartsWith((string)row.ToolTip, "Acer'ın kendi ayarı");
            row.IsChecked = false;
            Assert.IsFalse((bool)model.IsCoolBoostOn);
            row.IsChecked = true;
            Snapshot(window, "coolboost");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void FanFolders_OpenWithoutChangingAnything_AndHideAdvancedSettings() => RunIsolated(nameof(FanFolders_OpenWithoutChangingAnything_AndHideAdvancedSettings), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        var saved = NitroController.Mode.FanCurveProfile.CreateDefault(1);
        saved.ControlMode = NitroController.Mode.FanControlMode.Custom;
        saved.RampUpSeconds = 7; saved.RampDownSeconds = 9; saved.HysteresisCelsius = 4;
        saved.UseEcAutoBelowMin = false; saved.AllowZeroRpmSilentIdle = false;
        saved.AcousticFanBalancing = true; saved.SafeQuietIdleBase = false;
        AdvancedSettings.Current.Show = false;
        var window = new FanCurveWindow { Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            var drafts = typeof(FanCurveWindow).GetField("_drafts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            ((Dictionary<byte, NitroController.Mode.FanCurveProfile>)drafts.GetValue(window)!)[1] = saved;
            window.LoadProfile();
            window.Show();
            window.UpdateLayout();
            LocalizationService.LocalizeWindow(window); // The app does this once, when the window loads.
            var ramp = (SettingSliderRow)window.FindName("RampUpRow");
            var idle = (SettingDropdownRow)window.FindName("IdleBehaviorRow");
            Expander[] folders = [.. new[] { "TimingFolder", "IdleFolder", "SafetyFolder", "CalibrationFolder" }.Select(n => (Expander)window.FindName(n))];
            var profile = typeof(FanCurveWindow).GetField("_profile", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            string State() => System.Text.Json.JsonSerializer.Serialize(profile.GetValue(window)) + "|" + ramp.Value + "|" + idle.SelectedIndex + "|"
                + ((SettingSliderRow)window.FindName("HardOverrideCpuRow")).Value;

            Assert.AreEqual(7, ramp.Value);
            Assert.AreEqual(2, idle.SelectedIndex);
            Assert.AreEqual(LocalizationService.Translate("Ramp Up"), ramp.Title, "Settings in closed folders are translated too.");
            string before = State();
            Snapshot(window, "fan-folders-closed");
            Assert.IsNotNull(LogicalTreeHelper.GetChildren((DependencyObject)((ScrollViewer)window.FindName("ContentScroll")).Content).OfType<AdvancedHint>().Single(h => h.IsVisible));

            Assert.IsTrue(folders.All(f => !f.IsExpanded));
            Assert.IsFalse(folders[2].IsVisible, "Safety limits are advanced.");
            foreach (var folder in folders) folder.IsExpanded = true;
            window.UpdateLayout();
            Assert.IsTrue(ramp.IsVisible && idle.IsVisible);
            Assert.IsFalse(((UIElement)window.FindName("HysteresisRow")).IsVisible);
            Assert.AreEqual(2, idle.ComboBox.SelectedIndex);
            Assert.AreEqual(before, State(), "Opening a folder must not change the profile.");
            Snapshot(window, "fan-folders-basic");

            AdvancedSettings.Current.Show = true; // An open window follows at once.
            window.UpdateLayout();
            Assert.IsTrue(folders[2].IsVisible && ((UIElement)window.FindName("HysteresisRow")).IsVisible);
            Assert.AreEqual(before, State(), "Showing advanced settings must not change the profile.");
            Snapshot(window, "fan-folders-advanced");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void OtherWindows_ListPowerTuningOnlyWithAdvancedSettings() => RunIsolated(nameof(OtherWindows_ListPowerTuningOnlyWithAdvancedSettings), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        var checks = new (Func<Window> Create, string Name, string[] Advanced, string[] Basic)[]
        {
            (() => new ModeSettingsWindow(), "tuning", ["RowPl1", "SliderGpuDelta", "SliderGpuCoreClock", "RowProchotOffset"], ["DropdownCpuBoost", "DropdownWindowsPowerMode"]),
            (() => new GamesWindow(), "games", ["GameCpuLimits", "GameGpuLimits"], ["GamesTitleBar"]),
            (() => new MetricsWindow(), "overlay", ["SliderTextOpacity", "SliderCornerRadius"], ["SliderOpacity", "SliderHudScale"])
        };
        foreach (var check in checks)
        {
            AdvancedSettings.Current.Show = false;
            var window = check.Create();
            window.Left = -3000; window.Top = -3000; window.ShowInTaskbar = false;
            try
            {
                window.Show();
                window.UpdateLayout();
                Assert.IsTrue(check.Basic.All(n => ((UIElement)window.FindName(n)).IsVisible), check.Name);
                Assert.IsFalse(check.Advanced.Any(n => ((UIElement)window.FindName(n)).IsVisible), check.Name);
                Snapshot(window, check.Name + "-basic");

                // The hint in the window itself shows them, and the choice is remembered.
                var hint = Hint(window);
                Assert.IsTrue(hint.IsVisible, check.Name);
                ((Button)hint.FindName("ShowButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
                Assert.IsFalse(hint.IsVisible, check.Name);
                Assert.IsTrue(NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.ShowAdvancedSettings);
                Assert.IsTrue(check.Advanced.All(n => ((UIElement)window.FindName(n)).IsVisible), check.Name);
                Snapshot(window, check.Name + "-advanced");
            }
            finally { window.Close(); }
        }

        // The switch in an open Settings window follows the hint in another window.
        AdvancedSettings.Current.Show = false;
        var settings = new SettingsWindow { DataContext = SupportedLaptop(), Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            settings.Show();
            var row = (SettingSwitchRow)settings.FindName("ShowAdvancedRow");
            Assert.IsFalse(row.IsChecked);
            int before = Shown(settings).Length;
            AdvancedSettings.Current.Show = true;
            Assert.IsTrue(row.IsChecked);
            Assert.IsGreaterThan(before + 15, Shown(settings).Length);
            row.IsChecked = false;
            Assert.IsFalse(AdvancedSettings.Current.Show);
        }
        finally { settings.Close(); }

        static AdvancedHint Hint(DependencyObject node) =>
            node as AdvancedHint ?? LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().Select(Hint).FirstOrDefault(h => h is not null)!;
    });

    [TestMethod]
    public void TuningWindow_ListsPowerPlansAddedLater() => RunIsolated(nameof(TuningWindow_ListsPowerPlansAddedLater), () =>
    {
        Guid own = Guid.NewGuid(), saver = Guid.NewGuid(), added = Guid.NewGuid(), active = own;
        List<NitroController.Mode.WindowsPowerPlan> plans = [new(own, "Oyun Canavari AC/DC", true), new(saver, "Güç Tasarrufu", false)];
        NitroController.Mode.WindowsPowerPlans.ListReader = () => plans.ToArray();
        NitroController.Mode.WindowsPowerPlans.ActiveReader = () => active;
        NitroController.Mode.WindowsPowerPlans.Activator = plan => { active = plan; return true; };
        ExternalMonitorDetector.ProcessNameProvider = () => [];
        var vm = new MainViewModel(new MockHardwareService()) { CpuBoostWriter = _ => true };
        LocalizationService.SetLanguage("tr-TR", persist: false);
        typeof(MainViewModel).GetMethod("SetTuningEnabledState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, [true]);
        var window = new ModeSettingsWindow { DataContext = vm, Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            var row = (NitroController.Frontend.Controls.SettingDropdownRow)window.FindName("DropdownPowerPlan");
            var mode = (UIElement)window.FindName("DropdownWindowsPowerMode");
            Assert.IsTrue(PumpUntil(() => row.Items.Count == 3 && row.SelectedIndex == 0));
            Assert.IsTrue(mode.IsEnabled);
            Snapshot(window, "tuning-plans");

            plans.Add(new(added, "Yeni Plan", true));
            row.ComboBox.IsDropDownOpen = true;
            Assert.IsTrue(PumpUntil(() => row.Items.Count == 4), "A plan added in Windows appears when the list opens.");
            row.ComboBox.IsDropDownOpen = false;
            window.Dispatcher.Invoke(() => row.SelectedIndex = 3); // Like a real click, inside the dispatcher.
            Assert.IsTrue(PumpUntil(() => active == added), "The chosen plan is applied at once.");
            window.Dispatcher.Invoke(() => row.SelectedIndex = 2);
            Assert.IsTrue(PumpUntil(() => active == saver && !mode.IsEnabled), "This plan has no power mode.");
            Assert.AreEqual(2, row.SelectedIndex);
            Snapshot(window, "tuning-plans-saver");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void TuningWindow_LeavesValuesToTheOtherProgram() => RunIsolated(nameof(TuningWindow_LeavesValuesToTheOtherProgram), () =>
    {
        AdvancedSettings.Current.Show = true;
        string[] running = ["MSIAfterburner", "ThrottleStop"];
        // The plan of the test computer would otherwise decide whether the power mode can be chosen.
        NitroController.Mode.WindowsPowerPlans.ListReader = () => [];
        ExternalMonitorDetector.ProcessNameProvider = () => running;
        var vm = new MainViewModel(new MockHardwareService());
        LocalizationService.SetLanguage("tr-TR", persist: false);
        ExternalTuningLock.Enabled = true;
        typeof(MainViewModel).GetMethod("SetTuningEnabledState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, [true]);
        var window = new ModeSettingsWindow { DataContext = vm, Left = -3000, Top = -3000, ShowInTaskbar = false };
        bool Enabled(string name) => ((UIElement)window.FindName(name)).IsEnabled;
        void Refresh()
        {
            var refresh = vm.RefreshExternalTuningAsync();
            Assert.IsTrue(PumpUntil(() => refresh.IsCompleted));
            typeof(ModeSettingsWindow).GetMethod("UpdateApplyLimitPanels", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, null);
        }
        try
        {
            window.Show();
            Assert.IsTrue(PumpUntil(() => vm.CpuLimitsNote.IsVisible && vm.GpuClocksNote.IsVisible));
            Refresh();
            Assert.IsFalse(Enabled("SwitchApplyCpuLimits") || Enabled("DropdownCpuBoost") || Enabled("SwitchApplyGpuClocks"));
            Assert.IsTrue(Enabled("DropdownWindowsPowerMode") && Enabled("BtnReset"), "Only the overlapping settings are locked.");
            var notes = Notes(window).ToArray();
            Assert.HasCount(2, notes);
            Assert.IsTrue(PumpUntil(() => notes.All(n => n.ActualHeight > 60)), "Both notes must be drawn.");
            Snapshot(window, "tuning-managed");
            ((ScrollViewer)window.FindName("TuningScroll")).ScrollToEnd();
            PumpUntil(() => ((ScrollViewer)window.FindName("TuningScroll")).VerticalOffset > 0);
            Snapshot(window, "tuning-managed-end");

            // Like a real click: outside the dispatcher the command would finish on another thread and end the process.
            window.Dispatcher.Invoke(() => vm.CpuLimitsNote.ChoiceCommand!.Execute(null));
            Assert.IsTrue(PumpUntil(() => vm.CpuLimitsNote.State == ExternalToolNoteState.ManagedHere));
            Refresh();
            Assert.IsTrue(Enabled("SwitchApplyCpuLimits") && Enabled("DropdownCpuBoost"));
            Assert.AreEqual(ExternalToolNoteState.Managed, vm.GpuClocksNote.State, "The other choice is separate.");

            // Closed after its scheduled task applied an undervolt: the button starts it.
            vm.GpuClocksNote.Show(ExternalToolNoteState.Managed, MainViewModel.DescribeGpuClocks(new(279, 1000, 2430, 900)), running: false, canStart: true);
            window.UpdateLayout();
            ((ScrollViewer)window.FindName("TuningScroll")).ScrollToTop();
            var gpuNote = notes.Single(n => ReferenceEquals(n.DataContext, vm.GpuClocksNote));
            gpuNote.BringIntoView();
            PumpUntil(() => ((ScrollViewer)window.FindName("TuningScroll")).VerticalOffset > 0);
            Snapshot(window, "tuning-scheduled");

            running = [];
            Refresh();
            Assert.IsFalse(vm.CpuLimitsNote.IsVisible || vm.GpuClocksNote.IsVisible);
        }
        finally { window.Close(); }

        static IEnumerable<ExternalToolNote> Notes(DependencyObject node) => node is ExternalToolNote note ? [note]
            : LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Notes);
    });

    [TestMethod]
    public void WelcomeWindow_ListsWhatTheLaptopSupports_AndFollowsTheLanguage() => RunIsolated(nameof(WelcomeWindow_ListsWhatTheLaptopSupports_AndFollowsTheLanguage), () =>
    {
        LocalizationService.SetLanguage("en-US", persist: false);
        var laptop = new DeviceVerificationResult("f", "Nitro AN515-58", "p", true,
            [new("PowerModes", VerificationCheckStatus.Ok, ""), new("FanControl", VerificationCheckStatus.Warning, ""),
             new("KeyboardLighting", VerificationCheckStatus.Unsupported, ""), new("VendorServiceConflict", VerificationCheckStatus.Ok, "")], "", "");
        var window = new WelcomeWindow(laptop, ["ThrottleStop"]) { DataContext = SupportedLaptop(), Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            var list = (ItemsControl)window.FindName("FeatureList");
            string Lines() => string.Join("|", list.Items.Cast<WelcomeWindow.FeatureLine>().Select(line => $"{line.Name}={line.State}"));
            Assert.AreEqual("Power modes=Ready|Fan control=Needs a check|Keyboard lighting=Not on this laptop", Lines());
            ((SettingDropdownRow)window.FindName("LanguageSelector")).SelectedIndex = Array.IndexOf(UiText.Languages, "tr-TR");
            window.UpdateLayout();
            Assert.AreEqual("Güç modları=Hazır|Fan kontrolü=Kontrol edilmeli|Klavye ışığı=Bu laptopta yok", Lines());
            StringAssert.Contains(((TextBlock)window.FindName("ToolsText")).Text, "ThrottleStop");
            Snapshot(window, "welcome");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void MouseWheel_ScrollsThePage_InsteadOfChangingAClosedDropdown() => RunIsolated(nameof(MouseWheel_ScrollsThePage_InsteadOfChangingAClosedDropdown), () =>
    {
        var row = new NitroController.Frontend.Controls.SettingDropdownRow { ItemsSource = new[] { "Automatic", "Music", "Movies" } };
        int pageTurns = 0;
        var page = new Grid { Children = { row } };
        page.MouseWheel += (_, _) => pageTurns++;
        var window = new Window { Content = page, Width = 300, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -5000 };
        window.Show();
        row.ComboBox.SelectedIndex = 1;

        bool Wheel()
        {
            var turn = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            row.ComboBox.RaiseEvent(turn);
            return turn.Handled;
        }

        Assert.IsTrue(Wheel(), "The closed dropdown must never see the wheel.");
        Assert.AreEqual(1, pageTurns);
        Assert.AreEqual(1, row.ComboBox.SelectedIndex);

        row.ComboBox.IsDropDownOpen = true;
        Assert.IsFalse(Wheel(), "An open list still scrolls.");
        window.Close();
    });

    /// <summary>Titles of the settings that would be listed with every group open.</summary>
    private static string[] Shown(Window window)
    {
        var titles = new List<string>();
        foreach (Expander group in ((Panel)window.FindName("SettingsGroups")).Children.OfType<Expander>())
        {
            if (group.Visibility != Visibility.Visible) continue;
            Collect((DependencyObject)group.Content);
        }
        return [.. titles];

        void Collect(DependencyObject node)
        {
            if (node is UIElement { Visibility: not Visibility.Visible }) return;
            if (node is UserControl row)
            {
                titles.Add(LocalizationService.Translate((string)row.GetType().GetProperty("Title")!.GetValue(row)!));
                return;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject next) Collect(next);
        }
    }

    // Set NITRO_SNAPSHOT_DIR to look at the windows.
    [TestMethod]
    public void AutomationWindow_AddsChangesAndRemovesARule() => RunIsolated(nameof(AutomationWindow_AddsChangesAndRemovesARule), () =>
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        var model = new AutomationRulesViewModel(["Quiet", "Balanced", "Turbo"], ["144 Hz", "60 Hz"], () => { });
        var window = new AutomationWindow { DataContext = model, Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            var app = (TextBox)window.FindName("AppBox");
            Assert.IsFalse(app.IsVisible);
            ((SettingDropdownRow)window.FindName("RowTrigger")).SelectedItem = "App running";
            ((SettingDropdownRow)window.FindName("RowAction")).SelectedItem = "Refresh Rate";
            window.UpdateLayout();
            Assert.IsTrue(app.IsVisible);
            Assert.AreEqual("144 Hz", ((SettingDropdownRow)window.FindName("RowValue")).SelectedItem, "A new kind of change needs a valid value at once.");

            app.Text = "game.exe";
            var add = (Button)window.FindName("AddButton");
            add.Command.Execute(null);
            model.SelectedTrigger = "Time of day";
            model.SelectedAction = "Performance Mode";
            add.Command.Execute(null);
            window.UpdateLayout();
            Assert.HasCount(2, model.Rules);
            StringAssert.StartsWith(model.Rules[0].Text, "Uygulama çalışırken (game.exe) → ");
            StringAssert.EndsWith(model.Rules[0].Text, ": 144 Hz");
            Snapshot(window, "automation");

            model.Rules[0].IsEnabled = false;
            model.RemoveCommand.Execute(model.Rules[1]);
            var saved = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.AutomationRules;
            Assert.HasCount(1, saved);
            Assert.IsFalse(saved[0].Enabled);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void DiagnosticsWindow_ShowsAFailedProbe_AndRunsOneReportAtATime() => RunIsolated(nameof(DiagnosticsWindow_ShowsAFailedProbe_AndRunsOneReportAtATime), () =>
    {
        LocalizationService.SetLanguage("en-US", persist: false);
        var hardware = new FailingProbe();
        var window = new DiagnosticsWindow(hardware) { Left = -3000, Top = -3000, ShowInTaskbar = false };
        try
        {
            window.Show();
            var buttons = (StackPanel)window.FindName("ReportButtons");
            var status = (TextBlock)window.FindName("StatusText");
            Assert.IsTrue(PumpUntil(() => buttons.IsEnabled && status.Text.Contains("ready", StringComparison.Ordinal)), status.Text);

            var probe = buttons.Children.OfType<Button>().Single(b => Equals(b.Content, "EC Probe"));
            hardware.Fails = true;
            window.Dispatcher.Invoke(() => probe.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            Assert.IsFalse(buttons.IsEnabled, "No second report while one is being made.");
            Assert.IsTrue(PumpUntil(() => buttons.IsEnabled));
            Assert.AreEqual("Diagnostics failed: no answer", status.Text);
        }
        finally { window.Close(); }
    });

    private sealed class FailingProbe : MockHardwareService, IHardwareService
    {
        public volatile bool Fails;
        string IHardwareService.BuildEcProbeReport() => Fails ? throw new InvalidOperationException("no answer") : "";
    }

    private static bool PumpUntil(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Thread.Sleep(10);
        }
        return done();
    }

    private static void Snapshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("NITRO_SNAPSHOT_DIR") is not { Length: > 0 } dir) return;
        LocalizationService.LocalizeWindow(window);
        window.UpdateLayout();
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
            System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(window);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(file);
    }

    /// <summary>WPF allows one Application per process, so each window test runs in its own.</summary>
    private static void RunIsolated(string test, Action body)
    {
        if (Environment.GetEnvironmentVariable("NITRO_SIMPLE_SETTINGS_CHILD") != "1")
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(SimpleSettingsTests).Assembly.Location);
            start.ArgumentList.Add($"/TestCaseFilter:FullyQualifiedName={typeof(SimpleSettingsTests).FullName}.{test}");
            start.Environment["NITRO_SIMPLE_SETTINGS_CHILD"] = "1";
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Isolated window test timed out.");
            }
            Assert.AreEqual(0, process.ExitCode, output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
            return;
        }

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            NitroController.Frontend.App.SkipStartupForTests = true;
            var app = new NitroController.Frontend.App();
            try
            {
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                body();
            }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(90)), "Window test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
