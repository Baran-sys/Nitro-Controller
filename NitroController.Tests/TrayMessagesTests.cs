using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class TrayMessagesTests
{
    [TestMethod]
    public void RightClick_OpensOneMenu()
    {
        uint[] modernRightClick = [0x0204, 0x0205, 0x007B]; // down, up, context menu
        Assert.AreEqual(1, modernRightClick.Count(m => TrayMessages.Read(m, modern: true) == TrayAction.ShowMenu));
        uint[] oldRightClick = [0x0204, 0x0205];
        Assert.AreEqual(1, oldRightClick.Count(m => TrayMessages.Read(m, modern: false) == TrayAction.ShowMenu));
    }

    [TestMethod]
    public void IconCanBeOpenedByMouseAndKeyboard()
    {
        Assert.AreEqual(TrayAction.Open, TrayMessages.Read(0x0202, modern: true));
        Assert.AreEqual(TrayAction.Open, TrayMessages.Read(0x0203, modern: false));
        Assert.AreEqual(TrayAction.Open, TrayMessages.Read(0x0401, modern: true));
        Assert.AreEqual(TrayAction.None, TrayMessages.Read(0x0200, modern: true), "Moving over the icon does nothing.");
    }

    [TestMethod]
    public void MenuAnchor_ReadsNegativeCoordinates()
    {
        Assert.AreEqual((1800, 1050), TrayMessages.Anchor((1050 << 16) | 1800));
        Assert.AreEqual((-120, 1050), TrayMessages.Anchor((1050 << 16) | (-120 & 0xFFFF)));
    }
}
