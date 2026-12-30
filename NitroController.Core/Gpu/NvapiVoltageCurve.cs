using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace NitroController.Gpu;

/// <summary>One point of the driver's table: the voltage, the clock it runs at now, and the shift put on it.</summary>
public readonly record struct GpuCurvePoint(int Millivolts, int Mhz, int OffsetMhz);

/// <summary>What is applied on the GPU, whichever program did it. The cap is set only when the curve was flattened.</summary>
public readonly record struct GpuCurveReading(int CoreOffsetMhz, int MemoryOffsetMhz, int? CapMhz, int? CapMillivolts);

/// <summary>
/// Reads the voltage/frequency curve that MSI Afterburner's curve editor sets. The usual clock offsets stay 0 for
/// such an undervolt. Never writes. The caller makes sure the GPU is awake.
/// </summary>
public static class NvapiVoltageCurve
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Read(IntPtr gpu, [In, Out] byte[] buffer);

    private const uint InfoId = 0x507b4b59, StatusId = 0x21537ad4, OffsetsId = 0x23f1b133;
    private const int InfoSize = 0x182c, StatusSize = 0x1c28, OffsetsSize = 0x2420;
    private const int MaskBytes = 32, FirstEntry = 0x44, StatusStride = 28, OffsetsStride = 36, MaxPoints = 255;
    private static readonly object Gate = new();

    public static GpuCurveReading? TryRead(IntPtr gpu)
    {
        if (gpu == IntPtr.Zero) return null;
        lock (Gate)
        {
            try
            {
                // The driver first says which points exist; the other two calls want that mask back.
                if (Call(gpu, InfoId, InfoSize, null) is not { } info ||
                    Call(gpu, StatusId, StatusSize, info) is not { } status ||
                    Call(gpu, OffsetsId, OffsetsSize, info) is not { } offsets) return null;
                return Decode(ReadPoints(info, status, offsets));
            }
            catch (Exception ex)
            {
                AppLogger.Log($"NVAPI voltage curve read failed: {ex.Message}");
                return null;
            }
        }
    }

    private static byte[]? Call(IntPtr gpu, uint id, int size, byte[]? info)
    {
        IntPtr address = Query(id);
        if (address == IntPtr.Zero) return null;
        var buffer = new byte[size];
        BitConverter.TryWriteBytes(buffer.AsSpan(), (uint)size | 0x10000u);
        info?.AsSpan(4, MaskBytes).CopyTo(buffer.AsSpan(4));
        return Marshal.GetDelegateForFunctionPointer<Read>(address)(gpu, buffer) == 0 ? buffer : null;
    }

    internal static List<GpuCurvePoint> ReadPoints(byte[] info, byte[] status, byte[] offsets)
    {
        var points = new List<GpuCurvePoint>();
        for (int i = 0; i < MaxPoints; i++)
        {
            if ((info[4 + i / 8] & (1 << (i % 8))) == 0) continue;
            int entry = FirstEntry + i * StatusStride;
            points.Add(new(BitConverter.ToInt32(status, entry + 8) / 1000, BitConverter.ToInt32(status, entry + 4) / 1000,
                BitConverter.ToInt32(offsets, FirstEntry + i * OffsetsStride + 20) / 1000));
        }
        return points;
    }

    /// <summary>The core points come first, with rising voltage. The memory clocks follow at one lower voltage.</summary>
    internal static GpuCurveReading? Decode(IReadOnlyList<GpuCurvePoint> points)
    {
        int coreCount = 1;
        while (coreCount < points.Count && points[coreCount].Millivolts > points[coreCount - 1].Millivolts) coreCount++;
        // Anything else is a layout this code does not know, and a wrong value is worse than none.
        if (coreCount < 10 || points[0].Millivolts <= 0 || points[0].Mhz <= 0) return null;

        var core = points.Take(coreCount).ToList();
        var memory = points.Skip(coreCount).OrderByDescending(p => p.Mhz).Cast<GpuCurvePoint?>().FirstOrDefault();
        int memoryOffset = memory?.OffsetMhz ?? 0;

        int top = core.Max(p => p.Mhz);
        int cap = core.FindIndex(p => p.Mhz == top);
        // A stock curve is flat at its end too; only one held down past the cap was flattened on purpose.
        bool flattened = cap < coreCount - 1 && core[^1].OffsetMhz < core[cap].OffsetMhz;
        return flattened
            ? new(core[cap].OffsetMhz, memoryOffset, top, core[cap].Millivolts)
            : new(core[cap].OffsetMhz, memoryOffset, null, null);
    }
}
