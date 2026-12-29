using System.Runtime.InteropServices;
using System.Text.Json;

namespace NitroController.Mode;

/// <summary>Highest CPU frequency in MHz per power source; 0 is no limit. Hybrid CPUs have a second value for P-cores.</summary>
public readonly record struct CpuFrequencyLimits(uint Ac, uint Dc, uint AcPerformance, uint DcPerformance)
{
    /// <summary>What is written for a cap: a lower limit that was already set stays.</summary>
    public CpuFrequencyLimits CappedAt(uint mhz) =>
        new(Cap(Ac, mhz), Cap(Dc, mhz), Cap(AcPerformance, mhz), Cap(DcPerformance, mhz));

    private static uint Cap(uint value, uint mhz) => value == 0 ? mhz : Math.Min(value, mhz);
}

/// <summary>The Windows values from before the cap, kept on disk so that a crash cannot leave the CPU slowed down.</summary>
public sealed record CpuFrequencyBackup(Guid Scheme, CpuFrequencyLimits Before, uint AppliedMhz);

public interface ICpuFrequencyPolicy
{
    Guid? ActiveScheme();
    CpuFrequencyLimits? Read(Guid scheme);
    bool Write(Guid scheme, CpuFrequencyLimits limits);
}

/// <summary>Limits the CPU frequency through the Windows power plan and puts the earlier values back afterwards.</summary>
public sealed class CpuFrequencyCap(ICpuFrequencyPolicy policy, string backupPath)
{
    public const int MinMhz = 1000;
    public const int MaxMhz = 6000;
    private readonly object _gate = new();

    /// <summary>Null, 0 and values that make no sense all mean no limit.</summary>
    public static int? Normalize(int? mhz) => mhz is >= MinMhz and <= MaxMhz ? mhz : null;

    public bool Apply(int? requestedMhz)
    {
        lock (_gate)
        {
            try
            {
                var backup = LoadBackup();
                if (Normalize(requestedMhz) is not int mhz) return backup is null || Restore(backup);
                if (policy.ActiveScheme() is not Guid scheme) return false;
                if (backup is not null)
                {
                    if (backup.Scheme == scheme && backup.AppliedMhz == mhz && policy.Read(scheme) == backup.Before.CappedAt((uint)mhz))
                        return true;
                    if (!Restore(backup)) return false;
                }
                if (policy.Read(scheme) is not CpuFrequencyLimits before) return false;
                backup = new(scheme, before, (uint)mhz);
                SaveBackup(backup); // Before the write, so there is always something to go back to.
                var capped = before.CappedAt((uint)mhz);
                if (policy.Write(scheme, capped) && policy.Read(scheme) == capped)
                {
                    AppLogger.Log($"[CpuFrequency] Limited to {mhz} MHz.");
                    return true;
                }
                AppLogger.Error($"[CpuFrequency] Windows did not accept {mhz} MHz.");
                Restore(backup);
                return false;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[CpuFrequency] {ex.Message}");
                return false;
            }
        }
    }

    private bool Restore(CpuFrequencyBackup backup)
    {
        if (policy.Read(backup.Scheme) is not CpuFrequencyLimits now)
        {
            // The power plan was deleted together with its values.
            if (policy.ActiveScheme() is Guid active && active != backup.Scheme && policy.Read(active) is not null)
            {
                File.Delete(backupPath);
                return true;
            }
            return false;
        }
        var applied = backup.Before.CappedAt(backup.AppliedMhz);
        // A value changed by hand in the meantime stays as the user set it.
        var restored = new CpuFrequencyLimits(
            now.Ac == applied.Ac ? backup.Before.Ac : now.Ac,
            now.Dc == applied.Dc ? backup.Before.Dc : now.Dc,
            now.AcPerformance == applied.AcPerformance ? backup.Before.AcPerformance : now.AcPerformance,
            now.DcPerformance == applied.DcPerformance ? backup.Before.DcPerformance : now.DcPerformance);
        if (restored != now && !(policy.Write(backup.Scheme, restored) && policy.Read(backup.Scheme) == restored)) return false;
        File.Delete(backupPath);
        AppLogger.Log("[CpuFrequency] Limit removed; the earlier Windows values are back.");
        return true;
    }

    private CpuFrequencyBackup? LoadBackup()
    {
        if (!File.Exists(backupPath)) return null;
        try { return JsonSerializer.Deserialize<CpuFrequencyBackup>(File.ReadAllText(backupPath)); }
        catch (JsonException ex)
        {
            AppLogger.Error($"[CpuFrequency] The saved Windows values are unreadable: {ex.Message}");
            return null;
        }
    }

    private void SaveBackup(CpuFrequencyBackup backup)
    {
        string temporary = backupPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(backup));
        File.Move(temporary, backupPath, overwrite: true);
    }
}

/// <summary>PROCFREQMAX and PROCFREQMAX1 of the Windows power plan.</summary>
public sealed class WindowsCpuFrequencyPolicy : ICpuFrequencyPolicy
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid Maximum = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    private static readonly Guid MaximumPerformanceCores = new("75b0ae3f-bce0-45a7-8c89-c9611c25e101");

    public Guid? ActiveScheme()
    {
        if (PowerGetActiveScheme(0, out nint pointer) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    public CpuFrequencyLimits? Read(Guid scheme) =>
        PowerReadACValueIndex(0, in scheme, in Processor, in Maximum, out uint ac) == 0
        && PowerReadDCValueIndex(0, in scheme, in Processor, in Maximum, out uint dc) == 0
        && PowerReadACValueIndex(0, in scheme, in Processor, in MaximumPerformanceCores, out uint acP) == 0
        && PowerReadDCValueIndex(0, in scheme, in Processor, in MaximumPerformanceCores, out uint dcP) == 0
            ? new(ac, dc, acP, dcP) : null;

    public bool Write(Guid scheme, CpuFrequencyLimits limits) =>
        PowerWriteACValueIndex(0, in scheme, in Processor, in Maximum, limits.Ac) == 0
        && PowerWriteDCValueIndex(0, in scheme, in Processor, in Maximum, limits.Dc) == 0
        && PowerWriteACValueIndex(0, in scheme, in Processor, in MaximumPerformanceCores, limits.AcPerformance) == 0
        && PowerWriteDCValueIndex(0, in scheme, in Processor, in MaximumPerformanceCores, limits.DcPerformance) == 0
        // Never switch to a power plan the user has left in the meantime.
        && (ActiveScheme() != scheme || PowerSetActiveScheme(0, in scheme) == 0);

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint pointer);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
}
