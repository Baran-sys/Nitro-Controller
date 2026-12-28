using NitroController.Frontend.Views;

namespace NitroController.Tests;

[TestClass]
public class CoverPresetListTests
{
    [TestMethod]
    [DataRow("#123456", 0, DisplayName = "A color of one's own is Custom, so Predator can still be picked")]
    [DataRow("#00aec7", 1)]
    [DataRow("#FF0033", 2)]
    [DataRow("", 1)]
    [DataRow(null, 1)]
    public void ListShowsTheChosenColor(string? color, int index) =>
        Assert.AreEqual(index, KeyboardWindow.CoverPresetIndex(color, ["Custom", "Predator", "Fire", null]));
}
