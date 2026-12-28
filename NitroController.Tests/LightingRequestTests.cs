using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
public class LightingRequestTests
{
    [TestMethod]
    public void MissingTimeoutSetting_StillAppliesTheCover()
    {
        var hardware = DispatchProxy.Create<IHardwareService, NoTimeoutHardware>();
        CreateViewModel(hardware).ApplyLightingRequest(new(new() { EffectTag = "HW:0", Brightness = 50 },
            new() { Mode = 1, Brightness = 25 }, MainViewModel.LightingWork.Keyboard | MainViewModel.LightingWork.Cover));
        CollectionAssert.AreEqual(new[] { "SetRgbAllZones", "SetKbdBacklightTimeoutSeconds", "SetCoverLogoLighting" },
            ((NoTimeoutHardware)hardware).Calls.ToArray());
    }

    [TestMethod]
    [DataRow("1", 1)]
    [DataRow("3", 3)]
    [DataRow("4", 4)]
    public void CoverModePicker_KeepsTheChosenMode(string tag, int expected)
    {
        var vm = CreateViewModel(DispatchProxy.Create<IHardwareService, NoTimeoutHardware>());
        // Loading state: the choice is stored without scheduling a hardware write.
        typeof(MainViewModel).GetField("_isLoadingLighting", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, true);
        vm.SetCoverMode(tag);
        Assert.AreEqual(expected, vm.CoverLightingMode);
    }

    private static MainViewModel CreateViewModel(IHardwareService hardware)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        typeof(MainViewModel).GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, hardware);
        return vm;
    }

    public class NoTimeoutHardware : DispatchProxy
    {
        public readonly ConcurrentQueue<string> Calls = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Enqueue(method!.Name);
            if (method.Name == "SetKbdBacklightTimeoutSeconds") throw new InvalidOperationException("No timeout setting.");
            return method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType);
        }
    }
}
