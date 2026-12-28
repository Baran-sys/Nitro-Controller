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
    private const int OutputTechnologyOffset = 36;

    /// <summary>Null when Windows gives no answer.</summary>
    public static bool? IsConnected()
    {
        if (GetDisplayConfigBufferSizes(OnlyActivePaths, out uint paths, out uint modes) != 0) return null;
        var pathInfo = new byte[paths * PathSize];
        var modeInfo = new byte[modes * ModeSize];
        if (QueryDisplayConfig(OnlyActivePaths, ref paths, pathInfo, ref modes, modeInfo, IntPtr.Zero) != 0) return null;
        return HasExternalPath(pathInfo, (int)paths);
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
