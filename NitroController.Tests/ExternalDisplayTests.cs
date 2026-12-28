using System.Buffers.Binary;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Helpers;

namespace NitroController.Tests;

[TestClass]
public class ExternalDisplayTests
{
    [TestMethod]
    [DataRow(false, new uint[] { 0x80000000 })]
    [DataRow(false, new uint[] { 11 })]
    [DataRow(true, new uint[] { 5 })] // HDMI alone: the lid is closed.
    [DataRow(true, new uint[] { 0x80000000, 10 })]
    [DataRow(false, new uint[] { })]
    public void DisplayType_DecidesNotTheirNumber(bool expected, uint[] outputs)
    {
        var paths = new byte[outputs.Length * 72];
        for (int i = 0; i < outputs.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(paths.AsSpan(i * 72 + 36), outputs[i]);
        Assert.AreEqual(expected, ExternalDisplay.HasExternalPath(paths, outputs.Length));
    }

    [TestMethod]
    public void RulesUseTheDisplayType_AndTheCountOnlyWithoutAnAnswer()
    {
        var vm = new MainViewModel(new MockHardwareService()) { ExternalDisplayProvider = () => true };
        Assert.IsTrue(vm.IsExternalDisplayConnected());
        vm.ExternalDisplayProvider = () => false;
        Assert.IsFalse(vm.IsExternalDisplayConnected());
        vm.ExternalDisplayProvider = () => null;
        Assert.AreEqual(vm.HasMultipleMonitors, vm.IsExternalDisplayConnected());
    }
}
