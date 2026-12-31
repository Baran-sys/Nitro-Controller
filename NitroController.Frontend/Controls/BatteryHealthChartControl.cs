using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NitroController.Battery;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Controls;

/// <summary>Lightweight interactive WPF chart showing battery health (%) or wear (%) over time.</summary>
public sealed class BatteryHealthChartControl : FrameworkElement
{
    private const double PadLeft = 44;
    private const double PadRight = 16;
    private const double PadTop = 16;
    private const double PadBottom = 26;

    private IReadOnlyList<BatteryHealthRecord> _records = Array.Empty<BatteryHealthRecord>();
    private bool _showWear;
    private int _hoveredIndex = -1;
    private List<Point> _plotPoints = new();

    private static readonly Color HealthLineColor = Color.FromRgb(0x2E, 0xCC, 0x71);
    private static readonly Color WearLineColor = Color.FromRgb(0xF3, 0x9C, 0x12);

    public IReadOnlyList<BatteryHealthRecord> Records
    {
        get => _records;
        set
        {
            _records = value ?? Array.Empty<BatteryHealthRecord>();
            _hoveredIndex = -1;
            InvalidateVisual();
        }
    }

    public bool ShowWear
    {
        get => _showWear;
        set
        {
            if (_showWear == value) return;
            _showWear = value;
            InvalidateVisual();
        }
    }

    public event Action<BatteryHealthRecord?>? HoveredRecordChanged;

    public BatteryHealthChartControl()
    {
        ClipToBounds = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_plotPoints.Count == 0 || _records.Count == 0) return;

        Point mouse = e.GetPosition(this);
        int nearest = -1;
        double bestDist = double.MaxValue;
        for (int i = 0; i < _plotPoints.Count; i++)
        {
            double dx = Math.Abs(_plotPoints[i].X - mouse.X);
            if (dx < bestDist)
            {
                bestDist = dx;
                nearest = i;
            }
        }

        if (bestDist > 40 && _plotPoints.Count > 1) nearest = -1;
        if (nearest != _hoveredIndex)
        {
            _hoveredIndex = nearest;
            HoveredRecordChanged?.Invoke(nearest >= 0 && nearest < _records.Count ? _records[nearest] : null);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            HoveredRecordChanged?.Invoke(null);
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 60 || h < 60) return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush textSecondary = TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        Brush textPrimary = TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
        Brush trackBrush = TryFindResource("ControlTrackBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        // Background rounded rect
        dc.DrawRoundedRectangle(trackBrush, null, new Rect(0, 0, w, h), 6, 6);

        _plotPoints = new List<Point>(_records.Count);
        if (_records.Count == 0)
        {
            var emptyText = new FormattedText(
                LocalizationService.Translate("No battery history recorded yet."),
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 12, textSecondary, dpi);
            dc.DrawText(emptyText, new Point((w - emptyText.Width) / 2.0, (h - emptyText.Height) / 2.0));
            return;
        }

        double plotX = PadLeft;
        double plotY = PadTop;
        double plotW = Math.Max(10, w - PadLeft - PadRight);
        double plotH = Math.Max(10, h - PadTop - PadBottom);

        double[] values = _records.Select(r => _showWear ? r.WearPercent : r.HealthPercent).ToArray();
        ComputeYRange(values, _showWear, out double minY, out double maxY);

        // Gridlines & Y labels (4 steps)
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 160, 160, 160)), 1) { DashStyle = DashStyles.Dash };
        gridPen.Freeze();

        const int gridSteps = 4;
        for (int i = 0; i <= gridSteps; i++)
        {
            double frac = i / (double)gridSteps;
            double y = plotY + plotH - frac * plotH;
            double val = minY + frac * (maxY - minY);
            dc.DrawLine(gridPen, new Point(plotX, y), new Point(plotX + plotW, y));

            var label = new FormattedText($"{val:0}%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10.5, textSecondary, dpi);
            dc.DrawText(label, new Point(plotX - label.Width - 6, y - label.Height / 2.0));
        }

        // Compute plot points
        long firstTicks = _records[0].RecordedAtUtc.Ticks;
        long spanTicks = _records[^1].RecordedAtUtc.Ticks - firstTicks;
        for (int i = 0; i < _records.Count; i++)
        {
            double xFrac = _records.Count == 1
                ? 0.5
                : spanTicks > 0
                    ? (_records[i].RecordedAtUtc.Ticks - firstTicks) / (double)spanTicks
                    : i / (double)(_records.Count - 1);
            double yFrac = (values[i] - minY) / Math.Max(0.001, maxY - minY);
            double px = plotX + xFrac * plotW;
            double py = plotY + plotH - Math.Clamp(yFrac, 0, 1) * plotH;
            _plotPoints.Add(new Point(px, py));
        }

        Color lineColor = _showWear ? WearLineColor : HealthLineColor;
        var lineBrush = new SolidColorBrush(lineColor);
        lineBrush.Freeze();
        var linePen = new Pen(lineBrush, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        linePen.Freeze();

        // Area fill & line
        if (_plotPoints.Count >= 2)
        {
            var areaGeom = new StreamGeometry();
            using (var ctx = areaGeom.Open())
            {
                ctx.BeginFigure(new Point(_plotPoints[0].X, plotY + plotH), true, true);
                foreach (var pt in _plotPoints) ctx.LineTo(pt, false, false);
                ctx.LineTo(new Point(_plotPoints[^1].X, plotY + plotH), false, false);
            }
            areaGeom.Freeze();

            var fillBrush = new LinearGradientBrush(
                Color.FromArgb(70, lineColor.R, lineColor.G, lineColor.B),
                Color.FromArgb(6, lineColor.R, lineColor.G, lineColor.B),
                90);
            fillBrush.Freeze();
            dc.DrawGeometry(fillBrush, null, areaGeom);

            var lineGeom = new StreamGeometry();
            using (var ctx = lineGeom.Open())
            {
                ctx.BeginFigure(_plotPoints[0], false, false);
                for (int i = 1; i < _plotPoints.Count; i++) ctx.LineTo(_plotPoints[i], true, false);
            }
            lineGeom.Freeze();
            dc.DrawGeometry(null, linePen, lineGeom);
        }

        // Data point dots (draw when <= 60 points, or always draw hovered/single)
        if (_plotPoints.Count <= 60)
        {
            for (int i = 0; i < _plotPoints.Count; i++)
            {
                double radius = i == _hoveredIndex ? 4.5 : (_plotPoints.Count == 1 ? 4.5 : 2.8);
                dc.DrawEllipse(lineBrush, null, _plotPoints[i], radius, radius);
            }
        }
        else if (_hoveredIndex >= 0 && _hoveredIndex < _plotPoints.Count)
        {
            dc.DrawEllipse(lineBrush, null, _plotPoints[_hoveredIndex], 4.5, 4.5);
        }

        // Hovered vertical crosshair
        if (_hoveredIndex >= 0 && _hoveredIndex < _plotPoints.Count)
        {
            Point hp = _plotPoints[_hoveredIndex];
            var hoverPen = new Pen(new SolidColorBrush(Color.FromArgb(110, lineColor.R, lineColor.G, lineColor.B)), 1);
            hoverPen.Freeze();
            dc.DrawLine(hoverPen, new Point(hp.X, plotY), new Point(hp.X, plotY + plotH));

            var valLabel = new FormattedText($"{values[_hoveredIndex]:0.0}%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, textPrimary, dpi);
            double lx = Math.Clamp(hp.X - valLabel.Width / 2.0, plotX, plotX + plotW - valLabel.Width);
            double ly = Math.Max(2, hp.Y - valLabel.Height - 6);
            dc.DrawText(valLabel, new Point(lx, ly));
        }

        // X-axis date labels (first, middle if >=3, last)
        DrawDateLabel(dc, _records[0].RecordedAtUtc.ToLocalTime(), _plotPoints[0].X, plotY + plotH + 5, plotX, plotX + plotW, typeface, textSecondary, dpi);
        if (_records.Count >= 3)
        {
            int mid = _records.Count / 2;
            DrawDateLabel(dc, _records[mid].RecordedAtUtc.ToLocalTime(), _plotPoints[mid].X, plotY + plotH + 5, plotX, plotX + plotW, typeface, textSecondary, dpi);
        }
        if (_records.Count >= 2)
        {
            DrawDateLabel(dc, _records[^1].RecordedAtUtc.ToLocalTime(), _plotPoints[^1].X, plotY + plotH + 5, plotX, plotX + plotW, typeface, textSecondary, dpi);
        }
    }

    private static void DrawDateLabel(DrawingContext dc, DateTime localDate, double centerX, double y, double minX, double maxX, Typeface typeface, Brush brush, double dpi)
    {
        var ft = new FormattedText(localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, brush, dpi);
        double x = Math.Clamp(centerX - ft.Width / 2.0, minX, Math.Max(minX, maxX - ft.Width));
        dc.DrawText(ft, new Point(x, y));
    }

    private static void ComputeYRange(double[] values, bool showWear, out double minY, out double maxY)
    {
        double rawMin = values.Min();
        double rawMax = values.Max();
        if (showWear)
        {
            minY = Math.Max(0, Math.Floor((rawMin - 2) / 5.0) * 5.0);
            maxY = Math.Min(100, Math.Ceiling((rawMax + 5) / 5.0) * 5.0);
            if (maxY - minY < 10) maxY = Math.Min(100, minY + 10);
        }
        else
        {
            minY = Math.Max(0, Math.Floor((rawMin - 5) / 5.0) * 5.0);
            maxY = Math.Min(105, Math.Ceiling((rawMax + 2) / 5.0) * 5.0);
            if (maxY - minY < 10) minY = Math.Max(0, maxY - 10);
        }
    }
}
