using System;
using System.Runtime.InteropServices;

namespace NitroController.Core.Battery;

/// <summary>
/// Configures Windows "Hibernate after X minutes on battery" (Modern Standby anti-drain protection)
/// via powrprof.dll without spawning external processes.
/// </summary>
public static class BatteryHibernateService
{
    public const int MinHibernateMinutes = 5;
    public const int MaxHibernateMinutes = 240;

    private static readonly Guid SleepSubgroupGuid = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid HibernateIdleGuid = new("9d7815a6-7ee4-497e-8888-515a05f02364");

    /// <summary>
    /// Normalizes a requested hibernate timeout in minutes: 0 disables (Windows default / never),
    /// positive values are clamped to [5, 240] minutes.
    /// </summary>
    public static int NormalizeMinutes(int minutes)
    {
        if (minutes <= 0) return 0;
        return Math.Clamp(minutes, MinHibernateMinutes, MaxHibernateMinutes);
    }

    public static uint MinutesToSeconds(int minutes)
    {
        int normalized = NormalizeMinutes(minutes);
        return (uint)(normalized * 60);
    }

    /// <summary>
    /// Applies the battery (DC) hibernate-after-sleep timeout to the active Windows power scheme.
    /// </summary>
    public static bool TrySetBatteryHibernateAfterMinutes(int minutes, out string? error)
    {
        error = null;
        if (NitroController.Mode.WindowsPowerPlans.WritesBlocked) return true;
        int normalized = NormalizeMinutes(minutes);
        uint seconds = (uint)(normalized * 60);
        IntPtr activeSchemePtr = IntPtr.Zero;

        try
        {
            uint getStatus = PowerGetActiveScheme(IntPtr.Zero, out activeSchemePtr);
            if (getStatus != 0 || activeSchemePtr == IntPtr.Zero)
            {
                error = $"PowerGetActiveScheme failed (0x{getStatus:X8}).";
                return false;
            }

            Guid activeScheme = Marshal.PtrToStructure<Guid>(activeSchemePtr);
            Guid sleepSub = SleepSubgroupGuid;
            Guid hibernateSetting = HibernateIdleGuid;

            uint writeStatus = PowerWriteDCValueIndex(
                IntPtr.Zero,
                in activeScheme,
                in sleepSub,
                in hibernateSetting,
                seconds);

            if (writeStatus != 0)
            {
                error = $"PowerWriteDCValueIndex failed (0x{writeStatus:X8}).";
                return false;
            }

            uint applyStatus = PowerSetActiveScheme(IntPtr.Zero, in activeScheme);
            if (applyStatus != 0)
            {
                error = $"PowerSetActiveScheme failed (0x{applyStatus:X8}).";
                return false;
            }

            NitroController.AppLogger.Log($"BatteryHibernate: DC hibernate-after-sleep set to {(normalized == 0 ? "Off (0s)" : $"{normalized} min ({seconds}s)")}.");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (activeSchemePtr != IntPtr.Zero)
                LocalFree(activeSchemePtr);
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteDCValueIndex(
        IntPtr rootPowerKey,
        in Guid schemeGuid,
        in Guid subGroupOfPowerSettingsGuid,
        in Guid powerSettingGuid,
        uint dcValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, in Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
