using System;

namespace NitroController.Core.Hardware;

/// <summary>
/// Controls kernel-driver isolation policy for anti-cheat compatibility.
/// When enabled, Nitro-Controller runs in pure userspace mode (WMI/HID/NVAPI/OS APIs only)
/// and refuses to load or initialize PawnIO or Direct-EC MMIO kernel drivers.
/// </summary>
public static class HardwareSecurityPolicy
{
    private static volatile bool _antiCheatSafeMode;

    public static bool IsAntiCheatSafeMode
    {
        get => _antiCheatSafeMode;
        set => _antiCheatSafeMode = value;
    }

    public static event Action<bool>? AntiCheatSafeModeChanged;

    public static void SetAntiCheatSafeMode(bool enabled)
    {
        _antiCheatSafeMode = enabled;
        AppLogger.Log($"[AutoAdapt] Anti-Cheat Safe Mode (Pure Userspace) = {enabled}");
        AntiCheatSafeModeChanged?.Invoke(enabled);
    }
}
