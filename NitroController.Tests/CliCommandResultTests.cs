using System.Windows.Threading;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class CliCommandResultTests
{
    private sealed class SwitchableHardware : MockHardwareService, IHardwareService
    {
        public bool AcceptMode = true;
        public bool AcceptFans = true;
        private byte _mode = 0x01;
        public bool ChangesModeAnyway;
        public byte Mode => _mode;
        public ManualResetEventSlim? HoldSwitch;
        public readonly ManualResetEventSlim SwitchStarted = new();

        bool IHardwareService.SetPowerMode(byte mode)
        {
            SwitchStarted.Set();
            HoldSwitch?.Wait(TimeSpan.FromSeconds(5));
            if (!AcceptMode)
            {
                if (ChangesModeAnyway) _mode = mode;
                return false;
            }
            _mode = mode;
            return true;
        }

        bool IHardwareService.TryGetPowerMode(out byte mode)
        {
            mode = _mode;
            return true;
        }

        bool IHardwareService.SetFanMode(byte cpuMode, byte gpuMode) => AcceptFans;

        public volatile int LiveBatteryLimit = -1;
        public int FirstBatteryWriteDelayMs;
        bool IHardwareService.SetBatteryChargeLimit(int limitMode)
        {
            System.Threading.Thread.Sleep(System.Threading.Interlocked.Exchange(ref FirstBatteryWriteDelayMs, 0));
            LiveBatteryLimit = limitMode;
            return true;
        }
        public ManualResetEventSlim? HoldPowerSource;
        PowerSourceKind IHardwareService.GetPowerSource()
        {
            HoldPowerSource?.Wait(TimeSpan.FromSeconds(5));
            return PowerSourceKind.Ac;
        }
        public bool Calibrating;
        bool IHardwareService.TryGetBatteryCalibrationStatus(out bool supported, out bool active) { supported = true; active = Calibrating; return true; }
        bool IHardwareService.SetBatteryCalibration(bool enable) { System.Threading.Thread.Sleep(100); Calibrating = enable; return true; }
        bool IHardwareService.SetTemporaryBatteryChargeLimit(int limitMode) { LiveBatteryLimit = limitMode; return true; }
    }

    [TestMethod]
    public void SetMode_ReportsWhetherHardwareAcceptedIt() => RunWithDispatcher(async () =>
    {
        var hw = new SwitchableHardware { AcceptMode = false };
        var vm = new MainViewModel(hw);

        string rejected = await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.SetMode, "Performance", null));
        StringAssert.StartsWith(rejected, "ERROR");
        Assert.AreEqual((byte)0x01, vm.ActivePowerMode);

        hw.AcceptMode = true;
        // Back-to-back commands must both be applied, not queued behind the first switch.
        Assert.AreEqual("OK: Mode=Performance", await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.SetMode, "Performance", null)));
        Assert.AreEqual("OK: Mode=Quiet", await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.SetMode, "Quiet", null)));
        Assert.AreEqual((byte)0x00, vm.ActivePowerMode);
    });

    [TestMethod]
    public void ClickingTheOldMode_AfterAFailedSwitch_WritesItAgain() => RunWithDispatcher(async () =>
    {
        var hw = new SwitchableHardware();
        var vm = new MainViewModel(hw);
        Assert.IsTrue(await vm.ApplyModeSwitchAsync(0x00));

        // The switch is reported as failed, but the laptop did leave the old mode.
        hw.AcceptMode = false;
        hw.ChangesModeAnyway = true;
        await vm.SetModeAsync((byte)0x04);
        Assert.AreEqual((byte)0x04, hw.Mode);
        hw.AcceptMode = true;

        await vm.SetModeAsync((byte)0x00);
        for (int i = 0; i < 60 && hw.Mode != 0x00; i++) await Task.Delay(100);

        Assert.AreEqual((byte)0x00, hw.Mode);
    });

    [TestMethod]
    [DataRow((byte)0x05, DisplayName = "Another mode")]
    [DataRow((byte)0x00, DisplayName = "The mode that is still shown")]
    public void AModeChosenDuringAProfileSwitch_IsAppliedAfterIt(byte chosen) => RunWithDispatcher(async () =>
    {
        var hw = new SwitchableHardware();
        var vm = new MainViewModel(hw);
        Assert.IsTrue(await vm.ApplyModeSwitchAsync(0x00));

        // Plugging in applies the profile; an automation rule or a click asks for a mode before it is done.
        using var hold = new ManualResetEventSlim();
        hw.SwitchStarted.Reset();
        hw.HoldSwitch = hold;
        Task<bool> profile = vm.ApplyModeSwitchAsync(0x04);
        for (int i = 0; i < 100 && !hw.SwitchStarted.IsSet; i++) await Task.Delay(10);
        Assert.IsTrue(hw.SwitchStarted.IsSet);
        Task choice = vm.SetModeAsync(chosen);
        hold.Set();
        await Task.WhenAll(profile, choice);

        Assert.AreEqual(chosen, hw.Mode);
        Assert.AreEqual(chosen, vm.ActivePowerMode);
    });

    [TestMethod]
    public void AFanModeChosenDuringAProfileSwitch_BelongsToTheNewMode() => RunWithDispatcher(async () =>
    {
        var (quiet, performance) = (FanCurveStorage.Load(0x00), FanCurveStorage.Load(0x04));
        try
        {
            var hw = new SwitchableHardware();
            var vm = new MainViewModel(hw);
            Assert.IsTrue(await vm.ApplyModeSwitchAsync(0x00));

            using var hold = new ManualResetEventSlim();
            hw.SwitchStarted.Reset();
            hw.HoldSwitch = hold;
            Task<bool> profile = vm.ApplyModeSwitchAsync(0x04);
            for (int i = 0; i < 100 && !hw.SwitchStarted.IsSet; i++) await Task.Delay(10);
            Task<bool> fans = vm.ApplyQuickFanModeAsync("Max");
            hold.Set();
            await Task.WhenAll(profile, fans);

            Assert.AreEqual(quiet.ControlMode, FanCurveStorage.Load(0x00).ControlMode, "The mode that was left must keep its fans.");
            Assert.AreEqual(FanControlMode.Max, FanCurveStorage.Load(0x04).ControlMode);
        }
        finally
        {
            Assert.IsTrue(FanCurveStorage.Save(0x00, quiet) && FanCurveStorage.Save(0x04, performance), "Later tests need the old fan settings back.");
        }
    });

    [TestMethod]
    public void ChangesDuringARestore_AreNotLost() => RunWithDispatcher(async () =>
    {
        var service = ConfigurationService.Instance;
        var before = service.GetCurrent();
        try
        {
            var hw = new SwitchableHardware();
            var vm = new MainViewModel(hw);
            await Task.Delay(100);
            using var hold = new ManualResetEventSlim();
            hw.HoldPowerSource = hold;
            vm.PrimaryDisplayExternalProvider = () => false;
            var restore = vm.RestoreSessionSettingsAsync("import");
            await Task.Delay(50);

            vm.IsWindowPinned = !before.General.WindowPinned;
            vm.ToggleAutoRefreshRate();
            vm.IsKeyboardLightingOff = !before.Lighting.Keyboard.IsOff;
            vm.ApplyPowerSourceTransition(PowerSourceKind.Battery);
            hold.Set();
            await restore;
            // Also wait for the refresh rate change, which would keep its lease when this test's dispatcher ends first.
            for (int i = 0; i < 200 && (vm.IsAcConnected || (vm.IsAutoRefreshRateEnabled && vm.CurrentRefreshRate != 60)); i++) await Task.Delay(10);
            await Task.Delay(100);

            var after = service.GetCurrent();
            Assert.AreEqual(!before.General.WindowPinned, after.General.WindowPinned);
            Assert.AreEqual(!before.Display.AutoRefreshRate, after.Display.AutoRefreshRate);
            Assert.AreEqual(!before.Lighting.Keyboard.IsOff, after.Lighting.Keyboard.IsOff);
            Assert.IsFalse(vm.IsAcConnected, "The charger was unplugged meanwhile.");
        }
        finally { service.Save(before); }
    });

    [TestMethod]
    public void BatteryLimit_WaitsForACalibrationThatIsStarting() => RunWithDispatcher(async () =>
    {
        bool saved = ConfigurationService.Instance.GetCurrent().Battery.ChargeLimitEnabled;
        var hw = new SwitchableHardware();
        var vm = new MainViewModel(hw) { IsBatteryCalibrationSupported = true, IsAcConnected = true, IsBatteryLimitEnabled = false };
        try
        {
            await Task.WhenAll(vm.ToggleBatteryCalibrationAsync(), vm.ToggleBatteryLimitAsync());
            Assert.IsTrue(vm.IsBatteryCalibrationRunning);
            Assert.IsTrue(vm.IsBatteryLimitEnabled);
            Assert.AreEqual(0, hw.LiveBatteryLimit);
        }
        finally
        {
            await vm.ToggleBatteryCalibrationAsync(); // Lets the computer sleep again.
            ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = saved);
        }
    });

    [TestMethod]
    public void BatteryLimit_TheLastOfTwoQuickChoicesWins() => RunWithDispatcher(async () =>
    {
        bool saved = ConfigurationService.Instance.GetCurrent().Battery.ChargeLimitEnabled;
        try
        {
            var hw = new SwitchableHardware { FirstBatteryWriteDelayMs = 200 };
            var vm = new MainViewModel(hw) { IsBatteryLimitEnabled = true };
            hw.FirstBatteryWriteDelayMs = 200;
            await Task.WhenAll(vm.SetBatteryLimitPercentAsync(100), vm.SetBatteryLimitPercentAsync(80));
            Assert.AreEqual(1, hw.LiveBatteryLimit);
            Assert.IsTrue(vm.IsBatteryLimitEnabled);

            hw.FirstBatteryWriteDelayMs = 200;
            await Task.WhenAll(vm.ToggleBatteryLimitAsync(), vm.ToggleBatteryLimitAsync());
            Assert.AreEqual(1, hw.LiveBatteryLimit, "Off and on again.");
            Assert.IsTrue(vm.IsBatteryLimitEnabled);
        }
        finally { ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = saved); }
    });

    [TestMethod]
    [DataRow("toggle")]
    [DataRow("percent")]
    [DataRow("full charge done")]
    [DataRow("full charge cancelled")]
    public void BatteryLimit_WaitsForTheEndOfACalibration(string action) => RunWithDispatcher(async () =>
    {
        bool saved = ConfigurationService.Instance.GetCurrent().Battery.ChargeLimitEnabled;
        try
        {
            var hw = new SwitchableHardware();
            var vm = new MainViewModel(hw) { IsBatteryCalibrationRunning = true, IsBatteryLimitEnabled = action.StartsWith("full"), IsOneTimeFullChargeActive = action.StartsWith("full") };
            hw.LiveBatteryLimit = -1;

            if (action == "toggle") await vm.ToggleBatteryLimitAsync();
            else if (action == "percent") await vm.SetBatteryLimitPercentAsync(80);
            else if (action == "full charge done") vm.CompleteOneTimeFullChargeReset();
            else await vm.ToggleOneTimeFullChargeAsync();
            for (int i = 0; i < 100 && hw.LiveBatteryLimit < 0; i++) await Task.Delay(10);

            Assert.AreEqual(0, hw.LiveBatteryLimit, "A calibration has to charge to 100%.");
            Assert.IsTrue(vm.IsBatteryLimitEnabled);
            Assert.IsTrue(ConfigurationService.Instance.GetCurrent().Battery.ChargeLimitEnabled);
        }
        finally { ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = saved); }
    });

    [TestMethod]
    public void ImportedSettings_AreNotOverwrittenByTheOldOnes() => RunWithDispatcher(async () =>
    {
        var service = ConfigurationService.Instance;
        var before = service.GetCurrent();
        try
        {
            var vm = new MainViewModel(new SwitchableHardware());
            vm.InitializeGameMode();
            await Task.Yield();
            service.Update(cfg =>
            {
                cfg.Games = new() { Enabled = false, Profiles = [new GameProfile { ExecutablePath = @"C:\Games\imported.exe", PowerMode = 4 }] };
                cfg.General.AutomationEnabled = true;
                cfg.General.AutomationRules = [];
                cfg.General.CustomModeKeyScanCode = 0x55;
                cfg.General.GlobalModeCycleHotkeyEnabled = !before.General.GlobalModeCycleHotkeyEnabled;
                cfg.Lighting.Keyboard.Zone1ColorHex = "#123456";
                cfg.Lighting.Keyboard.Brightness = 50;
                cfg.Lighting.Cover.ColorHex = "#654321";
                cfg.Tuning.Quiet.CpuPl1Watts = 33;
                cfg.General.HardwareTuningEnabled = true;
            });

            vm.ReloadImportedSettings();

            Assert.AreEqual(@"C:\Games\imported.exe", vm.GameProfiles.Single().ExecutablePath);
            Assert.IsTrue(vm.IsAutomationEnabled);
            Assert.AreEqual(!before.General.GlobalModeCycleHotkeyEnabled, vm.IsGlobalModeCycleHotkeyEnabled);
            Assert.AreEqual(0x55, NitroController.Frontend.Services.KeyboardHook.CustomModeKeyScanCode);
            Assert.AreEqual(33, vm.CustomQuietPl1);
            Assert.AreEqual(vm.IsHardwareTuningEnabled, service.GetCurrent().General.HardwareTuningEnabled);

            vm.Dispose(); // Closing saves what the app shows.
            var after = service.GetCurrent();
            Assert.AreEqual("#123456", after.Lighting.Keyboard.Zone1ColorHex);
            Assert.AreEqual(50, after.Lighting.Keyboard.Brightness);
            Assert.AreEqual("#654321", after.Lighting.Cover.ColorHex);
            Assert.HasCount(1, after.Games!.Profiles);
        }
        finally
        {
            service.Save(before);
            NitroController.Frontend.Services.KeyboardHook.CustomModeKeyScanCode = before.General.CustomModeKeyScanCode;
            NitroController.Frontend.Services.KeyboardHook.GlobalModeCycleHotkeyEnabled = before.General.GlobalModeCycleHotkeyEnabled;
        }
    });

    [TestMethod]
    public void Exit_AnswersFirst_ThenClosesTheApp() => RunWithDispatcher(async () =>
    {
        var vm = new MainViewModel(new SwitchableHardware());
        StringAssert.StartsWith(await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.Exit)), "ERROR");

        var closed = new TaskCompletionSource();
        vm.ExitRequested = closed.SetResult;
        Assert.AreEqual("OK: Exiting", await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.Exit)));
        Assert.IsFalse(closed.Task.IsCompleted, "The caller must get its answer before the app closes.");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    });

    [TestMethod]
    public void ExitAndSafeMode_SurviveThePipe_AndNeedTheApp()
    {
        Assert.IsTrue(CliCommandParser.TryParseAll(["--safe-mode", "on", "--exit"], out var commands));
        Assert.AreEqual(new CliCommand(CliCommandKind.SetSafeMode, "on"), commands[0]);
        Assert.AreEqual(new CliCommand(CliCommandKind.Exit), commands[1]);
        foreach (var command in commands)
        {
            Assert.AreEqual(command, CliCommandParser.Deserialize(CliCommandParser.Serialize(command)));
            Assert.IsFalse(CliCommandRunner.CanRunHeadless(command));
        }
        Assert.AreEqual(CliCommandKind.Invalid, CliCommandParser.Deserialize("SET_SAFE_MODE:maybe").Kind);
    }

    [TestMethod]
    public void SetFan_ReportsWhetherHardwareAcceptedIt() => RunWithDispatcher(async () =>
    {
        var original = FanCurveStorage.Load(0x01);
        try
        {
            var hw = new SwitchableHardware { AcceptFans = false };
            var vm = new MainViewModel(hw);

            string rejected = await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.SetFan, "Max", null));
            StringAssert.StartsWith(rejected, "ERROR");

            hw.AcceptFans = true;
            Assert.AreEqual("OK: Fan=Max", await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.SetFan, "Max", null)));
        }
        finally { FanCurveStorage.Save(0x01, original); }
    });

    [TestMethod]
    public void Status_ShowsTheFanLoopsTemperatures_WhileTheWindowIsHidden() => RunWithDispatcher(async () =>
    {
        TelemetryCoordinator.Reset();
        try
        {
            TelemetryCoordinator.ConfigureSampler(
                fullSampler: null,
                fanOnlySampler: () => new TelemetrySnapshot { IsValid = true, CpuTemp = 62, GpuTemp = null, ThermalTimestampTicks = System.Diagnostics.Stopwatch.GetTimestamp() });
            TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, true);
            TelemetryCoordinator.Poll();
            Assert.AreEqual(62, TelemetryCoordinator.GetFanTemperaturesSnapshot().CpuTemp);

            var vm = new MainViewModel(new SwitchableHardware());
            string status = await vm.ExecuteCliCommandAsync(new CliCommand(CliCommandKind.Status, null, null));
            StringAssert.Contains(status, "CPU=62°C");
            StringAssert.Contains(status, $"GPU={vm.GpuTemperatureText}", "A sleeping GPU has no temperature.");
        }
        finally { TelemetryCoordinator.Reset(); }
    });

    [TestMethod]
    public void StatusJson_SurvivesThePipe_AndSaysNullForWhatIsNotMeasured() => RunWithDispatcher(async () =>
    {
        Assert.IsTrue(CliCommandParser.TryParseAll(["--status", "--json"], out var commands));
        var sent = CliCommandParser.Deserialize(CliCommandParser.Serialize(commands.Single()));
        Assert.AreEqual(new CliCommand(CliCommandKind.Status, CliCommandParser.JsonFormat), sent);
        Assert.IsFalse(CliCommandParser.TryParseAll(["--json"], out _), "On its own it is no command.");

        TelemetryCoordinator.Reset();
        try
        {
            TelemetryCoordinator.ConfigureSampler(
                fullSampler: null,
                fanOnlySampler: () => new TelemetrySnapshot { IsValid = true, CpuTemp = 62, CpuRpm = 0, GpuRpm = -1, ThermalTimestampTicks = System.Diagnostics.Stopwatch.GetTimestamp() });
            TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, true);
            TelemetryCoordinator.Poll();

            var vm = new MainViewModel(new SwitchableHardware());
            string json = await vm.ExecuteCliCommandAsync(sent);
            Assert.DoesNotContain("\n", json);
            using var status = System.Text.Json.JsonDocument.Parse(json);
            var root = status.RootElement;
            Assert.AreEqual(62, root.GetProperty("cpuTempC").GetInt32());
            Assert.AreEqual(System.Text.Json.JsonValueKind.Null, root.GetProperty("gpuTempC").ValueKind);
            Assert.AreEqual(0, root.GetProperty("cpuFanRpm").GetInt32(), "A stopped fan is a measured 0.");
            Assert.AreEqual(System.Text.Json.JsonValueKind.Null, root.GetProperty("gpuFanRpm").ValueKind);
            Assert.IsFalse(root.GetProperty("safeMode").GetBoolean());
        }
        finally { TelemetryCoordinator.Reset(); }
    });

    /// <summary>CLI commands are marshalled to the UI dispatcher, so it must be pumping during the test.</summary>
    private static void RunWithDispatcher(Func<Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "CLI command timed out.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
