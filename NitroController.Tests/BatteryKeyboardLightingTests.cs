using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class BatteryKeyboardLightingTests
{
    private sealed class LightingHardware : MockHardwareService, IHardwareService
    {
        public volatile int Brightness = -1;
        public volatile int TimeoutSeconds = -1;
        bool IHardwareService.IsRgbAvailable => true;
        void IHardwareService.SetRgbAllZones(Color z1, Color z2, Color z3, Color z4, byte brightness) => Brightness = brightness;
        void IHardwareService.SetKbdBacklightTimeoutSeconds(int seconds) => TimeoutSeconds = seconds;
    }

    [TestMethod]
    [DataRow("HW:0")]
    [DataRow("MODE")]
    public void Battery_DarkensKeyboard_AndAcRestoresIt(string effect) => RunWithLighting(effect, async (vm, hw) =>
    {
        SetSource(vm, PowerSourceKind.Ac);
        vm.IsKbdTurnOffOnBatteryEnabled = true;

        SetSource(vm, PowerSourceKind.Battery);
        await WaitFor(() => hw.Brightness == 0, "Keyboard must go dark on battery.");
        Assert.IsFalse(vm.IsKeyboardLightingOff, "The user's own off switch must not change.");

        SetSource(vm, PowerSourceKind.Ac);
        await WaitFor(() => hw.Brightness == 100, "Keyboard must be restored on AC.");
    });

    [TestMethod]
    public void Battery_LeavesKeyboardOn_WhenTheOptionIsOff() => RunWithLighting("HW:0", async (vm, hw) =>
    {
        SetSource(vm, PowerSourceKind.Battery);
        await Task.Delay(300);
        Assert.AreNotEqual(0, hw.Brightness);
    });

    [TestMethod]
    public void TogglingTheOptionOnBattery_AppliesImmediately() => RunWithLighting("HW:0", async (vm, hw) =>
    {
        SetSource(vm, PowerSourceKind.Battery);
        vm.IsKbdTurnOffOnBatteryEnabled = true;
        await WaitFor(() => hw.Brightness == 0, "Enabling on battery must darken the keyboard.");
        vm.IsKbdTurnOffOnBatteryEnabled = false;
        await WaitFor(() => hw.Brightness == 100, "Disabling on battery must restore the keyboard.");
    });

    [TestMethod]
    [DataRow("HW:0")]
    [DataRow("MODE")]
    public void FnBrightnessUp_RestoresLightUntilTheNextBatterySwitch(string effect) => RunWithLighting(effect, async (vm, hw) =>
    {
        vm.IsKbdTurnOffOnBatteryEnabled = true;
        SetSource(vm, PowerSourceKind.Battery);
        await WaitFor(() => hw.Brightness == 0, "Keyboard must go dark on battery.");

        vm.StepKeyboardBrightness(1); // Already at 100%.
        await WaitFor(() => hw.Brightness == 100, "Fn brightness up must bring the light back.");

        SetSource(vm, PowerSourceKind.Ac);
        SetSource(vm, PowerSourceKind.Battery);
        await WaitFor(() => hw.Brightness == 0, "The next switch to battery must darken it again.");
    });

    [TestMethod]
    public void SavingWhileDark_KeepsBrightnessAndBatteryTimeout() => RunWithLighting("HW:0", async (vm, hw) =>
    {
        ConfigurationService.Instance.Update(c => c.Lighting.Keyboard.BacklightTimeoutBatterySeconds = 15);
        SetSource(vm, PowerSourceKind.Battery);
        vm.IsKbdTurnOffOnBatteryEnabled = true; // Schedules a save.
        await WaitFor(() => ConfigurationService.Instance.GetCurrent().Lighting.Keyboard.TurnOffOnBattery, "The option must be saved.");

        var saved = ConfigurationService.Instance.GetCurrent().Lighting.Keyboard;
        Assert.AreEqual(100, saved.Brightness);
        Assert.AreEqual(15, saved.BacklightTimeoutBatterySeconds);
        Assert.AreEqual(15, hw.TimeoutSeconds, "Applying lighting must not put the AC timeout back on battery.");
    });

    private static void SetSource(MainViewModel vm, PowerSourceKind source) =>
        typeof(MainViewModel).GetMethod("UpdatePowerSourceState", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [source]);

    private static async Task WaitFor(Func<bool> condition, string message)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Assert.IsTrue(condition(), message);
    }

    private static void RunWithLighting(string effect, Func<MainViewModel, LightingHardware, Task> body)
    {
        string original = JsonSerializer.Serialize(ConfigurationService.Instance.GetCurrent().Lighting);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    ConfigurationService.Instance.Update(c =>
                    {
                        c.Lighting.Keyboard = new KeyboardLightingConfig { EffectTag = effect };
                        c.Lighting.ModeBrightness = 100;
                    });
                    var hw = new LightingHardware();
                    var vm = new MainViewModel(hw);
                    vm.LoadRgbSettings();
                    await body(vm, hw);
                }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        bool finished = thread.Join(TimeSpan.FromSeconds(90));
        ConfigurationService.Instance.Update(c => c.Lighting = JsonSerializer.Deserialize<LightingConfig>(original)!);
        Assert.IsTrue(finished, "Lighting test timed out.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
