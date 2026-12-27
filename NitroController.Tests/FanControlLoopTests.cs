using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

/// <summary>How the fan loop behaves around saving, short write failures, mode switches and the UI thread.</summary>
[TestClass]
[DoNotParallelize]
public class FanControlLoopTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static MainViewModel Create(FakeFans hardware)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Set(vm, "_hw", hardware);
        Set(vm, "_dispatcher", System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Set(vm, "_fanControlGate", new object());
        Set(vm, "_fanFollower", new FanCurveFollower());
        Set(vm, "_modeSwitchGate", new SemaphoreSlim(1, 1));
        Set(vm, "_modeSwitchLock", new object());
        Set(vm, "_pendingHardwareMode", (byte)0xFF);
        Set(vm, "_activePowerMode", (byte)1);
        vm.FanWriteBackoffMs = [0, 0, 0];
        return vm;
    }

    private static void Set(MainViewModel vm, string field, object value) =>
        typeof(MainViewModel).GetField(field, Private)!.SetValue(vm, value);
    private static object? Get(MainViewModel vm, string field) =>
        typeof(MainViewModel).GetField(field, Private)!.GetValue(vm);
    private static void Run(MainViewModel vm, string method, params object[] args) =>
        typeof(MainViewModel).GetMethod(method, Private)!.Invoke(vm, args);
    private static void Sample(MainViewModel vm, HardwareTelemetry telemetry) => Run(vm, "ProcessFanCurves", telemetry);

    private static FanCurveProfile Curve(int rpm) => new()
    {
        ControlMode = FanControlMode.Custom,
        RampUpSeconds = 0,
        RampDownSeconds = 0,
        CpuPoints = [new(40, rpm), new(90, rpm)],
        GpuPoints = [new(40, rpm), new(90, rpm)]
    };

    private static void Load(MainViewModel vm, byte mode, FanCurveProfile profile)
    {
        Set(vm, "_runningFanProfileMode", mode);
        Set(vm, "_runningFanProfile", profile);
    }

    [TestMethod]
    public void SavingTheRunningCurve_KeepsTheLoopSampling_AndUsesTheNewCurve()
    {
        var store = ConfigurationService.Instance;
        var original = store.GetCurrent();
        TelemetryCoordinator.Reset();
        var hardware = new FakeFans();
        var vm = Create(hardware);
        try
        {
            Load(vm, 1, Curve(2500));
            Run(vm, "UpdateFanDemand");
            Sample(vm, hardware.GetCurrentTelemetry());
            string before = hardware.Calls[^1];

            vm.SaveFanProfile(1, Curve(5000));

            // Nothing else restarts the loop after "Save": without samples the fans keep the old duty however hot it gets.
            Assert.AreEqual(TelemetryDemand.FanController, TelemetryCoordinator.ActiveDemand);
            Sample(vm, hardware.GetCurrentTelemetry());
            Assert.StartsWith("curve:", hardware.Calls[^1]);
            Assert.AreNotEqual(before, hardware.Calls[^1]);
            Assert.AreEqual(TelemetryDemand.FanController, TelemetryCoordinator.ActiveDemand);
        }
        finally { Run(vm, "DisposeFanTelemetry"); TelemetryCoordinator.Reset(); store.Save(original); }
    }

    [TestMethod]
    public void UnreadablePowerMode_IsRetriedOnTheNextSample()
    {
        TelemetryCoordinator.Reset();
        var hardware = new FakeFans { ModeReadable = false };
        var vm = Create(hardware);
        try
        {
            Run(vm, "RestoreFanMode");
            Assert.AreEqual(TelemetryDemand.FanController, TelemetryCoordinator.ActiveDemand,
                "The saved fan setting would otherwise never be applied.");
        }
        finally { Run(vm, "DisposeFanTelemetry"); TelemetryCoordinator.Reset(); }
    }

    [TestMethod]
    public async Task TuningThatSwitchedTheMode_LoadsThatModesFanCurve()
    {
        TelemetryCoordinator.Reset();
        var hardware = new FakeFans();
        var vm = Create(hardware);
        Set(vm, "_isHardwareTuningEnabled", true);
        Load(vm, 1, Curve(3000));
        // GPU limits are written by switching the Acer mode; here the CPU limits fail after that switch.
        vm.DriverTuningExecutor = request => { hardware.SetPowerMode(request.Mode); return new(false, "CPU limits failed"); };
        try
        {
            Assert.IsFalse(await vm.ApplyTuningProfileAsync(5, 70, 110, 56, new(30, 15), persist: false));
            Assert.AreEqual((byte)5, vm.ActivePowerMode);
            Assert.AreEqual((byte)5, Get(vm, "_runningFanProfileMode"));
        }
        finally { Run(vm, "DisposeFanTelemetry"); TelemetryCoordinator.Reset(); }
    }

    [TestMethod]
    public void ShortWriteFailure_IsRetriedSoonWithoutANotice()
    {
        var now = new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);
        var hardware = new FakeFans { FailWrites = true };
        var vm = Create(hardware);
        vm.FanUtcNow = () => now;
        var notices = new List<string>();
        vm.FanNoticeRaised += (_, message) => notices.Add(message);
        Load(vm, 1, Curve(3000));
        Sample(vm, hardware.GetCurrentTelemetry());
        Assert.IsNull(vm.AppliedCpuFanPercent);

        hardware.FailWrites = false;
        now = now.AddSeconds(3);
        Sample(vm, hardware.GetCurrentTelemetry());

        Assert.IsNotNull(vm.AppliedCpuFanPercent, "A short failure must not leave the fans unattended for 10 seconds.");
        Assert.IsEmpty(notices);
    }

    [TestMethod]
    public void WriteFailureDuringThermalEmergency_RaisesTheNoticeAtOnce()
    {
        var hardware = new FakeFans { FailWrites = true };
        var vm = Create(hardware);
        var notices = new List<string>();
        vm.FanNoticeRaised += (_, message) => notices.Add(message);
        Load(vm, 1, Curve(3000));
        Sample(vm, hardware.GetCurrentTelemetry() with { CpuTemp = 105 });
        Assert.HasCount(1, notices);
    }

    [TestMethod]
    public async Task FanStatusShownInTheWindow_DoesNotWaitForARunningFanWrite()
    {
        var vm = Create(new FakeFans());
        object gate = Get(vm, "_fanControlGate")!;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writer = Task.Run(() => { lock (gate) { held.Set(); release.Wait(TimeSpan.FromSeconds(30)); } });
        try
        {
            Assert.IsTrue(held.Wait(TimeSpan.FromSeconds(30)));
            var read = Task.Run(() => (vm.ActiveFanOverrideReasonText, vm.IsEcContentionWarningVisible, vm.EcContentionWarningText));
            Assert.AreSame(read, await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(5))));
        }
        finally { release.Set(); await writer; }
    }

    private sealed class FakeFans : MockHardwareService, IHardwareService
    {
        public List<string> Calls { get; } = new();
        public bool FailWrites { get; set; }
        public bool ModeReadable { get; set; } = true;
        public bool TryGetPowerMode(out byte mode) { mode = CurrentPowerMode; return ModeReadable; }
        public new bool SetFanMode(byte cpuMode, byte gpuMode) { Calls.Add($"mode:{cpuMode}"); return !FailWrites; }
        public new bool SetFanSpeeds(byte cpuPercentage, byte gpuPercentage) { Calls.Add($"curve:{cpuPercentage}/{gpuPercentage}"); return !FailWrites; }
    }
}
