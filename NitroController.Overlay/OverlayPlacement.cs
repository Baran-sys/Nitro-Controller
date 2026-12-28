using System;
using System.Collections.Generic;
using System.Drawing;

namespace NitroController.Overlay;

/// <summary>Where the overlay window goes. Pure calculations, without a window or a screen lookup.</summary>
public static class OverlayPlacement
{
    private const int EdgeMargin = 5;

    public static int ClampToDisplay(int position, int start, int end, int overlayLength)
    {
        int minimum = start + EdgeMargin;
        // An oversized overlay cannot fit; keep its leading edge reachable instead of throwing.
        return Math.Clamp(position, minimum, Math.Max(minimum, end - overlayLength - EdgeMargin));
    }

    /// <summary>
    /// Location after a size change. A preset keeps its own edge or center in place; a dragged
    /// overlay (empty preset) keeps the edge nearest to the display's border.
    /// </summary>
    public static Point Resize(Rectangle current, Size size, string? horizontal, string? vertical, Rectangle display)
    {
        int x = Align(horizontal, current.Left, current.Width, size.Width, display.Left, display.Width, "right");
        int y = Align(vertical, current.Top, current.Height, size.Height, display.Top, display.Height, "bottom");
        return new Point(
            ClampToDisplay(x, display.Left, display.Right, size.Width),
            ClampToDisplay(y, display.Top, display.Bottom, size.Height));
    }

    private static int Align(string? preset, int position, int length, int newLength, int displayStart, int displayLength, string farEdge)
    {
        preset = preset?.Trim();
        bool far = string.IsNullOrEmpty(preset)
            ? position + length / 2 > displayStart + displayLength / 2
            : preset.Equals(farEdge, StringComparison.OrdinalIgnoreCase);
        if (far) return position + length - newLength;
        return "center".Equals(preset, StringComparison.OrdinalIgnoreCase) ? position + (length - newLength) / 2 : position;
    }

    /// <summary>
    /// Offsets are always measured from the primary display, so a place on another display
    /// survives a restart (as a negative offset or one beyond the primary display).
    /// </summary>
    public static (int Anchor, int OffsetX, int OffsetY) ToOffsets(Rectangle overlay, Rectangle display, Rectangle primary)
    {
        bool right = overlay.Left + overlay.Width / 2 > display.Left + display.Width / 2;
        bool bottom = overlay.Top + overlay.Height / 2 > display.Top + display.Height / 2;
        return ((bottom ? 2 : 0) | (right ? 1 : 0),
            right ? primary.Right - overlay.Right : overlay.Left - primary.Left,
            bottom ? primary.Bottom - overlay.Bottom : overlay.Top - primary.Top);
    }

    /// <summary>Falls back to the nearest place on the primary display when the saved display is gone.</summary>
    public static Point FromOffsets(int anchor, int offsetX, int offsetY, Size size, Rectangle primary, IEnumerable<Rectangle> displays)
    {
        int x = (anchor & 1) != 0 ? primary.Right - size.Width - offsetX : primary.Left + offsetX;
        int y = (anchor & 2) != 0 ? primary.Bottom - size.Height - offsetY : primary.Top + offsetY;
        var center = new Point(x + size.Width / 2, y + size.Height / 2);
        Rectangle target = primary;
        foreach (Rectangle display in displays)
            if (display.Contains(center)) { target = display; break; }
        return new Point(
            ClampToDisplay(x, target.Left, target.Right, size.Width),
            ClampToDisplay(y, target.Top, target.Bottom, size.Height));
    }
}
