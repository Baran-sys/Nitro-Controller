using System;
using System.Collections.Generic;
using System.Linq;
using NitroController.Core.Configuration;

namespace NitroController.Core.Diagnostics;

/// <summary>What another tuning program and this app would both write.</summary>
public enum ExternalTuningArea
{
    /// <summary>NVIDIA core and memory clocks, set by MSI Afterburner.</summary>
    GpuClocks,
    /// <summary>PL1, PL2 and Turbo, set by ThrottleStop.</summary>
    CpuLimits
}

/// <summary>
/// Keeps this app from writing GPU clocks while MSI Afterburner runs or a scheduled task starts it, and CPU limits or Turbo while ThrottleStop
/// runs. Checked right where the values are written, so mode changes, game profiles, wake-up and exit all obey it.
/// Fans, power modes and lighting are never held back.
/// </summary>
public static class ExternalTuningLock
{
    public const string AfterburnerProcess = "MSIAfterburner";
    public const string ThrottleStopProcess = "ThrottleStop";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(2);
    private static readonly object Gate = new();
    private static DateTime _lastScanUtc = DateTime.MinValue;
    private static readonly bool[] Running = new bool[2];
    private static readonly bool[] Skipped = new bool[2];

    /// <summary>Off until the app has found real hardware, so tests and simulated mode do not depend on what is running.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Test hook for the choice "manage it here anyway".</summary>
    internal static Func<ExternalTuningArea, bool>? OverrideReader { get; set; }

    public static bool IsToolRunning(ExternalTuningArea area)
    {
        if (!Enabled) return false;
        lock (Gate)
        {
            if (ExternalMonitorDetector.ProcessNameProvider is not null || DateTime.UtcNow - _lastScanUtc >= CacheTtl)
            {
                IReadOnlyCollection<string> names = ExternalMonitorDetector.GetProcessNames();
                Running[(int)ExternalTuningArea.GpuClocks] = names.Contains(AfterburnerProcess, StringComparer.OrdinalIgnoreCase);
                Running[(int)ExternalTuningArea.CpuLimits] = names.Contains(ThrottleStopProcess, StringComparer.OrdinalIgnoreCase);
                _lastScanUtc = DateTime.UtcNow;
            }
            return Running[(int)area];
        }
    }

    /// <summary>MSI Afterburner applies its clocks from a scheduled task and need not stay open.</summary>
    public static bool IsToolScheduled(ExternalTuningArea area) =>
        Enabled && area == ExternalTuningArea.GpuClocks && ScheduledAfterburner.Exists();

    /// <summary>The program to start when this area's tool is closed but installed.</summary>
    public static string? FindClosedProgram(ExternalTuningArea area) =>
        area == ExternalTuningArea.GpuClocks ? ScheduledAfterburner.FindProgram() : null;

    /// <summary>True when the user chose to keep managing this area here while the other program runs.</summary>
    public static bool IsOverridden(ExternalTuningArea area)
    {
        if (OverrideReader is not null) return OverrideReader(area);
        var general = ConfigurationService.Instance.GetCurrent().General;
        return area == ExternalTuningArea.GpuClocks
            ? general.ManageGpuClocksWithAfterburner
            : general.ManageCpuLimitsWithThrottleStop;
    }

    public static bool IsManagedElsewhere(ExternalTuningArea area) =>
        (IsToolRunning(area) || IsToolScheduled(area)) && !IsOverridden(area);

    /// <summary>Asked right before a write. Remembers a skipped one, so the user can be offered to apply it later.</summary>
    public static bool SkipWrite(ExternalTuningArea area)
    {
        bool skip = IsManagedElsewhere(area);
        lock (Gate)
        {
            if (skip && !Skipped[(int)area])
                AppLogger.Log($"[ExternalTuning] {(area == ExternalTuningArea.GpuClocks ? AfterburnerProcess : ThrottleStopProcess)} is running or scheduled; {area} are left to it.");
            Skipped[(int)area] = skip;
        }
        return skip;
    }

    /// <summary>Settings were held back for the other program and have not been written since.</summary>
    public static bool HasSkippedWrite(ExternalTuningArea area)
    {
        lock (Gate) return Skipped[(int)area];
    }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            Array.Clear(Running);
            Array.Clear(Skipped);
            _lastScanUtc = DateTime.MinValue;
        }
        Enabled = false;
        OverrideReader = null;
        ScheduledAfterburner.TaskXmlProvider = null;
    }
}
