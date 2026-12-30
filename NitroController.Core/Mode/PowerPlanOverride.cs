using System.Runtime.InteropServices;
using System.Text.Json;

namespace NitroController.Mode;

/// <summary>A fixed list of values in a Windows power plan, always read and written together.</summary>
public interface IPowerPlanValues
{
    Guid? ActiveScheme();
    uint[]? Read(Guid scheme);
    bool Write(Guid scheme, uint[] values);
}

/// <summary>The values from before the change, kept on disk so that a crash cannot leave the change behind.</summary>
public sealed record PowerPlanBackup(Guid Scheme, uint[] Before, uint[] Applied);

/// <summary>Changes values of the active power plan for as long as the app needs it and puts the earlier ones back.</summary>
public sealed class PowerPlanOverride(IPowerPlanValues plan, string backupPath, string name)
{
    private readonly object _gate = new();

    /// <param name="change">Turns the earlier values into the wanted ones; null puts the earlier ones back.</param>
    public bool Apply(Func<uint[], uint[]>? change)
    {
        lock (_gate)
        {
            try
            {
                var backup = LoadBackup();
                if (change is null) return backup is null || Restore(backup);
                if (plan.ActiveScheme() is not Guid scheme) return false;
                if (backup is not null)
                {
                    if (backup.Scheme == scheme && change(backup.Before).SequenceEqual(backup.Applied)
                        && plan.Read(scheme) is { } live && live.SequenceEqual(backup.Applied)) return true;
                    if (!Restore(backup)) return false;
                }
                if (plan.Read(scheme) is not { } before) return false;
                uint[] wanted = change(before);
                if (wanted.SequenceEqual(before)) return true;
                backup = new(scheme, before, wanted);
                SaveBackup(backup); // Before the write, so there is always something to go back to.
                if (plan.Write(scheme, wanted) && plan.Read(scheme) is { } written && written.SequenceEqual(wanted))
                {
                    AppLogger.Log($"[{name}] {string.Join('/', before)} -> {string.Join('/', wanted)}.");
                    return true;
                }
                AppLogger.Error($"[{name}] Windows did not accept {string.Join('/', wanted)}.");
                Restore(backup);
                return false;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[{name}] {ex.Message}");
                return false;
            }
        }
    }

    private bool Restore(PowerPlanBackup backup)
    {
        if (plan.Read(backup.Scheme) is not { } now)
        {
            // The power plan was deleted together with its values.
            if (plan.ActiveScheme() is Guid active && active != backup.Scheme && plan.Read(active) is not null)
            {
                File.Delete(backupPath);
                return true;
            }
            return false;
        }
        // A value changed by hand in the meantime stays as the user set it.
        uint[] restored = [.. now.Select((value, i) => value == backup.Applied[i] ? backup.Before[i] : value)];
        if (!restored.SequenceEqual(now)
            && !(plan.Write(backup.Scheme, restored) && plan.Read(backup.Scheme) is { } written && written.SequenceEqual(restored)))
            return false;
        File.Delete(backupPath);
        AppLogger.Log($"[{name}] The earlier Windows values are back.");
        return true;
    }

    private PowerPlanBackup? LoadBackup()
    {
        if (!File.Exists(backupPath)) return null;
        try
        {
            var backup = JsonSerializer.Deserialize<PowerPlanBackup>(File.ReadAllText(backupPath));
            if (backup is { Before: not null, Applied: not null } && backup.Before.Length == backup.Applied.Length) return backup;
        }
        catch (JsonException ex) { AppLogger.Error($"[{name}] {ex.Message}"); }
        AppLogger.Error($"[{name}] The saved Windows values are unreadable.");
        return null;
    }

    private void SaveBackup(PowerPlanBackup backup)
    {
        string temporary = backupPath + ".tmp";
        using (var file = File.Create(temporary))
        {
            JsonSerializer.Serialize(file, backup);
            file.Flush(flushToDisk: true); // A power cut must not leave the change without its backup.
        }
        File.Move(temporary, backupPath, overwrite: true);
    }
}

/// <summary>Processor settings of the Windows power plan, each for the charger (AC) or the battery (DC).</summary>
public sealed class WindowsProcessorPlan(params (Guid Setting, bool Battery)[] settings) : IPowerPlanValues
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");

    public Guid? ActiveScheme()
    {
        if (PowerGetActiveScheme(0, out nint pointer) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    public uint[]? Read(Guid scheme)
    {
        var values = new uint[settings.Length];
        for (int i = 0; i < values.Length; i++)
        {
            Guid setting = settings[i].Setting;
            uint error = settings[i].Battery
                ? PowerReadDCValueIndex(0, in scheme, in Processor, in setting, out values[i])
                : PowerReadACValueIndex(0, in scheme, in Processor, in setting, out values[i]);
            if (error != 0) return null;
        }
        return values;
    }

    public bool Write(Guid scheme, uint[] values)
    {
        if (WindowsPowerPlans.WritesBlocked) return true;
        for (int i = 0; i < settings.Length; i++)
        {
            Guid setting = settings[i].Setting;
            uint error = settings[i].Battery
                ? PowerWriteDCValueIndex(0, in scheme, in Processor, in setting, values[i])
                : PowerWriteACValueIndex(0, in scheme, in Processor, in setting, values[i]);
            if (error != 0) return false;
        }
        // Never switch to a power plan the user has left in the meantime.
        return ActiveScheme() != scheme || PowerSetActiveScheme(0, in scheme) == 0;
    }

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint pointer);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
}
