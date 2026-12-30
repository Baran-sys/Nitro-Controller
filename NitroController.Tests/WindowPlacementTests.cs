using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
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
    public void NextToTray_SitsAboveAnOpenTaskbar()
    {
        var area = WindowPlacementMath.NextToTray(FullHd, new PixelRect(0, 0, 1920, 1032), 1.0, new PixelRect(0, 1032, 1920, 1080));
        Assert.AreEqual(new PixelPoint(1920 - 12 - 455, 1032 - 12 - 700), area.Place(455, 700));
        Assert.AreEqual(1032 - 12 - 800, area.Place(455, 800).Y, "A taller window grows upwards.");

        var scaled = WindowPlacementMath.NextToTray(FullHd, new PixelRect(0, 0, 1920, 1008), 1.5, new PixelRect(0, 1008, 1920, 1080));
        Assert.AreEqual(new PixelPoint(1920 - 18 - 683, 1008 - 18 - 900), scaled.Place(683, 900));
    }

    [TestMethod]
    public void NextToTray_FollowsATaskbarThatHidesItself()
    {
        // The work area is the whole monitor in both cases.
        var hidden = WindowPlacementMath.NextToTray(FullHd, FullHd, 1.0, new PixelRect(0, 1078, 1920, 1126));
        Assert.AreEqual(new PixelPoint(1453, 1080 - 12 - 700), hidden.Place(455, 700));
        var open = WindowPlacementMath.NextToTray(FullHd, FullHd, 1.0, new PixelRect(0, 1032, 1920, 1080));
        Assert.AreEqual(new PixelPoint(1453, 1032 - 12 - 700), open.Place(455, 700));
        var sliding = WindowPlacementMath.NextToTray(FullHd, FullHd, 1.0, new PixelRect(0, 1050, 1920, 1098));
        Assert.AreEqual(open, sliding, "A taskbar that is still sliding in ends fully open.");
        Assert.AreEqual(hidden, WindowPlacementMath.NextToTray(FullHd, FullHd, 1.0, null));
    }

    [TestMethod]
    public void NextToTray_FollowsATaskbarOnAnotherEdge()
    {
        var top = WindowPlacementMath.NextToTray(FullHd, new PixelRect(0, 48, 1920, 1080), 1.0, new PixelRect(0, 0, 1920, 48));
        Assert.AreEqual(new PixelPoint(1453, 60), top.Place(455, 700));
        var left = WindowPlacementMath.NextToTray(FullHd, new PixelRect(62, 0, 1920, 1080), 1.0, new PixelRect(0, 0, 62, 1080));
        Assert.AreEqual(new PixelPoint(74, 368), left.Place(455, 700));
        var right = WindowPlacementMath.NextToTray(FullHd, new PixelRect(0, 0, 1858, 1080), 1.0, new PixelRect(1858, 0, 1920, 1080));
        Assert.AreEqual(new PixelPoint(1858 - 12 - 455, 368), right.Place(455, 700));
    }

    [TestMethod]
    public void NextToTray_KeepsTheTitleBarOfATallWindowOnTheScreen()
    {
        var area = WindowPlacementMath.NextToTray(FullHd, new PixelRect(0, 0, 1920, 1032), 1.0, new PixelRect(0, 1032, 1920, 1080));
        Assert.AreEqual(new PixelPoint(1453, 12), area.Place(455, 1300));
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

    [TestMethod]
    public void TrayAnchor_GrowsUpwardsUntilTheWindowIsDragged() => RunSta(() =>
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            ShowActivated = false, Width = 300, Height = 200, Left = 0, Top = 0
        };
        var anchor = new TrayAnchor(window);
        WindowPlacement.KeepGrowthOnScreen(window);
        try
        {
            window.Show();
            Assert.IsFalse(anchor.WasPlaced);
            Assert.IsTrue(anchor.Place());
            Assert.IsTrue(anchor.WasPlaced);
            var placed = Bounds(window);
            Assert.IsGreaterThan(0, placed.Left);

            Resize(window, 260);
            var grown = Bounds(window);
            Assert.IsGreaterThan(placed.Height, grown.Height);
            Assert.AreEqual((placed.Left, placed.Bottom), (grown.Left, grown.Bottom));
            Resize(window, 200);
            Assert.AreEqual(placed, Bounds(window));

            var rect = placed;
            _ = SendMessage(new WindowInteropHelper(window).Handle, 0x0216, 0, ref rect); // WM_MOVING, as in a drag.
            window.Left = 20;
            window.Top = 30;
            var dragged = Bounds(window);
            Resize(window, 260);
            Assert.AreEqual((dragged.Left, dragged.Top), (Bounds(window).Left, Bounds(window).Top), "A dragged window stays where the user put it.");

            Assert.IsTrue(anchor.Place());
            Assert.AreEqual(grown, Bounds(window), "Opening it again brings it back.");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TrayAnchor_LeavesAPlaceThatIsGoneAfterAScreenChange(bool onlyTheMessage) => RunSta(() =>
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            ShowActivated = false, Width = 300, Height = 200, Left = 0, Top = 0
        };
        Func<Window, (PixelRect, PixelRect, double)?> real = WindowPlacement.ReadTrayScreen;
        var larger = new PixelRect(0, 0, 7680, 4320);
        // As if the window had been placed while a larger screen was the primary one.
        var anchor = new TrayAnchor(window) { ScreenReader = _ => (larger, larger, 1.0) };
        try
        {
            window.Show();
            Assert.IsTrue(anchor.Place());
            typeof(TrayAnchor).GetField("_area", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(anchor, new TrayArea(larger, true, true));
            var placed = Bounds(window);
            anchor.ScreenReader = real;

            var unused = default(PixelRect);
            if (onlyTheMessage)
            {
                window.Left = window.Top = 10; // Windows moves a window whose monitor is gone.
                _ = SendMessage(new WindowInteropHelper(window).Handle, 0x007E, 0, ref unused); // WM_DISPLAYCHANGE
            }
            Resize(window, onlyTheMessage ? 200 : 260);
            Assert.AreEqual((placed.Left, placed.Bottom), (Bounds(window).Left, Bounds(window).Bottom));
        }
        finally { window.Close(); }
    });

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref PixelRect rect);

    private static void Resize(Window window, double height)
    {
        window.Height = height;
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static PixelRect Bounds(Window window)
    {
        Assert.IsTrue(WindowPlacement.TryGetBounds(new WindowInteropHelper(window).Handle, out PixelRect bounds));
        return bounds;
    }

    private static void RunSta(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
