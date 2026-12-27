using System.Drawing;
using NitroController.Overlay;

namespace NitroController.Tests;

[TestClass]
public class OverlayPlacementTests
{
    private static readonly Rectangle Primary = new(0, 0, 1920, 1080);
    private static readonly Rectangle Second = new(1920, -200, 2560, 1440);
    private static readonly Rectangle Left = new(-1280, 0, 1280, 1024);
    private static readonly Size Narrow = new(700, 70);
    private static readonly Size Wide = new(804, 70); // with the FPS column

    [TestMethod]
    [DataRow("Left", 12, 12)]
    [DataRow("Center", 610, 558)]
    [DataRow("Right", 1208, 1104)]
    [DataRow("right", 1208, 1104)]
    [DataRow("", 1208, 1104)] // dragged to the right half
    [DataRow("", 100, 100)]   // dragged to the left half
    public void FpsColumnAppearing_KeepsTheAnchoredEdge(string horizontal, int x, int expectedX)
    {
        var location = OverlayPlacement.Resize(new Rectangle(new Point(x, 12), Narrow), Wide, horizontal, "Top", Primary);
        Assert.AreEqual(new Point(expectedX, 12), location);
        Assert.IsLessThanOrEqualTo(Primary.Right, location.X + Wide.Width);
        // And back again when the column goes away.
        Assert.AreEqual(new Point(x, 12), OverlayPlacement.Resize(new Rectangle(location, Wide), Narrow, horizontal, "Top", Primary));
    }

    [TestMethod]
    public void BottomPreset_GrowsUpwards()
    {
        var current = new Rectangle(12, 998, 700, 70);
        Assert.AreEqual(new Point(12, 958), OverlayPlacement.Resize(current, new Size(700, 110), "Left", "Bottom", Primary));
    }

    [TestMethod]
    [DataRow(300, 200)]
    [DataRow(1100, 900)]
    [DataRow(2000, -100)]
    [DataRow(3700, 1100)]
    [DataRow(-1200, 40)]
    public void DraggedPlace_SurvivesARestart_OnEveryDisplay(int x, int y)
    {
        var displays = new[] { Primary, Second, Left };
        var overlay = new Rectangle(new Point(x, y), Narrow);
        var center = new Point(x + Narrow.Width / 2, y + Narrow.Height / 2);
        var display = displays.Single(d => d.Contains(center));
        var (anchor, offsetX, offsetY) = OverlayPlacement.ToOffsets(overlay, display, Primary);
        Assert.AreEqual(overlay.Location, OverlayPlacement.FromOffsets(anchor, offsetX, offsetY, Narrow, Primary, displays));
    }

    [TestMethod]
    public void PlaceOnAnUnpluggedDisplay_FallsBackToThePrimaryOne()
    {
        var overlay = new Rectangle(new Point(3700, 1100), Narrow);
        var (anchor, offsetX, offsetY) = OverlayPlacement.ToOffsets(overlay, Second, Primary);
        var location = OverlayPlacement.FromOffsets(anchor, offsetX, offsetY, Narrow, Primary, [Primary]);
        Assert.IsTrue(Primary.Contains(new Rectangle(location, Narrow)), location.ToString());
    }

    [TestMethod]
    public void OverlayWiderThanTheDisplay_KeepsItsLeftEdgeReachable()
    {
        var location = OverlayPlacement.Resize(new Rectangle(12, 12, 700, 70), new Size(2400, 70), "Right", "Top", Primary);
        Assert.AreEqual(5, location.X);
    }
}
