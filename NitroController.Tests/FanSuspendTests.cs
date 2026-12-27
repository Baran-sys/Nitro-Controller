using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class FanSuspendTests
{
    private static MainViewModel Create(RecordingFans hardware, FanControlMode mode = FanControlMode.Custom)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Set(vm, "_hw", hardware);
        Set(vm, "_dispatcher", System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Set(vm, "_fanControlGate", new object());
        Set(vm, "_fanFollower", new FanCurveFollower());
        vm.FanWriteBackoffMs = [0, 0, 0];
        SelectProfile(vm, mode);
        return vm;
    }

    private static void SelectProfile(MainViewModel vm, FanControlMode mode)
    {
        var stages = new FanStage[FanCurveProfile.StageCount];
        for (int i = 0; i < stages.Length; i++)
        {
            stages[i] = new FanStage
            {
                CpuRiseC = FanStage.DisabledTripCelsius,
                CpuFallC = FanStage.DisabledTripCelsius,
                GpuRiseC = FanStage.DisabledTripCelsius,
                GpuFallC = FanStage.DisabledTripCelsius,
                CpuTargetRpm = FanStage.CpuMaxRpm / 2,
                GpuTargetRpm = FanStage.GpuMaxRpm / 2
            };
        }
        Set(vm, "_runningFanProfileMode", (byte)1);
        Set(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = mode,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            Stages = stages
        });
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private static void Run(MainViewModel vm, string method, params object[] args) =>
        typeof(MainViewModel).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, args);

    private static void Tick(MainViewModel vm, RecordingFans hardware) =>
        Run(vm, "ProcessFanCurves", hardware.GetCurrentTelemetry());

    [TestMethod]
    public void LateTickAfterSuspend_DoesNotTakeTheFansBack()
    {
        var hardware = new RecordingFans();
        var vm = Create(hardware);
        Tick(vm, hardware);
        Assert.AreEqual("curve:50/50", hardware.Calls[^1]);

        Run(vm, "HandleSystemSuspendOnce");
        Assert.AreEqual("mode:0", hardware.Calls[^1]);
        int written = hardware.Calls.Count;

        Tick(vm, hardware);
        Run(vm, "RestoreFanMode");
        Assert.HasCount(written, hardware.Calls);
        Assert.IsNull(vm.AppliedCpuFanPercent);
        Run(vm, "StopMissedResumeCheck");
    }

    [TestMethod]
    public void Resume_LetsTheNextTickApplyTheCurveAgain()
    {
        var hardware = new RecordingFans();
        var vm = Create(hardware);
        Tick(vm, hardware);
        Run(vm, "HandleSystemSuspendOnce");
        Run(vm, "HandleSystemResumeOnce");

        Tick(vm, hardware);
        Assert.AreEqual("curve:50/50", hardware.Calls[^1]);
    }

    [TestMethod]
    public void SuspendsAndResumesInQuickSuccession_AreEachHandled()
    {
        var hardware = new RecordingFans();
        var vm = Create(hardware);
        for (int i = 0; i < 3; i++)
        {
            Tick(vm, hardware);
            Assert.AreEqual("curve:50/50", hardware.Calls[^1], $"round {i}");
            Run(vm, "HandleSystemSuspendOnce");
            Run(vm, "HandleSystemSuspendOnce"); // Both notification sources report the same suspend.
            Assert.AreEqual("mode:0", hardware.Calls[^1], $"round {i}");
            Run(vm, "HandleSystemResumeOnce");
            Run(vm, "HandleSystemResumeOnce");
        }
        Tick(vm, hardware);
        Assert.AreEqual("curve:50/50", hardware.Calls[^1]);
    }

    [TestMethod]
    public void MissedResume_EndsTheBlockOnlyAfterLaterUserInput()
    {
        var hardware = new RecordingFans();
        var vm = Create(hardware);
        uint input = unchecked((uint)Environment.TickCount);
        vm.LastUserInputTick = () => input;
        Tick(vm, hardware);
        Run(vm, "HandleSystemSuspendOnce");

        Assert.IsFalse(vm.ResumeIfNotificationWasMissed());
        Tick(vm, hardware);
        Assert.AreEqual("mode:0", hardware.Calls[^1]);

        input = unchecked((uint)Environment.TickCount + 60_000);
        Assert.IsTrue(vm.ResumeIfNotificationWasMissed());
        Tick(vm, hardware);
        Assert.AreEqual("curve:50/50", hardware.Calls[^1]);
    }

    private sealed class RecordingFans : MockHardwareService, IHardwareService
    {
        public List<string> Calls { get; } = new();
        public bool TryGetPowerMode(out byte mode) { mode = 1; return true; }
        public new bool SetFanMode(byte cpuMode, byte gpuMode) { Calls.Add($"mode:{cpuMode}"); return base.SetFanMode(cpuMode, gpuMode); }
        public new bool SetFanSpeeds(byte cpuPercentage, byte gpuPercentage) { Calls.Add($"curve:{cpuPercentage}/{gpuPercentage}"); return base.SetFanSpeeds(cpuPercentage, gpuPercentage); }
    }
}
