using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace NitroController.Core.Diagnostics;

/// <summary>
/// Finds an enabled scheduled task that starts MSI Afterburner. With "/s" it applies its saved clocks and closes
/// again, so it sets the GPU although it is never among the running programs.
/// </summary>
internal static partial class ScheduledAfterburner
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly object Gate = new();
    private static DateTime _lastScanUtc = DateTime.MinValue;
    private static List<string> _starting = [];

    /// <summary>Test hook: the definitions of the enabled tasks.</summary>
    internal static Func<IEnumerable<string>>? TaskXmlProvider { get; set; }

    public static bool Exists() => StartingTasks().Count > 0;

    /// <summary>The installed program, so it can be opened while it is closed. Null when it is nowhere to be found.</summary>
    public static string? FindProgram()
    {
        string usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "MSI Afterburner", ExternalTuningLock.AfterburnerProcess + ".exe");
        return StartingTasks().Select(ProgramPath).Append(usual).FirstOrDefault(File.Exists);
    }

    internal static string? ProgramPath(string taskXml)
    {
        int actions = taskXml.IndexOf("<Actions", StringComparison.OrdinalIgnoreCase);
        if (actions < 0) return null;
        var match = AfterburnerPath().Match(Environment.ExpandEnvironmentVariables(WebUtility.HtmlDecode(taskXml[actions..])));
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex(@"[A-Z]:\\[^""<>|*?\r\n]*?MSIAfterburner\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AfterburnerPath();

    private static List<string> StartingTasks()
    {
        if (TaskXmlProvider is not null) return TaskXmlProvider().Where(StartsAfterburner).ToList();
        // A test that lists its own programs must not depend on the tasks of this computer.
        if (ExternalMonitorDetector.ProcessNameProvider is not null) return [];
        lock (Gate)
        {
            if (DateTime.UtcNow - _lastScanUtc < CacheTtl) return _starting;
            _lastScanUtc = DateTime.UtcNow;
            try { _starting = ReadEnabledTasks().Where(StartsAfterburner).ToList(); }
            catch (Exception ex) { AppLogger.Log($"[ExternalTuning] Scheduled tasks could not be read: {ex.Message}"); }
            return _starting;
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
