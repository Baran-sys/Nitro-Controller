using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace NitroController.Core.Diagnostics;

/// <summary>
/// Detects running third-party hardware monitoring / EC polling tools that can contend
/// with Acer WMI/EC sensor reads or hold MSR/MMIO locks.
/// </summary>
public static class ExternalMonitorDetector
{
    private static readonly string[] KnownContendingProcesses =
    [
        "HWiNFO64",
        "HWiNFO32",
        "ThrottleStop",
        "LibreHardwareMonitor",
        "OpenHardwareMonitor",
        "HWMonitor",
        "HWMonitorPro",
        "AIDA64",
        "FanControl",
        "PredatorSense",
        "NitroSense"
    ];

    private static readonly object Gate = new();
    private static DateTime _lastScanUtc = DateTime.MinValue;
    private static IReadOnlyList<string> _cached = Array.Empty<string>();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(10);

    /// <summary>Optional test hook returning running process names without hitting OS Process APIs.</summary>
    internal static Func<IEnumerable<string>>? ProcessNameProvider { get; set; }

    public static IReadOnlyList<string> GetRunningTools(bool forceRefresh = false)
    {
        lock (Gate)
        {
            if (!forceRefresh && ProcessNameProvider == null && (DateTime.UtcNow - _lastScanUtc) < CacheTtl)
                return _cached;

            var detected = ScanRunningTools();
            _cached = detected;
            _lastScanUtc = DateTime.UtcNow;
            return detected;
        }
    }

    public static bool IsThrottleStopRunning(bool forceRefresh = false) =>
        GetRunningTools(forceRefresh).Any(t => string.Equals(t, "ThrottleStop", StringComparison.OrdinalIgnoreCase));

    public static string FormatToolsSummary(bool forceRefresh = false)
    {
        var tools = GetRunningTools(forceRefresh);
        return tools.Count == 0 ? string.Empty : string.Join(";", tools);
    }

    private static IReadOnlyList<string> ScanRunningTools()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string name in GetProcessNames())
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                foreach (string known in KnownContendingProcesses)
                {
                    if (name.Equals(known, StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith(known, StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(known);
                        break;
                    }
                }
            }
        }
        catch
        {
            // Never let process enumeration interrupt hardware control or diagnostics.
        }

        return found.Count == 0
            ? Array.Empty<string>()
            : found.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static IReadOnlyCollection<string> GetProcessNames() =>
        ProcessNameProvider is { } provider ? provider().ToArray() : EnumerateOsProcessNames();

    private static List<string> EnumerateOsProcessNames()
    {
        var list = new List<string>();
        Process[] procs;
        try { procs = Process.GetProcesses(); }
        catch { return list; }

        foreach (var p in procs)
        {
            try { list.Add(p.ProcessName); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            finally { p.Dispose(); }
        }
        return list;
    }
}
