using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

/// <summary>Switching tuning off has to change the hardware back, not only the settings.</summary>
[TestClass]
[DoNotParallelize]
public class TuningReleaseTests
{
    private static (MainViewModel Vm, NitroControllerConfig Config, List<string> Steps) Create(byte activeMode)
    {
        var config = new NitroControllerConfig();
        foreach (string mode in new[] { "Eco", "Quiet", "Balanced", "Performance", "Turbo" })
            config.Tuning.FactoryDefaults[mode] = new()
            {
                CpuPl1Watts = 45, CpuPl2Watts = 80, TauSeconds = 56,
                GpuDeltaWatts = 10, GpuDynamicBoostWatts = 15, PlatformPowerOffsetWatts = 25
            };
        var hardware = new MockHardwareService();
        hardware.SetPowerMode(activeMode);
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Set(string name, object value) => typeof(MainViewModel)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, value);
        Set("_hw", hardware);
        Set("_modeSwitchGate", new SemaphoreSlim(1, 1));
        Set("_isHardwareTuningEnabled", true);
        Set("_activePowerMode", activeMode);
        vm.TuningConfigurationReader = () => config;
        var steps = new List<string>();
        vm.DriverTuningExecutor = r =>
        {
            steps.Add(r.ApplyGpuLimits ? $"gpu {r.Offsets.DeltaWatts}" : r.ProchotOffsetCelsius is int p ? $"prochot {p}" : $"cpu {r.Pl1}");
            return new(true, "ok");
        };
        vm.StaticCpuLimitsRestorer = _ => { steps.Add("cpu own"); return new(true, ""); };
        return (vm, config, steps);
    }

    [TestMethod]
    public void EverythingOff_GivesTheLaptopItsOwnLimitsBack()
    {
        var (vm, config, steps) = Create(activeMode: 5);
        config.Tuning.Turbo.ApplyCpuLimits = config.Tuning.Turbo.ApplyGpuLimits = true;
        config.Tuning.ApplyProchotOffset = true;
        config.Tuning.FactoryProchotOffsetCelsius = 5;

        var (result, modeSelected) = vm.ReleaseSwitchedOffLimits(5, false, false, false);

        Assert.IsTrue(result.Success, result.Status);
        Assert.IsTrue(modeSelected, "The fans have to be taken back afterwards.");
        CollectionAssert.AreEqual(new[] { "gpu 10", "cpu own", "prochot 5" }, steps);
    }

    [TestMethod]
    public void NothingWasOn_WritesNothing()
    {
        var (vm, _, steps) = Create(activeMode: 5);
        Assert.IsFalse(vm.ReleaseSwitchedOffLimits(5, false, false, false).ModeSelected);
        Assert.IsEmpty(steps);
    }

    [TestMethod]
    public void AnotherModesLimits_AreLeftForThatMode()
    {
        var (vm, config, steps) = Create(activeMode: 1);
        config.Tuning.Turbo.ApplyCpuLimits = config.Tuning.Turbo.ApplyGpuLimits = true;
        Assert.IsTrue(vm.ReleaseSwitchedOffLimits(5, false, false, false).Result.Success);
        Assert.IsEmpty(steps);
    }

    [TestMethod]
    public void OnlyTheSwitchThatIsOff_IsUndone()
    {
        var (vm, config, steps) = Create(activeMode: 5);
        config.Tuning.Turbo.ApplyCpuLimits = config.Tuning.Turbo.ApplyGpuLimits = true;

        Assert.IsFalse(vm.ReleaseSwitchedOffLimits(5, keepCpuLimits: false, keepGpuLimits: true, keepProchot: true).ModeSelected);
        CollectionAssert.AreEqual(new[] { "cpu own" }, steps);
    }

    [TestMethod]
    public void GpuLimitsSwitchedOffForAnInactiveMode_AreUndoneWhenItIsSelected()
    {
        var (vm, config, steps) = Create(activeMode: 1);
        var turbo = config.Tuning.Turbo;
        turbo.ApplyGpuLimits = true;
        turbo.GpuDeltaWatts = 40; turbo.GpuDynamicBoostWatts = 15; turbo.PlatformPowerOffsetWatts = 25;
        Assert.IsTrue(vm.ApplySavedDriverTuning(5).Success);
        turbo.ApplyGpuLimits = false;
        steps.Clear();

        Assert.IsTrue(vm.ApplySavedDriverTuning(5).Success);
        Assert.IsTrue(vm.ApplySavedDriverTuning(5).Success);
        CollectionAssert.AreEqual(new[] { "gpu 10", "cpu own", "cpu own" }, steps, "Once is enough.");
    }
}
