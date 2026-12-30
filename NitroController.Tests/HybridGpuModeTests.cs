using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class HybridGpuModeTests
{
    [TestMethod]
    [DataRow(true, false, false, true, true)]
    [DataRow(false, false, false, true, false)] // DDS may exist: Auto and Hybrid cannot be told apart
    [DataRow(true, true, false, true, false)]
    [DataRow(true, false, true, true, false)]
    [DataRow(true, false, null, true, false)]
    [DataRow(true, false, false, false, false)]
    public void OnlyCertainFactsConfirmHybrid(bool noDds, bool biosDiscrete, bool? disabled, bool integrated, bool expected) =>
        Assert.AreEqual(expected, HybridGpuMode.IsConfirmed(noDds, biosDiscrete, disabled, integrated));

    [TestMethod]
    [DataRow("Nitro AN515-58", true)]
    [DataRow("Predator PHN16-73", false)] // has DDS: the mode is unknown until the driver answers
    public async Task SleepingGpu_ShowsAutoOnlyWhereItIsCertain(string model, bool expected)
    {
        var hardware = new SleepingGpu();
        var vm = Create(hardware, model);
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.AreEqual(expected, vm.IsGpuAutoActive);
        Assert.AreEqual(-1, vm.ActiveGpuMuxMode);
        Assert.AreEqual(expected ? GpuFeatureSupport.Unsupported : GpuFeatureSupport.Unknown, vm.DdsSupportState,
            "A sleeping GPU does not prove that DDS is missing.");
        Assert.IsFalse(vm.CanUseHybridGpu || vm.CanUseAdvancedOptimus, "Only confirmed support makes the tiles usable.");
        Assert.AreEqual(0, hardware.DriverCalls, "The sleeping GPU must not be woken.");
    }

    [TestMethod]
    public async Task HybridFollowsTheAdapterState()
    {
        var hardware = new SleepingGpu();
        var vm = Create(hardware, "Nitro AN515-58");
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsTrue(vm.IsGpuAutoActive);

        hardware.Disabled = true;
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsFalse(vm.IsGpuAutoActive);
        Assert.IsTrue(vm.IsGpuIgpuOnlyActive);
    }

    [TestMethod]
    public async Task DriverAnswerWinsOverTheModelList()
    {
        var hardware = new SleepingGpu { Awake = true, Status = new(true, false, DdsActiveMux.Optimus, 0, 0) };
        var vm = Create(hardware, "Nitro AN515-58");
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsFalse(vm.IsGpuAutoActive);
        Assert.IsTrue(vm.IsGpuOptimusActive);
    }

    [TestMethod]
    [DataRow("Nitro AN515-58", false, true)]
    [DataRow("Nitro AN515-58", null, false)] // BIOS MUX could not be read
    [DataRow("Predator PHN16-73", false, false)]
    public void StartupShowsAutoWhileTheGpuSleeps(string model, bool? biosDiscrete, bool expected)
    {
        var vm = Create(new SleepingGpu(), model);
        vm.ApplyStartupGpuState(biosDiscrete, igpuOnly: false, dds: null, ddsUnsupported: true, integratedDisplay: true);
        Assert.AreEqual(expected, vm.IsGpuAutoActive);
    }

    private static MainViewModel Create(IHardwareService hardware, string model)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Set(string field, object value) =>
            typeof(MainViewModel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, value);
        Set("_hw", hardware);
        Set("_activeGpuMuxMode", -1);
        Set("<AvailableRefreshRates>k__BackingField", new ObservableCollection<string>());
        vm.SystemModelProvider = () => model;
        vm.IntegratedGpuDisplayProvider = () => true;
        return vm;
    }

    private sealed class SleepingGpu : MockHardwareService, IHardwareService
    {
        public bool Awake, Disabled;
        public DdsStatus? Status;
        public int DriverCalls;
        public new bool? IsDiscreteGpuDisabled => Disabled;
        public new bool IsDdsAvailable { get { DriverCalls++; return true; } }
        public new bool IsDdsSupported() { DriverCalls++; return Status?.IsSupported ?? false; }
        public new DdsStatus? GetDdsStatus() { DriverCalls++; return Status; }
        bool IHardwareService.IsNvidiaGpuAwake() => Awake;
    }
}
