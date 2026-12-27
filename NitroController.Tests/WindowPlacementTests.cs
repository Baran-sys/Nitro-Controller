using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class WindowPlacementTests
{
    private static readonly PixelRect FullHd = new(0, 0, 1920, 1080);
    private static readonly PixelRect FullHdWork = new(0, 0, 1920, 1032);

    [TestMethod]
    public void WindowThatGrewPastTheTaskbar_MovesUpButNeverAboveTheScreen()
    {
        Assert.AreEqual(new PixelPoint(700, 232), WindowPlacementMath.MoveInside(new PixelRect(700, 400, 1300, 1200), FullHdWork));
        Assert.AreEqual(new PixelPoint(700, 100), WindowPlacementMath.MoveInside(new PixelRect(700, 100, 1300, 900), FullHdWork));
        Assert.AreEqual(new PixelPoint(700, 0), WindowPlacementMath.MoveInside(new PixelRect(700, 400, 1300, 1700), FullHdWork));
        // A monitor to the left of the primary one has negative coordinates.
        Assert.AreEqual(new PixelPoint(-1920, 32), WindowPlacementMath.MoveInside(new PixelRect(-2100, 400, -1500, 1400), new PixelRect(-1920, 0, 0, 1032)));
    }

    [TestMethod]
    public void OnlyAWindowWithoutAReachableTitleBarIsBroughtBack()
    {
        Assert.IsTrue(WindowPlacementMath.IsReachable(new PixelRect(700, 400, 1300, 1200), FullHdWork, 80));
        Assert.IsTrue(WindowPlacementMath.IsReachable(new PixelRect(-400, 400, 200, 900), FullHdWork, 80), "Half off the side is the user's choice.");
        Assert.IsFalse(WindowPlacementMath.IsReachable(new PixelRect(2500, 400, 3100, 1200), FullHdWork, 80), "Monitor to the right is gone.");
        Assert.IsFalse(WindowPlacementMath.IsReachable(new PixelRect(700, 1100, 1300, 1900), FullHdWork, 80), "Below the screen.");
        Assert.IsFalse(WindowPlacementMath.IsReachable(new PixelRect(700, -300, 1300, 500), FullHdWork, 80), "Title bar above the screen.");
    }

    [TestMethod]
    [DataRow(1.0, 1.25)]
    [DataRow(1.5, 2.0)]
    public void ModePill_StaysCenteredAboveTheTaskbarAtEveryScale(double small, double large)
    {
        foreach (double scale in new[] { small, large })
        {
            int width = (int)(180 * scale), height = (int)(48 * scale), bar = (int)(48 * scale);
            var work = new PixelRect(0, 0, 1920, 1080 - bar);
            var area = new OverlayArea(FullHd, work, scale, width, height);
            var pill = WindowPlacementMath.ModePill("BottomCenter", area, new PixelRect(0, 1080 - bar, 1920, 1080));
            Assert.AreEqual((1920 - width) / 2, pill.X);
            Assert.AreEqual(1080 - (int)Math.Round(72 * scale) - height, pill.Y);
        }
    }

    [TestMethod]
    public void ModePill_UsesTheMonitorItIsShownOn()
    {
        var left = new PixelRect(-2560, 0, 0, 1440);
        var area = new OverlayArea(left, left, 1.5, 270, 72);
        var primaryTaskbar = new PixelRect(0, 1032, 1920, 1080);
        Assert.AreEqual(new PixelPoint(-1415, 1440 - 30 - 72), WindowPlacementMath.ModePill("BottomCenter", area, primaryTaskbar));
        Assert.AreEqual(new PixelPoint(-270 - 14, 14), WindowPlacementMath.ModePill("TopRight", area, primaryTaskbar));
    }

    [TestMethod]
    public void ModePill_DropsToTheEdgeWhenTheTaskbarIsHidden()
    {
        var area = new OverlayArea(FullHd, FullHd, 1.0, 180, 48);
        Assert.AreEqual(1080 - 20 - 48, WindowPlacementMath.ModePill("BottomCenter", area, new PixelRect(0, 1078, 1920, 1126)).Y);
        Assert.AreEqual(1080 - 20 - 48, WindowPlacementMath.ModePill("BottomRight", area, null).Y);
    }
}
