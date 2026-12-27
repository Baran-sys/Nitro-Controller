using System.Drawing;

namespace NitroController.Overlay;

public partial class HardwareOverlay
{
    private float GetScale() => BaseScale * (_scalePercent / 100f);

    public Size CalculateOverlaySize(int scalePercent)
    {
        float sc = BaseScale * (scalePercent / 100f);
        int padX = S(sc, BasePadX);
        int padY = S(sc, BasePadY);
        int lineH = S(sc, BaseLineHeight);
        int lineGap = S(sc, BaseLineSpacing);
        int fpsColW = S(sc, BaseFpsColWidth);
        int innerPadX = S(sc, BaseInnerPadX);
        int innerH = lineH * 2 + lineGap;
        int totalH = padY * 2 + innerH;
        int labelColW = S(sc, 18);
        int colGap = 0;

        bool showFps = ShouldShowFps();
        int cursor = padX + innerPadX;
        if (showFps) cursor += fpsColW + colGap;
        cursor += labelColW + colGap;

        for (int i = 1; i <= _columnCpu.Length; i++)
        {
            int colW = ColumnWidth(i - 1, sc);
            if (colW <= 0) continue;
            cursor += colW + colGap;
            if (_columnGraphs[i - 1]) cursor += S(sc, 6) + S(sc, 72) + colGap;
        }

        return new Size(cursor + RightInset(sc), totalH);
    }

    private int RightInset(float sc)
    {
        // Trim two base pixels when the final visible column ends in a graph.
        for (int i = _columnCpu.Length - 1; i >= 0; i--)
            if (ColumnWidth(i, sc) > 0)
                return S(sc, BasePadX) + S(sc, BaseInnerPadX) - (_columnGraphs[i] ? S(sc, 2) : 0);
        return S(sc, BasePadX) + S(sc, BaseInnerPadX);
    }

    private Point LocationForSize(Size size)
    {
        Screen screen = Screen.FromPoint(new Point(Location.X + Width / 2, Location.Y + Height / 2));
        return OverlayPlacement.Resize(new Rectangle(Location, Size), size, _positionHorizontal, _positionVertical, screen.Bounds);
    }

    private void ApplySize(Size size)
    {
        Point location = LocationForSize(size);
        SetBounds(location.X, location.Y, size.Width, size.Height);
    }

    /// <summary>
    /// For a size change found while painting (the FPS column came or went). The paint in progress
    /// hands the new size and location to Windows together.
    /// </summary>
    private void ResizeInPlace(Size size)
    {
        if (!_dragging) _location = LocationForSize(size);
        _size = size;
    }

    private static int S(float sc, int v) => (int)(v * sc);
    private static string FmtTemp(double? t) => TelemetryText.Format(t, "°C", allowZero: false);
    private static string FmtPow(double? p) => TelemetryText.Format(p, "W", 1);

    private static string FormatFan(int? fan)
    {
        if (fan is null || fan < 0) return "—";
        return fan.Value.ToString();
    }
}
