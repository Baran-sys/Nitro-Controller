using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using static NitroController.Helpers.DisplayManager;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class MonitorRefreshTests
{
    private static readonly AttachedMonitorInfo Panel = new(@"\\.\DISPLAY1", "Panel", true, 240, [60, 120, 240]);
    private static readonly AttachedMonitorInfo External = new(@"\\.\DISPLAY2", "External", false, 75, [60, 75]);

    [TestMethod]
    public async Task DisplayChangeKeepsTheSelectedMonitorAndItsRates()
    {
        var vm = Create(() => [Panel, External]);
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.IsTrue(vm.HasMultipleMonitors, "A monitor plugged in later must appear.");
        Assert.AreEqual("Panel", vm.SelectedMonitor?.FriendlyName);

        vm.SelectedMonitor = External;
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.AreEqual("External", vm.SelectedMonitor?.FriendlyName);
        Assert.AreEqual(75, vm.CurrentRefreshRate);
        CollectionAssert.AreEqual(new[] { "75 Hz", "60 Hz" }, vm.AvailableRefreshRates);
    }

    [TestMethod]
    public async Task UnpluggedMonitorFallsBackToThePrimary()
    {
        List<AttachedMonitorInfo> attached = [External, Panel];
        var vm = Create(() => attached);
        vm.SelectedMonitor = External;
        attached = [Panel];
        await vm.RefreshDisplayAndDdsStateAsync();
        Assert.AreEqual("Panel", vm.SelectedMonitor?.FriendlyName);
        Assert.IsFalse(vm.HasMultipleMonitors);
        Assert.AreEqual(240, vm.CurrentRefreshRate);
    }

    [TestMethod]
    public async Task AutoRefresh_ChangesThePanel_WhenAnotherMonitorIsSelected()
    {
        var vm = Create(() => [Panel, External]);
        await vm.RefreshDisplayAndDdsStateAsync();
        vm.SelectedMonitor = External;
        vm.PrimaryDisplayExternalProvider = () => false;

        await vm.ApplyAutoRefreshAsync(onExternalPower: false);
        Assert.AreEqual(60, Hardware(vm).GetDisplayRefreshRate());
        Assert.AreEqual(75, vm.CurrentRefreshRate, "The window shows the selected monitor.");

        await vm.ApplyAutoRefreshAsync(onExternalPower: true);
        Assert.AreEqual(240, Hardware(vm).GetDisplayRefreshRate());
    }

    [TestMethod]
    public async Task AutoRefresh_LeavesAMonitorAlone_WhenItIsTheMainDisplay()
    {
        var vm = Create(() => [Panel]);
        vm.PrimaryDisplayExternalProvider = () => true;
        await vm.ApplyAutoRefreshAsync(onExternalPower: false);
        Assert.AreEqual(240, Hardware(vm).GetDisplayRefreshRate());
    }

    private static MockHardwareService Hardware(MainViewModel vm) => (MockHardwareService)typeof(MainViewModel)
        .GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!;

    private static MainViewModel Create(Func<List<AttachedMonitorInfo>> monitors)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Set(string field, object value) =>
            typeof(MainViewModel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, value);
        Set("_hw", new MockHardwareService());
        Set("<AvailableRefreshRates>k__BackingField", new ObservableCollection<string>());
        Set("<AttachedMonitors>k__BackingField", new ObservableCollection<AttachedMonitorInfo>());
        vm.AttachedMonitorsProvider = monitors;
        return vm;
    }
}
