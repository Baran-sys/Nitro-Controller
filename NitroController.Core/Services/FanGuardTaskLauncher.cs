using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Threading;
using NitroController.Helpers;

namespace NitroController.Core.Services;

/// <summary>
/// Starts the watchdog through Task Scheduler. Windows can end every process of an app at once, for example all that
/// was opened from a packaged app when that app closes. A watchdog started directly would end together with this
/// process and leave the fans at their last speed.
/// </summary>
internal static class FanGuardTaskLauncher
{
    internal const string TaskName = "Nitro-Controller Fan Guard";
    private const int CreateOrUpdate = 6;
    private const int InteractiveToken = 3;
    private const int StartTimeoutMs = 3000;

    /// <returns>Null when Task Scheduler cannot start it; nothing it started is left running then.</returns>
    public static IFanGuardChild? Start(string exe, string arguments)
    {
        object? service = null;
        dynamic? folder = null;
        bool registered = false;
        try
        {
            string? user;
            using (var identity = WindowsIdentity.GetCurrent())
                user = identity.User?.Value;
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (user is null || type is null || (service = Activator.CreateInstance(type)) is null)
                return null;

            dynamic scheduler = service;
            scheduler.Connect();
            folder = scheduler.GetFolder("\\");
            dynamic task = folder.RegisterTask(TaskName, BuildTaskXml(exe, arguments, user), CreateOrUpdate, null, null, InteractiveToken);
            registered = true;
            dynamic running = task.Run(null);

            var process = WaitForProcess(running, exe);
            if (process is not null)
                return new FanGuardChildProcess(process);
            // It must not come up later and compete with the replacement for the pipe.
            running.Stop();
            AppLogger.Log("[FanGuard] Task Scheduler did not start the watchdog in time.");
            return null;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Task Scheduler could not start the watchdog: {ex.Message}");
            return null;
        }
        finally
        {
            // The task is only needed for the start. Deleting it does not end the process.
            if (registered)
            {
                try { folder!.DeleteTask(TaskName, 0); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
            if (service is not null)
            {
                try { Marshal.FinalReleaseComObject(service); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
        }
    }

    private static Process? WaitForProcess(dynamic running, string exe)
    {
        long end = Environment.TickCount64 + StartTimeoutMs;
        while (Environment.TickCount64 < end)
        {
            Process? process = null;
            try
            {
                running.Refresh();
                int pid = (int)running.EnginePID;
                if (pid > 0)
                {
                    process = Process.GetProcessById(pid);
                    // Holding the handle keeps Windows from giving the id to another process.
                    _ = process.SafeHandle;
                    if (string.Equals(process.ProcessName, Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase))
                        return process;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            process?.Dispose();
            Thread.Sleep(20);
        }
        return null;
    }

    internal static string BuildTaskXml(string exe, string arguments, string userId) => $"""
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Principals>
            <Principal id="Author">
              <UserId>{SecurityElement.Escape(userId)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <IdleSettings>
              <StopOnIdleEnd>false</StopOnIdleEnd>
              <RestartOnIdle>false</RestartOnIdle>
            </IdleSettings>
            <Hidden>true</Hidden>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{SecurityElement.Escape(exe)}</Command>
              <Arguments>{SecurityElement.Escape(arguments)}</Arguments>
              <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe))}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;
}
