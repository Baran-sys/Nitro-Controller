using System;
using System.Collections.Generic;
using System.Linq;

namespace NitroController.Core.Diagnostics;

/// <summary>
/// Finds an enabled scheduled task that starts MSI Afterburner. With "/s" it applies its saved clocks and closes
/// again, so it sets the GPU although it is never among the running programs.
/// </summary>
internal static class ScheduledAfterburner
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly object Gate = new();
    private static DateTime _lastScanUtc = DateTime.MinValue;
    private static bool _found;

    /// <summary>Test hook: the definitions of the enabled tasks.</summary>
    internal static Func<IEnumerable<string>>? TaskXmlProvider { get; set; }

    public static bool Exists()
    {
        if (TaskXmlProvider is not null) return TaskXmlProvider().Any(StartsAfterburner);
        // A test that lists its own programs must not depend on the tasks of this computer.
        if (ExternalMonitorDetector.ProcessNameProvider is not null) return false;
        lock (Gate)
        {
            if (DateTime.UtcNow - _lastScanUtc < CacheTtl) return _found;
            _lastScanUtc = DateTime.UtcNow;
            try { _found = ReadEnabledTasks().Any(StartsAfterburner); }
            catch (Exception ex) { AppLogger.Log($"[ExternalTuning] Scheduled tasks could not be read: {ex.Message}"); }
            return _found;
        }
    }

    /// <summary>Looks only at what the task runs: a name or description that mentions the program does not count.</summary>
    internal static bool StartsAfterburner(string taskXml)
    {
        int actions = taskXml.IndexOf("<Actions", StringComparison.OrdinalIgnoreCase);
        return actions >= 0 && taskXml.IndexOf(ExternalTuningLock.AfterburnerProcess + ".exe", actions, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static List<string> ReadEnabledTasks()
    {
        var found = new List<string>();
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type || Activator.CreateInstance(type) is not { } service)
            return found;
        dynamic scheduler = service;
        scheduler.Connect();
        Collect(scheduler.GetFolder("\\"), found);
        return found;
    }

    private static void Collect(dynamic folder, List<string> found)
    {
        const int includeHidden = 1;
        foreach (dynamic task in folder.GetTasks(includeHidden))
        {
            // One unreadable task must not hide the others.
            try { if ((bool)task.Enabled) found.Add((string)task.Xml); }
            catch (Exception ex) { AppLogger.Log($"[ExternalTuning] A scheduled task could not be read: {ex.Message}"); }
        }
        foreach (dynamic child in folder.GetFolders(0))
        {
            // Windows' own tasks: hundreds of them, and none starts another program's tuning tool.
            if (!string.Equals((string)child.Path, "\\Microsoft", StringComparison.OrdinalIgnoreCase)) Collect(child, found);
        }
    }
}
