using System.Runtime.InteropServices;

namespace NitroController.Frontend.Services;

/// <summary>Same layout as the Windows RECT structure.</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

internal readonly record struct PixelPoint(int X, int Y);

/// <summary>Where an overlay goes and how large it is there, in physical pixels.</summary>
internal readonly record struct OverlayArea(PixelRect Monitor, PixelRect Work, double Scale, int Width, int Height)
{
    public int Px(double dips) => (int)Math.Round(dips * Scale);
}

/// <summary>Space for a window next to the tray, in physical pixels, and the corner of it that is nearest to the tray.</summary>
internal readonly record struct TrayArea(PixelRect Space, bool Right, bool Bottom)
{
    /// <summary>Position of a window in that corner. The top left of a window that is too large stays visible.</summary>
    public PixelPoint Place(int width, int height) => new(
        Right ? Math.Max(Space.Left, Space.Right - width) : Space.Left,
        Bottom ? Math.Max(Space.Top, Space.Bottom - height) : Space.Top);
}

/// <summary>Window positions, without any call into Windows.</summary>
internal static class WindowPlacementMath
{
    public const double TaskbarVisibleMinHeightDips = 20.0;
    private const double NativeOsdBottomInsetDips = 72.0;
    private const double TaskbarTopGapDips = 8.0;
    private const double WorkAreaBottomGapDips = 16.0;
    private const double HiddenTaskbarBottomGapDips = 20.0;
    private const int EdgeOffsetPixels = 14;
    private const double TrayGapDips = 12.0;

    /// <summary>Nearest position with the whole window inside; the top left corner wins when it does not fit.</summary>
    public static PixelPoint MoveInside(PixelRect window, PixelRect work) => new(
        Math.Max(work.Left, Math.Min(window.Left, work.Right - window.Width)),
        Math.Max(work.Top, Math.Min(window.Top, work.Bottom - window.Height)));

    /// <summary>Whether enough of the title bar is on the screen to drag the window.</summary>
    public static bool IsReachable(PixelRect window, PixelRect work, int minimum) =>
        window.Top >= work.Top - minimum / 4
        && window.Top <= work.Bottom - minimum / 2
        && Math.Min(window.Right, work.Right) - Math.Max(window.Left, work.Left) >= Math.Min(minimum, window.Width);

    /// <summary>
    /// Position of the mode pill. At the bottom it follows the Windows volume pill: above an open taskbar,
    /// close to the edge when the taskbar is hidden.
    /// </summary>
    public static PixelPoint ModePill(string position, OverlayArea area, PixelRect? taskbar)
    {
        var (_, work, _, width, height) = area;
        int centered = work.Left + (work.Width - width) / 2;
        int right = work.Right - width - EdgeOffsetPixels;
        int top = work.Top + EdgeOffsetPixels;
        return position switch
        {
            "TopCenter" => new PixelPoint(centered, top),
            "TopRight" => new PixelPoint(right, top),
            "BottomRight" => new PixelPoint(right, PillBottom(area, taskbar) - height),
            _ => new PixelPoint(centered, PillBottom(area, taskbar) - height)
        };
    }

    /// <summary>
    /// The part of the primary monitor a window next to the tray may use, and the corner the tray is in.
    /// A taskbar that hides itself takes nothing from the work area, so it only counts while it is on the screen.
    /// </summary>
    public static TrayArea NextToTray(PixelRect monitor, PixelRect work, double scale, PixelRect? taskbar)
    {
        int gap = (int)Math.Round(TrayGapDips * scale);
        var free = work;
        bool right = true, bottom = true;
        if (taskbar is { } bar)
        {
            bool open = Math.Min(bar.Right, monitor.Right) - Math.Max(bar.Left, monitor.Left) >= TaskbarVisibleMinHeightDips * scale
                && Math.Min(bar.Bottom, monitor.Bottom) - Math.Max(bar.Top, monitor.Top) >= TaskbarVisibleMinHeightDips * scale;
            if (bar.Width >= bar.Height)
            {
                bottom = bar.Top + bar.Bottom >= monitor.Top + monitor.Bottom;
                if (open && bottom) free.Bottom = Math.Min(free.Bottom, monitor.Bottom - bar.Height);
                else if (open) free.Top = Math.Max(free.Top, monitor.Top + bar.Height);
            }
            else
            {
                right = bar.Left + bar.Right >= monitor.Left + monitor.Right;
                if (open && right) free.Right = Math.Min(free.Right, monitor.Right - bar.Width);
                else if (open) free.Left = Math.Max(free.Left, monitor.Left + bar.Width);
            }
        }

        return new TrayArea(new PixelRect(free.Left + gap, free.Top + gap, free.Right - gap, free.Bottom - gap), right, bottom);
    }

    private static int PillBottom(OverlayArea area, PixelRect? taskbar)
    {
        var (monitor, work, _, _, _) = area;
        int minimumTaskbar = area.Px(TaskbarVisibleMinHeightDips);
        bool taskbarAtBottom = taskbar is { } bar
            && bar.Right > monitor.Left && bar.Left < monitor.Right
            && bar.Top > monitor.Top + area.Px(100) && monitor.Bottom - bar.Top >= minimumTaskbar;

        if (!taskbarAtBottom && monitor.Bottom - work.Bottom < minimumTaskbar)
            return monitor.Bottom - area.Px(HiddenTaskbarBottomGapDips);

        int bottom = Math.Min(work.Bottom - area.Px(WorkAreaBottomGapDips), monitor.Bottom - area.Px(NativeOsdBottomInsetDips));
        return taskbarAtBottom ? Math.Min(bottom, taskbar!.Value.Top - area.Px(TaskbarTopGapDips)) : bottom;
    }
}
