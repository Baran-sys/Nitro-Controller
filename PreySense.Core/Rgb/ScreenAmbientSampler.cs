using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace PreySense.Rgb;

/// <summary>
/// Ultra-lightweight cinematic ambient screen color sampler for both 4-zone and per-key keyboards.
/// - Captures the primary display downscaled to 24x8 at a low cadence (~6 FPS, &lt;0.15% CPU, zero dGPU wake)
///   with top/bottom letterbox cropping so cinema black bars never dim the keyboard.
/// - For 4-zone keyboards, uses overlapping cosine-weighted windows across the horizontal span so
///   colors flow smoothly across adjacent zones instead of snapping like 4 rigid blocks.
/// - For per-key keyboards, exposes <see cref="ComputeColumnColorsFromBgra"/> for N-column spatial mapping.
/// - Sub-frame exponential RGB interpolation produces silky-smooth transitions between low-rate captures
///   and emits zero EC/HID writes once the keyboard settles on a static screen.
/// </summary>
public sealed class ScreenAmbientSampler : IDisposable
{
    private const int SampleWidth = 24;
    private const int SampleHeight = 8;
    private const int SRCCOPY = 0x00CC0020;
    private const int HALFTONE = 4;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    private readonly byte[] _pixelBuffer = new byte[SampleWidth * SampleHeight * 4];
    private readonly double[] _curR = new double[4];
    private readonly double[] _curG = new double[4];
    private readonly double[] _curB = new double[4];
    private readonly Color[] _targetZones = { Color.Black, Color.Black, Color.Black, Color.Black };
    private readonly Color[] _lastEmitted = new Color[4];
    private bool _hasTarget;
    private bool _hasCurrent;
    private bool _hasEmitted;
    private long _lastCaptureTicks;
    private long _lastStepTicks;
    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _dibBits;
    private bool _disposed;

    public double SaturationBoost { get; set; } = 1.45;
    /// <summary>Time between GDI screen captures in ms (~6 FPS default keeps CPU usage near zero).</summary>
    public int CaptureIntervalMs { get; set; } = 165;
    /// <summary>Exponential transition time constant in ms (higher = silkier cinematic glide).</summary>
    public double TransitionTauMs { get; set; } = 210.0;
    public int MinChangeThreshold { get; set; } = 4;

    /// <summary>
    /// Advances the smooth ambient state. Captures the screen only every <see cref="CaptureIntervalMs"/>
    /// and glides smoothly toward the target colors on intermediate frames.
    /// <paramref name="changedSignificantly"/> is false once settled on a static screen.
    /// </summary>
    public bool TrySampleZones(Color[] destination, out bool changedSignificantly)
    {
        changedSignificantly = false;
        if (_disposed || destination is not { Length: >= 4 }) return false;

        long now = Stopwatch.GetTimestamp();
        bool needCapture = !_hasTarget
            || Stopwatch.GetElapsedTime(_lastCaptureTicks, now).TotalMilliseconds >= Math.Max(60, CaptureIntervalMs);

        if (needCapture)
        {
            if (CaptureScreenToBuffer())
            {
                ComputeOverlappingZoneColorsFromBgra(_pixelBuffer, SampleWidth, SampleHeight, _targetZones, SaturationBoost);
                _hasTarget = true;
                _lastCaptureTicks = now;
            }
            else if (!_hasTarget)
            {
                return false;
            }
        }

        double dtMs = _lastStepTicks > 0
            ? Math.Clamp(Stopwatch.GetElapsedTime(_lastStepTicks, now).TotalMilliseconds, 8.0, 400.0)
            : 33.0;
        _lastStepTicks = now;

        if (!_hasCurrent)
        {
            for (int z = 0; z < 4; z++)
            {
                _curR[z] = _targetZones[z].R;
                _curG[z] = _targetZones[z].G;
                _curB[z] = _targetZones[z].B;
                destination[z] = _targetZones[z];
            }
            _hasCurrent = true;
        }
        else
        {
            double alpha = 1.0 - Math.Exp(-dtMs / Math.Max(40.0, TransitionTauMs));
            for (int z = 0; z < 4; z++)
            {
                _curR[z] += (_targetZones[z].R - _curR[z]) * alpha;
                _curG[z] += (_targetZones[z].G - _curG[z]) * alpha;
                _curB[z] += (_targetZones[z].B - _curB[z]) * alpha;

                // Snap cleanly when within 0.6 units so static screens settle completely.
                if (Math.Abs(_targetZones[z].R - _curR[z]) < 0.6) _curR[z] = _targetZones[z].R;
                if (Math.Abs(_targetZones[z].G - _curG[z]) < 0.6) _curG[z] = _targetZones[z].G;
                if (Math.Abs(_targetZones[z].B - _curB[z]) < 0.6) _curB[z] = _targetZones[z].B;

                destination[z] = Color.FromArgb(
                    Math.Clamp((int)Math.Round(_curR[z]), 0, 255),
                    Math.Clamp((int)Math.Round(_curG[z]), 0, 255),
                    Math.Clamp((int)Math.Round(_curB[z]), 0, 255));
            }
        }

        changedSignificantly = !_hasEmitted || ExceedsThreshold(_lastEmitted, destination, MinChangeThreshold);
        if (changedSignificantly)
        {
            Array.Copy(destination, _lastEmitted, 4);
            _hasEmitted = true;
        }

        return true;
    }

    /// <summary>
    /// Samples the latest captured screen buffer into <paramref name="columnCount"/> columns
    /// for per-key RGB keyboards (e.g. 16-22 key columns) with smooth spatial blending.
    /// </summary>
    public bool TrySamplePerKeyColumns(Span<Color> destination)
    {
        if (_disposed || destination.Length == 0) return false;
        long now = Stopwatch.GetTimestamp();
        if (!_hasTarget || Stopwatch.GetElapsedTime(_lastCaptureTicks, now).TotalMilliseconds >= Math.Max(60, CaptureIntervalMs))
        {
            if (!CaptureScreenToBuffer() && !_hasTarget) return false;
            _hasTarget = true;
            _lastCaptureTicks = now;
        }
        ComputeColumnColorsFromBgra(_pixelBuffer, SampleWidth, SampleHeight, destination, SaturationBoost);
        return true;
    }

    private bool CaptureScreenToBuffer()
    {
        int screenW = GetSystemMetrics(SM_CXSCREEN);
        int screenH = GetSystemMetrics(SM_CYSCREEN);
        if (screenW <= 0 || screenH <= 0) return false;
        if (!EnsureSurface()) return false;

        // Crop 12% top and bottom to ignore black letterbox bars / taskbar / title bars.
        int cropY = (int)(screenH * 0.12);
        int cropH = Math.Max(1, screenH - cropY * 2);

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            if (!StretchBlt(_memDc, 0, 0, SampleWidth, SampleHeight, screenDc, 0, cropY, screenW, cropH, SRCCOPY))
                return false;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        Marshal.Copy(_dibBits, _pixelBuffer, 0, _pixelBuffer.Length);
        return true;
    }

    /// <summary>
    /// Computes 4 overlapping cosine-weighted horizontal zones so adjacent zones blend organically
    /// instead of forming 4 hard vertical bands, giving 4-zone keyboards a fluid panoramic feel.
    /// </summary>
    public static void ComputeOverlappingZoneColorsFromBgra(
        ReadOnlySpan<byte> bgra,
        int width,
        int height,
        Span<Color> destination,
        double saturationBoost = 1.45)
    {
        if (width < 4 || height <= 0 || bgra.Length < width * height * 4 || destination.Length < 4)
            return;

        // Zone centers across [0..1]: 0.125, 0.375, 0.625, 0.875 with half-width 0.28 (~35% neighbor overlap).
        ReadOnlySpan<double> centers = stackalloc double[] { 0.125, 0.375, 0.625, 0.875 };
        const double halfSpan = 0.28;

        for (int z = 0; z < 4; z++)
        {
            double sumR = 0, sumG = 0, sumB = 0, weightSum = 0;
            for (int x = 0; x < width; x++)
            {
                double nx = (x + 0.5) / width;
                double dist = Math.Abs(nx - centers[z]);
                if (dist >= halfSpan) continue;
                // Smooth raised-cosine weight peaks at zone center and tapers gracefully into neighbors.
                double wx = 0.5 * (1.0 + Math.Cos(Math.PI * dist / halfSpan));
                if (wx <= 0.001) continue;

                for (int y = 0; y < height; y++)
                {
                    int idx = (y * width + x) * 4;
                    double b = bgra[idx];
                    double g = bgra[idx + 1];
                    double r = bgra[idx + 2];

                    // Subtle luminance/chroma preference so colorful highlights stand out over dark shadows.
                    double maxC = Math.Max(r, Math.Max(g, b));
                    double minC = Math.Min(r, Math.Min(g, b));
                    double chromaWeight = 1.0 + ((maxC - minC) / 255.0) * 0.6;
                    double w = wx * chromaWeight;

                    sumR += r * w;
                    sumG += g * w;
                    sumB += b * w;
                    weightSum += w;
                }
            }

            if (weightSum <= 0.0001)
            {
                destination[z] = Color.Black;
                continue;
            }

            destination[z] = ApplyVividGrading(sumR / weightSum, sumG / weightSum, sumB / weightSum, saturationBoost);
        }
    }

    /// <summary>
    /// Exact non-overlapping 4-strip zone computation (kept for deterministic tests and pure strip sampling).
    /// </summary>
    public static void ComputeZoneColorsFromBgra(
        ReadOnlySpan<byte> bgra,
        int width,
        int height,
        Span<Color> destination,
        double saturationBoost = 1.35)
    {
        if (width < 4 || height <= 0 || bgra.Length < width * height * 4 || destination.Length < 4)
            return;

        ComputeColumnColorsFromBgra(bgra, width, height, destination[..4], saturationBoost);
    }

    /// <summary>
    /// Maps a BGRA frame into an arbitrary number of horizontal columns (works for both 4-zone and per-key keyboards).
    /// </summary>
    public static void ComputeColumnColorsFromBgra(
        ReadOnlySpan<byte> bgra,
        int width,
        int height,
        Span<Color> destination,
        double saturationBoost = 1.35)
    {
        int cols = destination.Length;
        if (cols <= 0 || width <= 0 || height <= 0 || bgra.Length < width * height * 4)
            return;

        for (int c = 0; c < cols; c++)
        {
            int xStart = (int)Math.Floor(c * (double)width / cols);
            int xEnd = Math.Max(xStart + 1, (int)Math.Ceiling((c + 1) * (double)width / cols));
            xEnd = Math.Min(width, xEnd);

            long sumR = 0, sumG = 0, sumB = 0;
            int count = 0;
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width * 4;
                for (int x = xStart; x < xEnd; x++)
                {
                    int idx = rowOffset + x * 4;
                    sumB += bgra[idx];
                    sumG += bgra[idx + 1];
                    sumR += bgra[idx + 2];
                    count++;
                }
            }

            destination[c] = count == 0
                ? Color.Black
                : ApplyVividGrading(sumR / (double)count, sumG / (double)count, sumB / (double)count, saturationBoost);
        }
    }

    private static Color ApplyVividGrading(double r, double g, double b, double saturationBoost)
    {
        double gray = 0.299 * r + 0.587 * g + 0.114 * b;
        r = gray + (r - gray) * saturationBoost;
        g = gray + (g - gray) * saturationBoost;
        b = gray + (b - gray) * saturationBoost;

        return Color.FromArgb(
            Math.Clamp((int)Math.Round(r), 0, 255),
            Math.Clamp((int)Math.Round(g), 0, 255),
            Math.Clamp((int)Math.Round(b), 0, 255));
    }

    internal static bool ExceedsThreshold(ReadOnlySpan<Color> previous, ReadOnlySpan<Color> current, int threshold)
    {
        for (int i = 0; i < 4; i++)
        {
            int diff = Math.Abs(previous[i].R - current[i].R)
                + Math.Abs(previous[i].G - current[i].G)
                + Math.Abs(previous[i].B - current[i].B);
            if (diff >= threshold)
                return true;
        }
        return false;
    }

    private bool EnsureSurface()
    {
        if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _dibBits != IntPtr.Zero)
            return true;

        _memDc = CreateCompatibleDC(IntPtr.Zero);
        if (_memDc == IntPtr.Zero) return false;
        SetStretchBltMode(_memDc, HALFTONE);

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = SampleWidth,
                biHeight = -SampleHeight,
                biPlanes = 1,
                biBitCount = 32
            }
        };

        _dibBitmap = CreateDIBSection(_memDc, ref bmi, DIB_RGB_COLORS, out _dibBits, IntPtr.Zero, 0);
        if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
        {
            if (_dibBitmap != IntPtr.Zero)
            {
                DeleteObject(_dibBitmap);
                _dibBitmap = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
            return false;
        }

        _oldBitmap = SelectObject(_memDc, _dibBitmap);
        return true;
    }

    ~ScreenAmbientSampler() => Dispose(disposing: false);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (_memDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero) SelectObject(_memDc, _oldBitmap);
            if (_dibBitmap != IntPtr.Zero) DeleteObject(_dibBitmap);
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
            _dibBitmap = IntPtr.Zero;
            _oldBitmap = IntPtr.Zero;
            _dibBits = IntPtr.Zero;
        }
        else if (_dibBitmap != IntPtr.Zero)
        {
            DeleteObject(_dibBitmap);
            _dibBitmap = IntPtr.Zero;
            _dibBits = IntPtr.Zero;
        }
    }
}
