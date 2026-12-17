using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace PreySense.Rgb;

/// <summary>
/// Captures the primary display downscaled to 32x8 via GDI StretchBlt (zero dGPU wake,
/// ~0.3 ms/frame) and computes 4 horizontal ambient zone colors with saturation boost
/// and frame-change suppression so static screens emit zero redundant keyboard writes.
/// </summary>
public sealed class ScreenAmbientSampler : IDisposable
{
    private const int SampleWidth = 32;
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
    private readonly Color[] _smoothed = { Color.Black, Color.Black, Color.Black, Color.Black };
    private readonly Color[] _lastEmitted = new Color[4];
    private bool _hasSmoothed;
    private bool _hasEmitted;
    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _dibBits;
    private bool _disposed;

    public double SaturationBoost { get; set; } = 1.35;
    public double SmoothingAlpha { get; set; } = 0.45;
    public int MinChangeThreshold { get; set; } = 6;

    /// <summary>
    /// Samples the primary screen into 4 zone colors. Returns true when sampling succeeded;
    /// <paramref name="changedSignificantly"/> is false if colors stayed within <see cref="MinChangeThreshold"/>.
    /// </summary>
    public bool TrySampleZones(Color[] destination, out bool changedSignificantly)
    {
        changedSignificantly = false;
        if (_disposed || destination is not { Length: >= 4 }) return false;

        int screenW = GetSystemMetrics(SM_CXSCREEN);
        int screenH = GetSystemMetrics(SM_CYSCREEN);
        if (screenW <= 0 || screenH <= 0) return false;

        if (!EnsureSurface()) return false;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            if (!StretchBlt(_memDc, 0, 0, SampleWidth, SampleHeight, screenDc, 0, 0, screenW, screenH, SRCCOPY))
                return false;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        Marshal.Copy(_dibBits, _pixelBuffer, 0, _pixelBuffer.Length);
        ComputeZoneColorsFromBgra(_pixelBuffer, SampleWidth, SampleHeight, destination, SaturationBoost);

        // Temporal smoothing to avoid jarring flicker during rapid video cuts.
        if (_hasSmoothed)
        {
            double a = Math.Clamp(SmoothingAlpha, 0.1, 1.0);
            for (int z = 0; z < 4; z++)
            {
                int r = (int)Math.Round(_smoothed[z].R * (1.0 - a) + destination[z].R * a);
                int g = (int)Math.Round(_smoothed[z].G * (1.0 - a) + destination[z].G * a);
                int b = (int)Math.Round(_smoothed[z].B * (1.0 - a) + destination[z].B * a);
                destination[z] = Color.FromArgb(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
                _smoothed[z] = destination[z];
            }
        }
        else
        {
            Array.Copy(destination, _smoothed, 4);
            _hasSmoothed = true;
        }

        changedSignificantly = !_hasEmitted || ExceedsThreshold(_lastEmitted, destination, MinChangeThreshold);
        if (changedSignificantly)
        {
            Array.Copy(destination, _lastEmitted, 4);
            _hasEmitted = true;
        }

        return true;
    }

    public static void ComputeZoneColorsFromBgra(
        ReadOnlySpan<byte> bgra,
        int width,
        int height,
        Span<Color> destination,
        double saturationBoost = 1.35)
    {
        if (width < 4 || height <= 0 || bgra.Length < width * height * 4 || destination.Length < 4)
            return;

        int stripWidth = width / 4;
        for (int z = 0; z < 4; z++)
        {
            int xStart = z * stripWidth;
            int xEnd = z == 3 ? width : (z + 1) * stripWidth;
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

            if (count == 0)
            {
                destination[z] = Color.Black;
                continue;
            }

            double r = sumR / (double)count;
            double g = sumG / (double)count;
            double b = sumB / (double)count;

            // Gentle saturation boost makes keyboard LEDs look vivid rather than washed-out white.
            double gray = 0.299 * r + 0.587 * g + 0.114 * b;
            r = gray + (r - gray) * saturationBoost;
            g = gray + (g - gray) * saturationBoost;
            b = gray + (b - gray) * saturationBoost;

            destination[z] = Color.FromArgb(
                Math.Clamp((int)Math.Round(r), 0, 255),
                Math.Clamp((int)Math.Round(g), 0, 255),
                Math.Clamp((int)Math.Round(b), 0, 255));
        }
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
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
            return false;
        }

        _oldBitmap = SelectObject(_memDc, _dibBitmap);
        return true;
    }

    public void Dispose()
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
    }
}
