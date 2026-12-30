using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NitroController.Frontend.Services;

/// <summary>Keeps windows inside the monitor they are on. All positions are physical pixels.</summary>
internal static class WindowPlacement
{
    /// <summary>Part of the title bar that must stay visible so that a window can still be dragged.</summary>
    private const double MinimumReachableDips = 80.0;

    /// <summary>
    /// Moves a window up when its content grew past the bottom of the screen. Windows sized to their
    /// content only grow downwards, so opening a settings group could push the buttons off the screen.
    /// </summary>
    public static void KeepGrowthOnScreen(Window window)
    {
        window.SizeChanged += (_, e) =>
        {
            if (!e.HeightChanged || e.NewSize.Height <= e.PreviousSize.Height) return;
            // The native window gets its new size after layout.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MoveInside(window));
        };
    }

    /// <summary>Brings a window back when its monitor was unplugged or made smaller while it was hidden.</summary>
    public static void BringBackIfUnreachable(Window window)
    {
        if (TryRead(window, out nint handle, out PixelRect bounds, out PixelRect work, out double scale)
            && !WindowPlacementMath.IsReachable(bounds, work, (int)Math.Round(MinimumReachableDips * scale)))
            Move(handle, WindowPlacementMath.MoveInside(bounds, work));
    }

    /// <summary>
    /// Reports the usable height, in the window's own units, of the monitor the window opens on and of each
    /// monitor with another scale it is dragged to. SystemParameters only knows the primary monitor.
    /// </summary>
    public static void TrackWorkAreaHeight(Window window, Action<double> apply)
    {
        window.SourceInitialized += (_, _) => Report(window.Owner ?? window);
        window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Report(window));

        void Report(Window source)
        {
            if (TryRead(source, out _, out _, out PixelRect work, out double scale))
                apply(work.Height / scale);
        }
    }

    /// <summary>
    /// Places an overlay on the monitor of <paramref name="target"/>. Window.Left and Top use the scale of the
    /// monitor the overlay is on now, so moving to a monitor with another scale put it in the wrong place.
    /// </summary>
    public static void PlaceOverlay(Window overlay, nint target, Func<OverlayArea, PixelPoint> place)
    {
        nint handle = new WindowInteropHelper(overlay).Handle;
        if (handle == nint.Zero) return;
        if (target == nint.Zero) target = handle;
        nint monitor = MonitorFromWindow(target, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref info)) return;

        double scale = ScaleOf(target);
        for (int pass = 0; pass < 3; pass++)
        {
            double before = ScaleOf(handle);
            var area = new OverlayArea(info.Monitor, info.WorkArea, scale,
                (int)Math.Round(overlay.ActualWidth * scale), (int)Math.Round(overlay.ActualHeight * scale));
            Move(handle, place(area));
            // Arriving on a monitor with another scale resizes the overlay and can move it again.
            double arrived = ScaleOf(handle);
            if (arrived == before && arrived == scale) return;
            scale = arrived;
            overlay.UpdateLayout();
        }
    }

    /// <summary>What a place next to the tray depends on; null when Windows does not tell.</summary>
    public static (PixelRect Monitor, PixelRect Work, double Scale)? ReadTrayScreen(Window window)
    {
        nint monitor = MonitorFromWindow(nint.Zero, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref info)) return null;
        return (info.Monitor, info.WorkArea, ScaleOf(new WindowInteropHelper(window).Handle));
    }

    /// <summary>
    /// Moves a window next to the system tray and returns the space it was placed in, or null when Windows does
    /// not tell. The tray is always on the primary monitor. A hidden taskbar can lie on the monitor below it, so
    /// the monitor is not looked up from the taskbar.
    /// </summary>
    public static TrayArea? PlaceNextToTray(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        nint monitor = MonitorFromWindow(nint.Zero, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (handle == nint.Zero || monitor == nint.Zero || !GetMonitorInfo(monitor, ref info)) return null;

        nint tray = FindWindow("Shell_TrayWnd", null);
        PixelRect? taskbar = tray != nint.Zero && IsWindowVisible(tray) && GetWindowRect(tray, out PixelRect bar) ? bar : null;

        TrayArea? area = null;
        // Arriving on a monitor with another scale resizes the window, so place it again with the new size.
        for (int pass = 0; pass < 3; pass++)
        {
            double scale = ScaleOf(handle);
            area = WindowPlacementMath.NextToTray(info.Monitor, info.WorkArea, scale, taskbar);
            if (!MoveTo(handle, area.Value)) return null;
            if (ScaleOf(handle) == scale) break;
            window.UpdateLayout();
        }
        return area;
    }

    /// <summary>Puts a window in its corner of <paramref name="area"/> with the size it has now.</summary>
    public static bool MoveTo(nint handle, TrayArea area)
    {
        if (!GetWindowRect(handle, out PixelRect bounds)) return false;
        PixelPoint position = area.Place(bounds.Width, bounds.Height);
        if (position != new PixelPoint(bounds.Left, bounds.Top)) Move(handle, position);
        return true;
    }

    public static bool TryGetBounds(nint handle, out PixelRect bounds) => GetWindowRect(handle, out bounds);

    private static void MoveInside(Window window)
    {
        if (!TryRead(window, out nint handle, out PixelRect bounds, out PixelRect work, out _)) return;
        // Only the height grew; keep a sideways position the user chose.
        PixelPoint inside = WindowPlacementMath.MoveInside(bounds, work);
        if (inside.Y < bounds.Top) Move(handle, new PixelPoint(bounds.Left, inside.Y));
    }

    private static bool TryRead(Window window, out nint handle, out PixelRect bounds, out PixelRect work, out double scale)
    {
        bounds = work = default;
        scale = 1.0;
        handle = new WindowInteropHelper(window).Handle;
        if (handle == nint.Zero || window.WindowState != WindowState.Normal || !GetWindowRect(handle, out bounds)) return false;
        nint monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref info)) return false;
        work = info.WorkArea;
        scale = ScaleOf(handle);
        return true;
    }

    private static double ScaleOf(nint handle)
    {
        uint dpi = GetDpiForWindow(handle);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private static void Move(nint handle, PixelPoint position) =>
        SetWindowPos(handle, nint.Zero, position.X, position.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);

    private const uint MonitorDefaultToPrimary = 1;
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Monitor;
        public PixelRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out PixelRect bounds);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
