using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace NitroController.Helpers;

/// <summary>
/// Tells whether a display outside the laptop is on. Counting displays is not enough: with the lid closed the external
/// one is the only one left, and a duplicated desktop counts as one.
/// </summary>
public static class ExternalDisplay
{
    private const uint OnlyActivePaths = 2;
    private const int PathSize = 72;             // sizeof(DISPLAYCONFIG_PATH_INFO)
    private const int ModeSize = 64;             // sizeof(DISPLAYCONFIG_MODE_INFO)
    private const int SourceModeIndexOffset = 12;
    private const int OutputTechnologyOffset = 36;
    private const int SourcePositionOffset = 28; // after the 16 byte header, width, height and pixel format

    /// <summary>Null when Windows gives no answer.</summary>
    public static bool? IsConnected() =>
        TryQuery(out byte[] paths, out int count, out _) ? HasExternalPath(paths, count) : null;

    /// <summary>Whether the primary display is a monitor and not the laptop's own panel. Null when Windows gives no answer.</summary>
    public static bool? IsPrimary() =>
        TryQuery(out byte[] paths, out int count, out byte[] modes) ? IsPrimaryExternal(paths, count, modes) : null;

    private static bool TryQuery(out byte[] pathInfo, out int count, out byte[] modeInfo)
    {
        pathInfo = modeInfo = [];
        count = 0;
        if (GetDisplayConfigBufferSizes(OnlyActivePaths, out uint paths, out uint modes) != 0) return false;
        pathInfo = new byte[paths * PathSize];
        modeInfo = new byte[modes * ModeSize];
        if (QueryDisplayConfig(OnlyActivePaths, ref paths, pathInfo, ref modes, modeInfo, IntPtr.Zero) != 0) return false;
        count = (int)paths;
        return true;
    }

    /// <summary>The primary display starts at 0,0. A duplicated one is the panel's too, so any own panel there decides.</summary>
    internal static bool? IsPrimaryExternal(ReadOnlySpan<byte> pathInfo, int count, ReadOnlySpan<byte> modeInfo)
    {
        bool? external = null;
        for (int i = 0; i < count; i++)
        {
            var path = pathInfo.Slice(i * PathSize, PathSize);
            uint mode = BinaryPrimitives.ReadUInt32LittleEndian(path[SourceModeIndexOffset..]);
            if (mode >= modeInfo.Length / ModeSize) continue;
            var position = modeInfo.Slice((int)mode * ModeSize + SourcePositionOffset, 8);
            if (BinaryPrimitives.ReadInt64LittleEndian(position) != 0) continue;
            if (!IsExternal(BinaryPrimitives.ReadUInt32LittleEndian(path[OutputTechnologyOffset..]))) return false;
            external = true;
        }
        return external;
    }

    internal static bool HasExternalPath(ReadOnlySpan<byte> pathInfo, int count)
    {
        for (int i = 0; i < count; i++)
            if (IsExternal(BinaryPrimitives.ReadUInt32LittleEndian(pathInfo[(i * PathSize + OutputTechnologyOffset)..]))) return true;
        return false;
    }

    /// <summary>LVDS, embedded DisplayPort, embedded UDI and "internal" are the laptop's own panel; 17 is a virtual display.</summary>
    internal static bool IsExternal(uint outputTechnology) => outputTechnology is not (6 or 11 or 13 or 17 or 0x80000000);

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] byte[] paths, ref uint modeCount, [Out] byte[] modes, IntPtr topology);
}
