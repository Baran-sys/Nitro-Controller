using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.Controls;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class FeatureSupportTests
{
    private const string NoDdsModel = "Nitro AN515-58", OtherModel = "Predator PHN16-73", NoMuxModel = "Nitro ANV15-41";
    private static readonly DdsStatus Yes = new(true, true, DdsActiveMux.Optimus, 0, 0);
    private static readonly DdsStatus No = new(false, false, DdsActiveMux.Unknown, 0, 0);

    [TestMethod]
    [DataRow(null, null, OtherModel, GpuFeatureSupport.Unknown)]
    [DataRow(null, null, NoDdsModel, GpuFeatureSupport.Unsupported)]
    [DataRow(null, true, OtherModel, GpuFeatureSupport.Supported)]
    [DataRow(null, false, OtherModel, GpuFeatureSupport.Unsupported)]
    [DataRow(true, false, NoDdsModel, GpuFeatureSupport.Supported)] // a live answer beats everything
    [DataRow(false, true, OtherModel, GpuFeatureSupport.Unsupported)]
    public void DdsSupport_NeedsACertainSource(bool? driver, bool? remembered, string model, GpuFeatureSupport expected) =>
        Assert.AreEqual(expected, DdsSupport.Evaluate(driver switch { true => Yes, false => No, _ => null }, remembered, model));

    [TestMethod]
    public void HardwareKey_ChangesWithEveryPart_AndNeedsAllOfThem()
    {
        string? key = DdsSupport.HardwareKey("m", "b", "d");
        Assert.IsNotNull(key);
        Assert.AreNotEqual(key, DdsSupport.HardwareKey("m", "b", "d2"));
        Assert.AreNotEqual(key, DdsSupport.HardwareKey("m", "b2", "d"));
        Assert.AreNotEqual(key, DdsSupport.HardwareKey("m2", "b", "d"));
        Assert.IsNull(DdsSupport.HardwareKey("m", "b", null));
    }

    [TestMethod]
    public void ModelWithoutDds_KeepsOnlyItsRealModes()
    {
        var vm = Create(NoDdsModel);
        vm.IsFirmwareGpuMuxSupported = true;
        vm.ApplyStartupGpuState(biosDiscrete: false, igpuOnly: false, dds: null, ddsUnsupported: false, integratedDisplay: true);
        Assert.IsFalse(vm.CanUseHybridGpu || vm.CanUseAdvancedOptimus);
        Assert.Contains("does not have NVIDIA Advanced Optimus", vm.HybridGpuBlockedReason!);
        Assert.IsTrue(vm.CanUseIgpuOnly && vm.IsDgpuOnlySupported && vm.IsGpuAutoActive);
    }

    [TestMethod]
    public void UnknownSupport_IsNotUsableUntilTheDriverConfirms()
    {
        var vm = Create(OtherModel);
        vm.ApplyStartupGpuState(false, false, null, ddsUnsupported: false, integratedDisplay: true);
        Assert.AreEqual(GpuFeatureSupport.Unknown, vm.DdsSupportState);
        Assert.Contains("has not confirmed", vm.AdvancedOptimusBlockedReason!);

        vm.ApplyStartupGpuState(false, false, Yes, ddsUnsupported: false, integratedDisplay: true);
        Assert.IsTrue(vm.CanUseHybridGpu && vm.CanUseAdvancedOptimus && vm.IsGpuAutoActive);
        vm.ApplyStartupGpuState(false, false, null, ddsUnsupported: false, integratedDisplay: true);
        Assert.IsTrue(vm.CanUseHybridGpu, "A later failed read must not take confirmed support away.");
    }

    [TestMethod]
    public void NoMuxModel_NeverOffersDgpuOnly()
    {
        var vm = Create(NoMuxModel);
        vm.IsFirmwareGpuMuxSupported = true;
        vm.ActiveGpuMuxMode = 1;
        Assert.IsFalse(vm.IsDgpuOnlySupported);
        Assert.Contains("MUX", vm.DgpuOnlyBlockedReason!);
    }

    [TestMethod]
    public void ConfirmedAnswer_IsRememberedOnlyForTheSameHardware()
    {
        var store = ConfigurationService.Instance;
        var original = store.GetCurrent();
        try
        {
            foreach (bool supported in new[] { true, false })
            {
                var first = Create(OtherModel);
                first.RecallDdsSupport("laptop | bios | driver " + supported);
                Assert.AreEqual(GpuFeatureSupport.Unknown, first.DdsSupportState);
                first.ApplyStartupGpuState(false, false, supported ? Yes : No, !supported, true);

                var next = Create(OtherModel);
                next.RecallDdsSupport("laptop | bios | driver " + supported);
                next.ApplyStartupGpuState(false, false, null, false, true); // the GPU sleeps
                Assert.AreEqual(supported ? GpuFeatureSupport.Supported : GpuFeatureSupport.Unsupported, next.DdsSupportState);
                Assert.AreEqual(supported, next.CanUseAdvancedOptimus);

                next.RecallDdsSupport("laptop | new bios | driver " + supported);
                Assert.AreEqual(GpuFeatureSupport.Unknown, next.DdsSupportState);
            }
        }
        finally { store.Save(original); }
    }

    [TestMethod]
    [DataRow(true, 0u)] // dGPU Only: there is no second GPU to switch to
    [DataRow(false, 5u)] // the driver could not carry out the request
    public void UncertainNo_IsNotRemembered(bool biosDiscrete, uint kmdResponse) => WithSettings(() =>
    {
        var first = Create(OtherModel);
        first.RecallDdsSupport("uncertain");
        first.IsBiosDiscreteGpuActive = biosDiscrete;
        first.ApplyStartupGpuState(biosDiscrete, false, No with { KmdResponse = kmdResponse }, true, !biosDiscrete);

        var next = Create(OtherModel);
        next.RecallDdsSupport("uncertain");
        next.ApplyStartupGpuState(false, false, null, false, true);
        Assert.AreEqual(GpuFeatureSupport.Unknown, next.DdsSupportState);
    });

    [TestMethod]
    public void WrongRememberedNo_IsCorrectedWhenTheGpuWakes() => WithSettings(() =>
    {
        var before = Create(OtherModel);
        before.RecallDdsSupport("wrong");
        before.ApplyStartupGpuState(false, false, No, true, true);

        var vm = Create(OtherModel, new AwakeWithDds());
        vm.RecallDdsSupport("wrong");
        vm.ApplyStartupGpuState(false, false, null, false, true); // the GPU sleeps
        Assert.IsTrue(vm.IsGpuAutoActive);
        Assert.IsFalse(vm.CanUseAdvancedOptimus);

        vm.RetryGpuDiscoveryIfUnknown();
        PumpUntil(() => vm.CanUseAdvancedOptimus);
        Assert.IsTrue(vm.CanUseAdvancedOptimus && vm.CanUseHybridGpu);
    });

    [TestMethod]
    public void NvidiaGpuListedLate_IsOfferedAfterAll() => WithSettings(() =>
    {
        var vm = Create(OtherModel, new AwakeWithDds());
        vm.IsFirmwareGpuMuxSupported = true;
        vm.ApplyStartupGpuState(false, igpuOnly: null, dds: null, ddsUnsupported: true, integratedDisplay: true);
        Assert.IsFalse(vm.CanUseIgpuOnly || vm.CanUseHybridGpu);

        _ = vm.SearchGpuModeAtStartupAsync(TimeSpan.FromMilliseconds(5), maxChecks: 3);
        PumpUntil(() => vm.CanUseHybridGpu);
        Assert.IsTrue(vm.CanUseIgpuOnly && vm.CanUseHybridGpu);
    });

    [TestMethod]
    public async Task FirmwareMux_IsReadAgainAfterARefusedRead()
    {
        var hardware = new LateMux();
        var vm = Create(OtherModel, hardware);
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsFalse(vm.IsDgpuOnlySupported);
        hardware.Mode = 0;
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsTrue(vm.IsDgpuOnlySupported);
        hardware.Mode = null;
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsTrue(vm.IsDgpuOnlySupported);
    }

    [TestMethod]
    public void UnsupportedControl_IsDimmedDisabledAndExplained() => OnStaThread(() =>
    {
        var button = new Button { ToolTip = "Own text" };
        FeatureSupport.SetReason(button, "Why");
        FeatureSupport.SetIsSupported(button, false);
        button.BeginInit(); button.EndInit();
        Assert.IsFalse(button.IsEnabled);
        Assert.AreEqual(Visibility.Visible, button.Visibility);
        Assert.IsLessThan(1.0, button.Opacity);
        Assert.AreEqual("Why", button.ToolTip);
        Assert.IsTrue(ToolTipService.GetShowOnDisabled(button));

        FeatureSupport.SetReason(button, "Another reason");
        Assert.AreEqual("Another reason", button.ToolTip);

        FeatureSupport.SetIsSupported(button, true);
        Assert.IsTrue(button.IsEnabled);
        Assert.AreEqual(1.0, button.Opacity);
        Assert.AreEqual("Own text", button.ToolTip);
    });

    [TestMethod]
    public void DimmedToolTip_FollowsTheLanguage() => OnStaThread(() =>
    {
        string language = LocalizationService.CurrentLanguage;
        try
        {
            LocalizationService.SetLanguage("tr-TR", persist: false);
            const string own = "Reduce internal LCD panel pixel response time for sharper motion on supported Acer displays.";
            var row = new Button { ToolTip = own };
            row.BeginInit(); row.EndInit();
            LocalizationService.LocalizeToolTip(row);
            FeatureSupport.SetIsSupported(row, false);
            Assert.AreEqual("Bu laptop bu özelliği desteklemiyor.", row.ToolTip);
            LocalizationService.SetLanguage("en-US", persist: false);
            FeatureSupport.SetIsSupported(row, true);
            Assert.AreEqual(own, row.ToolTip);
        }
        finally { LocalizationService.SetLanguage(language, persist: false); }
    });

    private static void WithSettings(Action test)
    {
        var store = ConfigurationService.Instance;
        var original = store.GetCurrent();
        try { test(); }
        finally { store.Save(original); }
    }

    // Results come back through the dispatcher.
    private static void PumpUntil(Func<bool> done)
    {
        long end = Environment.TickCount64 + 10_000;
        while (!done() && Environment.TickCount64 < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    private static void OnStaThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { test(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new AssertFailedException(failure.Message, failure);
    }

    private static MainViewModel Create(string model, IHardwareService? hardware = null)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Set(string field, object value) =>
            typeof(MainViewModel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, value);
        Set("_hw", hardware ?? new MockHardwareService());
        Set("_activeGpuMuxMode", -1);
        if (hardware is AwakeWithDds) Set("_dispatcher", Dispatcher.CurrentDispatcher);
        Set("<AvailableRefreshRates>k__BackingField", new ObservableCollection<string>());
        vm.SystemModelProvider = () => model;
        vm.IntegratedGpuDisplayProvider = () => true;
        return vm;
    }

    private sealed class AwakeWithDds : MockHardwareService, IHardwareService
    {
        bool? IHardwareService.IsDiscreteGpuDisabled => false;
        bool IHardwareService.IsNvidiaGpuAwake() => true;
        DdsStatus? IHardwareService.GetDdsStatus() => Yes;
    }

    private sealed class LateMux : MockHardwareService, IHardwareService
    {
        public int? Mode;
        int? IHardwareService.GetGpuMuxMode() => Mode;
        bool IHardwareService.IsNvidiaGpuAwake() => false;
    }
}
