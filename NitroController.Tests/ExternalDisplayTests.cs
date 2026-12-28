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
    [DataRow(false, new uint[] { 11, 5 }, new[] { 0, 1920 })]
    [DataRow(true, new uint[] { 11, 5 }, new[] { -1920, 0 })] // The monitor is the main display.
    [DataRow(true, new uint[] { 5 }, new[] { 0 })]
    [DataRow(false, new uint[] { 5, 11 }, new[] { 0, 0 })] // Duplicated: the panel shows it too.
    public void PrimaryDisplay_IsTheOneAtTheOrigin(bool expected, uint[] outputs, int[] left)
    {
        var paths = new byte[outputs.Length * 72];
        var modes = new byte[outputs.Length * 64];
        for (int i = 0; i < outputs.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(paths.AsSpan(i * 72 + 12), i);
            BinaryPrimitives.WriteUInt32LittleEndian(paths.AsSpan(i * 72 + 36), outputs[i]);
            BinaryPrimitives.WriteInt32LittleEndian(modes.AsSpan(i * 64 + 28), left[i]);
        }
        Assert.AreEqual(expected, ExternalDisplay.IsPrimaryExternal(paths, outputs.Length, modes));
    }

    [TestMethod]
    public void PrimaryDisplay_FitsTheConnectedOnesOnThisComputer()
    {
        if (ExternalDisplay.IsPrimary() == true) Assert.IsTrue(ExternalDisplay.IsConnected());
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
