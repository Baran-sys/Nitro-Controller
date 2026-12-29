using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NitroController.Core.Diagnostics;

namespace NitroController.Frontend.Services;

/// <summary>Brings a running MSI Afterburner or ThrottleStop to the front. Never closes it or changes its settings.</summary>
internal static partial class ExternalToolWindow
{
    private const int SwRestore = 9;

    public static async Task<bool> ShowAsync(ExternalTuningArea area)
    {
        string name = area == ExternalTuningArea.GpuClocks ? ExternalTuningLock.AfterburnerProcess : ExternalTuningLock.ThrottleStopProcess;
        string? path = null;
        foreach (Process process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    nint window = process.MainWindowHandle;
                    if (window != 0)
                    {
                        if (IsIconic(window)) ShowWindow(window, SwRestore);
                        return SetForegroundWindow(window);
                    }
                    path = process.MainModule?.FileName;
                }
                catch (Exception ex) { AppLogger.Log($"[ExternalTuning] {name}: {ex.Message}"); }
            }
        }
        // Hidden in the tray: starting it again asks the running copy to show its window.
        return path is not null && await UnelevatedLauncher.OpenAsync(path);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
}
