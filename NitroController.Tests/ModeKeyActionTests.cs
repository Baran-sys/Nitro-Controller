using System.IO;
using System.Windows.Threading;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class ModeKeyActionTests
{
    private const int NextPressMs = MainViewModel.ModeKeyToggleDebounceMs + 100;

    [TestMethod]
    public void EveryOption_RoundTripsThroughTheConfig_AndUnknownValuesCycleModes() => Run(vm =>
    {
        Assert.HasCount(9, vm.ModeKeyActionOptions);
        foreach (string label in vm.ModeKeyActionOptions)
            Assert.AreEqual(label, MainViewModel.ModeKeyActionToLabel(MainViewModel.ModeKeyLabelToConfig(label)));
        Assert.AreEqual("Cycle Modes", MainViewModel.ModeKeyActionToLabel("SomethingNewer"));
        Assert.AreEqual("Cycle Modes", MainViewModel.ModeKeyActionToLabel(null));
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow("Toggle Overlay", "overlay")]
    [DataRow("Show / Hide App", "window")]
    [DataRow("Mute Microphone", "microphone")]
    [DataRow("Open Program", "program:C:\\Tools\\app.exe")]
    [DataRow("Do Nothing", "")]
    public void Press_RunsOnlyTheSelectedAction_OnceForDuplicateEvents(string label, string expected) => Run(async vm =>
    {
        var calls = Record(vm);
        vm.ModeKeyProgramPath = @"C:\Tools\app.exe";
        vm.SelectedModeKeyAction = label;
        byte mode = vm.ActivePowerMode;

        vm.HandleModeKeyPressed(); // WMI, HID and the keyboard hook can all report one press.
        vm.HandleModeKeyPressed();
        vm.HandleModeKeyPressed();
        await Eventually.WaitAsync(() => expected.Length == 0 || calls.Count > 0);
        await Task.Delay(300); // A duplicate would run now.

        Assert.AreEqual(expected, string.Join(",", calls));
        Assert.AreEqual(mode, vm.ActivePowerMode);
    });

    [TestMethod]
    public void SecondPress_RunsTheActionAgain() => Run(async vm =>
    {
        var calls = Record(vm);
        vm.SelectedModeKeyAction = "Toggle Overlay";
        vm.HandleModeKeyPressed();
        await Eventually.WaitAsync(() => calls.Count >= 1);
        await Task.Delay(NextPressMs);
        vm.HandleModeKeyPressed();
        await Eventually.WaitAsync(() => calls.Count >= 2);
        Assert.HasCount(2, calls);
    });

    [TestMethod]
    public void KeyboardLight_TogglesOffAndOn() => Run(async vm =>
    {
        vm.IsKeyboardLightingOff = false;
        vm.SelectedModeKeyAction = "Keyboard Light";
        vm.HandleModeKeyPressed();
        await Eventually.WaitAsync(() => vm.IsKeyboardLightingOff);
        Assert.IsTrue(vm.IsKeyboardLightingOff);
        await Task.Delay(NextPressMs);
        vm.HandleModeKeyPressed();
        await Eventually.WaitAsync(() => !vm.IsKeyboardLightingOff);
        Assert.IsFalse(vm.IsKeyboardLightingOff);
    });

    [TestMethod]
    [DataRow(FanControlMode.Auto)]
    [DataRow(FanControlMode.Custom)]
    public void MaxFans_ReturnsToThePreviousFanSetting(FanControlMode before) => Run(async vm =>
    {
        byte mode = vm.ActivePowerMode;
        var original = FanCurveStorage.Load(mode);
        try
        {
            var profile = FanCurveStorage.Load(mode);
            profile.ControlMode = before;
            FanCurveStorage.Save(mode, profile);

            await vm.ToggleMaxFansAsync();
            Assert.AreEqual(FanControlMode.Max, FanCurveStorage.Load(mode).ControlMode);
            await vm.ToggleMaxFansAsync();
            Assert.AreEqual(before, FanCurveStorage.Load(mode).ControlMode);
        }
        finally { FanCurveStorage.Save(mode, original); }
    });

    [TestMethod]
    public void GlobalShortcut_StillSwitchesModes_WhenTheButtonDoesSomethingElse() => Run(async vm =>
    {
        var calls = Record(vm);
        vm.SelectedModeKeyAction = "Mute Microphone";
        byte before = vm.ActivePowerMode;
        vm.HandleModeCycleHotkey();
        await Eventually.WaitAsync(() => vm.ActivePowerMode != before);
        Assert.AreNotEqual(before, vm.ActivePowerMode);
        Assert.IsEmpty(calls);
    });

    [TestMethod]
    public void OpenProgram_WithoutAChoice_ExplainsInsteadOfLaunching() => Run(async vm =>
    {
        var calls = Record(vm);
        vm.ModeKeyProgramPath = string.Empty;
        vm.SelectedModeKeyAction = "Open Program";
        Assert.IsTrue(vm.IsModeKeyProgramVisible);
        vm.HandleModeKeyPressed();
        string hint = LocalizationService.Translate("Choose a program for the Mode button in Settings.");
        await Eventually.WaitAsync(() => vm.DiagnosticMessage == hint);
        Assert.IsEmpty(calls);
        Assert.AreEqual(hint, vm.DiagnosticMessage);
    });

    [TestMethod]
    public void Launcher_AcceptsOnlyExistingProgramsAndShortcuts()
    {
        string folder = Directory.CreateTempSubdirectory("NitroControllerLauncher").FullName;
        try
        {
            foreach (string name in new[] { "a.exe", "b.LNK", "c.bat", "d.txt" })
                File.WriteAllText(Path.Combine(folder, name), "");
            Assert.IsTrue(UnelevatedLauncher.IsSupportedProgram(Path.Combine(folder, "a.exe")));
            Assert.IsTrue(UnelevatedLauncher.IsSupportedProgram(Path.Combine(folder, "b.LNK")));
            Assert.IsFalse(UnelevatedLauncher.IsSupportedProgram(Path.Combine(folder, "c.bat")));
            Assert.IsFalse(UnelevatedLauncher.IsSupportedProgram(Path.Combine(folder, "d.txt")));
            Assert.IsFalse(UnelevatedLauncher.IsSupportedProgram(Path.Combine(folder, "missing.exe")));
            Assert.IsFalse(UnelevatedLauncher.IsSupportedProgram("notepad.exe"));
            Assert.IsFalse(UnelevatedLauncher.IsSupportedProgram(null));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static List<string> Record(MainViewModel vm)
    {
        var calls = new List<string>();
        vm.ToggleOverlayHandler = () => calls.Add("overlay");
        vm.ToggleWindowHandler = () => calls.Add("window");
        vm.ToggleMicrophoneHandler = () => { calls.Add("microphone"); return true; };
        vm.OpenProgramHandler = path => { calls.Add("program:" + path); return Task.FromResult(true); };
        return calls;
    }

    private static void Run(Func<MainViewModel, Task> body)
    {
        var general = ConfigurationService.Instance.GetCurrent().General;
        (string action, string program) = (general.ModeKeyAction, general.ModeKeyProgramPath);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try { await body(new MainViewModel(new MockHardwareService())); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        bool finished = thread.Join(TimeSpan.FromSeconds(60));
        ConfigurationService.Instance.Update(c => (c.General.ModeKeyAction, c.General.ModeKeyProgramPath) = (action, program));
        Assert.IsTrue(finished, "Mode key test timed out.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
