using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using NitroController.Battery;
using NitroController.Core.Configuration;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class CpuLimitCarryOverAndBatteryCycleTests
{
    private static MainViewModel Create(NitroControllerConfig config)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Set(string name, object value) => typeof(MainViewModel)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, value);
        Set("_hw", new MockHardwareService());
        Set("_modeSwitchGate", new SemaphoreSlim(1, 1));
        Set("_modeSwitchDebounceLock", new object());
        Set("_isHardwareTuningEnabled", true);
        Set("_dispatcher", Dispatcher.CurrentDispatcher);
        Set("_batteryCalibrationEta", new BatteryCalibrationEtaEstimator());
        vm.TuningConfigurationReader = () => config;
        return vm;
    }

    private static NitroControllerConfig QuietLimitsOnly()
    {
        var config = new NitroControllerConfig();
        config.Tuning.Quiet.CpuPl1Watts = 25; config.Tuning.Quiet.CpuPl2Watts = 35; config.Tuning.Quiet.TauSeconds = 28;
        config.Tuning.Quiet.ApplyCpuLimits = true;
        return config;
    }

    [TestMethod]
    public void ModeWithoutCpuLimits_ClearsTheOnesFromThePreviousMode()
    {
        var vm = Create(QuietLimitsOnly());
        var steps = new List<string>();
        vm.DriverTuningExecutor = request => { steps.Add($"apply {request.Pl1}/{request.Pl2}"); return new(true, "verified"); };
        vm.StaticCpuLimitsRestorer = _ => { steps.Add("clear"); return new(true, ""); };

        Assert.IsTrue(vm.ApplySavedDriverTuning(0).Success);
        Assert.IsTrue(vm.ApplySavedDriverTuning(5).Success);
        CollectionAssert.AreEqual(new[] { "apply 25/35", "clear" }, steps);
    }

    [TestMethod]
    public void LimitsThatCouldNotBeCleared_AreReportedButDoNotBlockTheMode()
    {
        var vm = Create(QuietLimitsOnly());
        vm.StaticCpuLimitsRestorer = _ => new(false, "still active");
        var result = vm.ApplySavedDriverTuning(5);
        Assert.IsTrue(result.Success);
        Assert.AreEqual("still active", result.Status);
    }

    [TestMethod]
    public void ReadOnlyProchot_DisablesTheSwitchAndIsLeftOutOfSavedProfiles()
    {
        var config = QuietLimitsOnly();
        config.Tuning.ApplyProchotOffset = true; config.Tuning.ProchotOffsetCelsius = 12;
        var vm = Create(config);
        vm.UpdateProchotLockState(new(5, 100, false), readOnly: true);
        Assert.IsFalse(vm.CanToggleProchotOffset);
        Assert.IsFalse(vm.CanEditProchotOffset);
        MainViewModel.DriverTuningRequest? captured = null;
        vm.DriverTuningExecutor = request => { captured = request; return new(true, "verified"); };
        Assert.IsTrue(vm.ApplySavedDriverTuning(0).Success);
        Assert.IsNull(captured!.Value.ProchotOffsetCelsius);
        vm.UpdateProchotLockState(new(5, 100, false));
        Assert.IsTrue(vm.CanToggleProchotOffset);
    }

    private sealed class MsrBackend(int pl1, int pl2) : ICpuDriverBackend
    {
        public bool IsInitialized => true;
        public bool ReadMsr(uint msr, out ulong value)
        {
            value = msr switch
            {
                CpuPowerLimitController.MSR_RAPL_POWER_UNIT => 0xA0E03,
                CpuPowerLimitController.MSR_PKG_POWER_LIMIT => ((ulong)(pl2 * 8) << 32) | (uint)(pl1 * 8) | (1UL << 15) | (1UL << 47),
                _ => 0
            };
            return value != 0;
        }
        public bool WriteMsr(uint msr, ulong value) => throw new AssertFailedException("Calibration must only read.");
        public bool ReadPhysicalDword(ulong address, out uint value) { value = 0; return false; }
        public bool WritePhysicalDword(ulong address, uint value) => false;
        public bool TryReadMchbar(out ulong address) { address = 0; return false; }
        public void Dispose() { }
    }

    [TestMethod]
    public void EstimatedFactoryProfiles_NeverExceedTheMeasuredLimits()
    {
        var capture = MainViewModel.BuildIntelFallbackFactoryCapture(new MsrBackend(45, 115), null, 80, windowsBoostMode: 2);
        Assert.AreEqual(45, capture.StaticCpuPl1Watts);
        Assert.AreEqual(115, capture.StaticCpuPl2Watts);
        foreach (var (mode, profile) in capture.Profiles)
        {
            Assert.IsLessThanOrEqualTo(45, profile.CpuPl1Watts!.Value, mode);
            Assert.IsLessThanOrEqualTo(115, profile.CpuPl2Watts!.Value, mode);
            Assert.AreEqual(2, profile.CpuBoostMode, "Keep the boost mode that Windows already uses.");
        }
        Assert.AreEqual(CpuPowerLimitConfiguration.FactoryTurboPl1,
            MainViewModel.BuildIntelFallbackFactoryCapture(null, null, 80).Profiles["Turbo"].CpuPl1Watts);
    }

    private static BatteryPowerReading Reading(bool ac, float? percent) =>
        new(null, null, ac, percent, BatteryPowerState.Unavailable, HasBattery: true);

    [TestMethod]
    public void OneTimeFullCharge_EndsWhileTheWindowIsHidden()
    {
        var vm = Create(new());
        vm.IsBatteryLimitEnabled = true;
        vm.IsOneTimeFullChargeActive = true;
        Assert.IsTrue(vm.IsBatteryWatchActive);
        vm.ApplyBatteryWatchReading(Reading(true, 97));
        Assert.IsTrue(vm.IsOneTimeFullChargeActive);
        vm.ApplyBatteryWatchReading(Reading(true, 100));
        Assert.IsFalse(vm.IsOneTimeFullChargeActive);
        Assert.AreEqual(80, vm.BatteryLimitPercent);
        Assert.IsFalse(vm.IsBatteryWatchActive);
    }

    [TestMethod]
    public void HiddenCalibration_StopsOnUnplugButNotOnAFailedReading()
    {
        var vm = Create(new());
        typeof(MainViewModel).GetField("_lastCalibrationHardwareCheckUtc", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, DateTimeOffset.UtcNow);
        vm.IsBatteryCalibrationRunning = true;
        vm.ApplyBatteryWatchReading(Reading(false, null));
        vm.ApplyBatteryWatchReading(BatteryPowerReading.Unavailable);
        Assert.IsTrue(vm.IsBatteryCalibrationRunning, "A reading without a percentage does not prove an unplugged charger.");
        vm.ApplyBatteryWatchReading(Reading(false, 60));
        Assert.IsFalse(vm.IsBatteryCalibrationRunning);
        Assert.IsFalse(vm.IsBatteryWatchActive);
    }
}
