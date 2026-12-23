using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;
using PreySense.Helpers;

namespace PreySense.Core.Services
{
    public sealed class ServiceBackupEntry
    {
        public string ServiceName { get; set; } = "";
        public int OriginalStartDword { get; set; } = 3; // Manual
        public int? DelayedAutostart { get; set; }
        public bool WasRunning { get; set; }
    }

    public sealed class AcerServicesBackupSnapshot
    {
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public List<ServiceBackupEntry> Services { get; set; } = new();
        public List<string> DisabledTaskPaths { get; set; } = new();
    }

    public class ServiceStatusInfo
    {
        public string ServiceName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool IsInstalled { get; set; }
        public bool IsRunning { get; set; }
        public ServiceStartMode StartType { get; set; } = ServiceStartMode.Manual;
    }

    public static class AcerServiceDebloater
    {
        /// <summary>
        /// Explicit allowlist of known Acer/Predator/Nitro bloatware and OEM Sense services.
        /// Never uses broad wildcard matching so hardware/audio/hotkey drivers cannot be accidentally disabled.
        /// </summary>
        public static readonly string[] ManagedServices = new[]
        {
            "AASSvc",
            "AcerCCAgentSvis",
            "AcerDeviceEnablingServiceV2",
            "AcerDIAgentSvis",
            "AcerLightingService",
            "AcerQAAgentSvis",
            "AcerServiceSvc",
            "AICO2_svc",
            "AICO_svc",
            "ASMSvc",
            "AcerSysHardwareService",
            "AcerHardwareService",
            "PredatorSenseService",
            "NitroSenseService",
            "PSSvc",
            "NSSvc",
            "AcerCentralService",
            "AcerCareCenterService",
            "AcerQuickAccessService",
            "AcerAgentService",
            "AcerJumpstartService"
        };

        private static readonly string[] ExtraProcessNames =
        {
            "PredatorSense",
            "AcerService",
            "AcerQuickAccess",
            "AcerAgentService",
            "AcerCentralService",
            "AcerHardwareService",
            "AcerQAAgent",
            "AcerCCAgent",
            "AcerDIAgent",
            "ADESv2Svc",
            "AcerServiceWrapper",
            "AcerSystemCentralService",
            "AICO_svc",
            "AICO2_svc"
        };

        private static readonly HashSet<string> ExcludedServiceNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "PreySense",
            "Psched",
            "IntcAzAudAddService",
            "DtsApo4Service",
            "AcerApplicationBaseDriver_Device"
        };

        public static string DefaultBackupPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PreySense",
            "acer-services-backup.json");

        private static readonly string[] HighConflictServiceNames =
        {
            "NitroSenseService",
            "NSSvc",
            "PredatorSenseService",
            "PSSvc",
            "AcerServiceSvc",
            "AcerQuickAccessService",
            "AcerLightingService",
            "AcerSysHardwareService",
            "AcerHardwareService"
        };

        /// <summary>
        /// Fast, read-only check for running Acer OEM services that contend with
        /// PreySense over EC fan/power WMI, Mode key events, or RGB lighting.
        /// Never modifies service state and never throws.
        /// </summary>
        public static IReadOnlyList<string> GetRunningConflictingServices()
        {
            var running = new List<string>();
            try
            {
                var known = new HashSet<string>(HighConflictServiceNames, StringComparer.OrdinalIgnoreCase);
                foreach (var svc in ServiceController.GetServices())
                {
                    try
                    {
                        if (known.Contains(svc.ServiceName) && svc.Status == ServiceControllerStatus.Running)
                            running.Add(svc.ServiceName);
                    }
                    catch { }
                    finally { svc.Dispose(); }
                }
            }
            catch { }

            running.Sort(StringComparer.OrdinalIgnoreCase);
            return running;
        }

        public static AcerServicesBackupSnapshot? LoadBackupSnapshot(string? backupPath = null)
        {
            string path = backupPath ?? DefaultBackupPath;
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<AcerServicesBackupSnapshot>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to load backup snapshot: {ex.Message}");
                return null;
            }
        }

        public static void SaveBackupSnapshot(AcerServicesBackupSnapshot snapshot, string? backupPath = null)
        {
            string path = backupPath ?? DefaultBackupPath;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to save backup snapshot: {ex.Message}");
            }
        }

        private static ServiceBackupEntry? CaptureServiceBackup(string serviceName)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                if (key == null) return null;
                int startDword = key.GetValue("Start") is int s ? s : 3;
                // Do not overwrite an already-disabled baseline (no backup needed if user disabled it externally).
                if (startDword == 4) return null;
                int? delayed = key.GetValue("DelayedAutostart") is int d ? d : null;
                bool running = false;
                try
                {
                    using var sc = new ServiceController(serviceName);
                    running = sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
                }
                catch { }
                return new ServiceBackupEntry
                {
                    ServiceName = serviceName,
                    OriginalStartDword = startDword,
                    DelayedAutostart = delayed,
                    WasRunning = running
                };
            }
            catch { return null; }
        }

        /// <summary>
        /// Returns the explicit allowlist of known Acer/Predator/Nitro OEM bloatware services (minus exclusions).
        /// </summary>
        public static List<string> GetAllAcerServiceNames()
        {
            return ManagedServices
                .Where(name => !ExcludedServiceNames.Contains(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<ServiceStatusInfo> GetServicesStatus()
        {
            var list = new List<ServiceStatusInfo>();
            var allNames = GetAllAcerServiceNames();
            foreach (var name in allNames)
            {
                try
                {
                    using var sc = new ServiceController(name);
                    list.Add(new ServiceStatusInfo
                    {
                        ServiceName = name,
                        DisplayName = sc.DisplayName,
                        IsInstalled = true,
                        IsRunning = sc.Status == ServiceControllerStatus.Running,
                        StartType = sc.StartType
                    });
                }
                catch
                {
                    list.Add(new ServiceStatusInfo
                    {
                        ServiceName = name,
                        DisplayName = name,
                        IsInstalled = false,
                        IsRunning = false
                    });
                }
            }
            return list;
        }

        public static bool AreAllServicesDisabled()
        {
            var allNames = GetAllAcerServiceNames();
            foreach (var name in allNames)
            {
                try
                {
                    using var sc = new ServiceController(name);
                    if (sc.Status == ServiceControllerStatus.Running || sc.StartType != ServiceStartMode.Disabled)
                    {
                        return false;
                    }
                }
                catch
                {
                    // If service not installed, ignore
                }
            }
            return true;
        }

        public static bool StopAndDisableAll()
        {
            bool allSucceeded = true;
            var services = GetAllAcerServiceNames();
            var backup = LoadBackupSnapshot() ?? new AcerServicesBackupSnapshot();
            var backedUpNames = new HashSet<string>(backup.Services.Select(s => s.ServiceName), StringComparer.OrdinalIgnoreCase);

            foreach (var name in services)
            {
                if (!IsServiceInstalled(name))
                    continue; // Not present — silent on disable; nothing to stop.

                try
                {
                    if (!backedUpNames.Contains(name) && CaptureServiceBackup(name) is { } entry)
                    {
                        backup.Services.Add(entry);
                        backedUpNames.Add(name);
                    }

                    SetServiceStartMode(name, "disabled");
                    using var sc = new ServiceController(name);
                    if (sc.Status == ServiceControllerStatus.Running || sc.Status == ServiceControllerStatus.StartPending)
                    {
                        sc.Stop();
                        try
                        {
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(3));
                        }
                        catch (System.ServiceProcess.TimeoutException)
                        {
                        }
                    }
                    AppLogger.Log($"AcerServiceDebloater: Stopped and disabled {name}");
                }
                catch (Exception ex)
                {
                    allSucceeded = false;
                    AppLogger.Log($"AcerServiceDebloater: Failed to stop/disable {name}: {ex.Message}");
                }
            }

            KillRunningAcerProcesses();
            if (!RemoveAcerScheduledTasks(backup.DisabledTaskPaths))
                allSucceeded = false;

            if (backup.Services.Count > 0 || backup.DisabledTaskPaths.Count > 0)
                SaveBackupSnapshot(backup);

            SaveState(isDebloated: true);
            return allSucceeded;
        }

        public static void KillRunningAcerProcesses()
        {
            int self = Environment.ProcessId;
            var managedServices = GetAllAcerServiceNames();

            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                {
                    string name;
                    try
                    {
                        if (process.Id == self)
                            continue;
                        name = process.ProcessName;
                    }
                    catch
                    {
                        continue;
                    }

                    if (name.Equals("PreySense", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isManagedService = managedServices.Any(service =>
                        service.Equals(name, StringComparison.OrdinalIgnoreCase));
                    bool isAcerProcess = name.StartsWith("Acer", StringComparison.OrdinalIgnoreCase);
                    bool isExtra = ExtraProcessNames.Any(extra =>
                        extra.Equals(name, StringComparison.OrdinalIgnoreCase));
                    bool isAcerOwnedBinary = IsAcerOwnedBinary(process);
                    if (!isManagedService && !isAcerProcess && !isExtra && !isAcerOwnedBinary)
                        continue;

                    try
                    {
                        process.Kill(entireProcessTree: true);
                        AppLogger.Log($"AcerServiceDebloater: Killed {name} (PID {process.Id})");
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Log($"AcerServiceDebloater: Failed to kill {name}: {ex.Message}");
                    }
                }
            }
        }

        private static bool IsAcerOwnedBinary(Process process)
        {
            try
            {
                string path = process.MainModule?.FileName ?? "";
                if (path.Contains(@"\Acer\", StringComparison.OrdinalIgnoreCase)
                    || path.Contains(@"\Predator", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("predatorservice.inf_", StringComparison.OrdinalIgnoreCase))
                    return true;

                string company = process.MainModule?.FileVersionInfo.CompanyName ?? "";
                return company.Contains("Acer", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool RemoveAcerScheduledTasks(List<string>? recordedDisabledPaths = null)
        {
            try
            {
                Type? schedulerType = Type.GetTypeFromProgID("Schedule.Service");
                if (schedulerType == null)
                    return false;

                dynamic scheduler = Activator.CreateInstance(schedulerType)!;
                scheduler.Connect();
                return RemoveAcerScheduledTasksFromFolder(scheduler.GetFolder(@"\"), recordedDisabledPaths);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to inspect scheduled tasks: {ex.Message}");
                return false;
            }
        }

        private static bool RemoveAcerScheduledTasksFromFolder(dynamic folder, List<string>? recordedDisabledPaths)
        {
            bool allSucceeded = true;

            foreach (dynamic subFolder in folder.GetFolders(0))
            {
                if (!RemoveAcerScheduledTasksFromFolder(subFolder, recordedDisabledPaths))
                    allSucceeded = false;
            }

            foreach (dynamic task in folder.GetTasks(1))
            {
                if (!IsAcerScheduledTask(task))
                    continue;
                string taskName = (string)task.Name;
                string taskPath = (string)task.Path;
                try
                {
                    if ((bool)task.Enabled)
                    {
                        task.Enabled = false;
                        if (recordedDisabledPaths is not null
                            && !recordedDisabledPaths.Contains(taskPath, StringComparer.OrdinalIgnoreCase))
                            recordedDisabledPaths.Add(taskPath);
                        AppLogger.Log($"AcerServiceDebloater: Disabled scheduled task {taskName}");
                    }
                }
                catch (Exception ex)
                {
                    allSucceeded = false;
                    AppLogger.Log($"AcerServiceDebloater: Failed to disable scheduled task {taskName}: {ex.Message}");
                }
            }

            return allSucceeded;
        }

        private static void EnableAcerScheduledTasks()
        {
            try
            {
                Type? schedulerType = Type.GetTypeFromProgID("Schedule.Service");
                if (schedulerType == null) return;
                dynamic? scheduler = Activator.CreateInstance(schedulerType);
                if (scheduler == null) return;
                scheduler.Connect();
                EnableAcerScheduledTasksInFolder(scheduler.GetFolder("\\"));
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to re-enable scheduled tasks: {ex.Message}");
            }
        }

        private static void EnableAcerScheduledTasksInFolder(dynamic folder)
        {
            foreach (dynamic subFolder in folder.GetFolders(0))
                EnableAcerScheduledTasksInFolder(subFolder);

            foreach (dynamic task in folder.GetTasks(1))
            {
                if (!IsAcerScheduledTask(task))
                    continue;
                try
                {
                    if (!(bool)task.Enabled)
                    {
                        task.Enabled = true;
                        AppLogger.Log($"AcerServiceDebloater: Re-enabled scheduled task {(string)task.Name}");
                    }
                }
                catch { }
            }
        }

        private static bool IsAcerScheduledTask(dynamic task)
        {
            string identity = $"{task.Name} {task.Path}";
            try
            {
                foreach (dynamic action in task.Definition.Actions)
                    identity += $" {action.Path} {action.Arguments} {action.WorkingDirectory}";
            }
            catch
            {
                // Some non-executable action types do not expose executable properties.
            }

            return identity.Contains("Acer", StringComparison.OrdinalIgnoreCase)
                || identity.Contains("Predator", StringComparison.OrdinalIgnoreCase)
                || identity.Contains("CareCenter", StringComparison.OrdinalIgnoreCase)
                || identity.Contains("QuickAccess", StringComparison.OrdinalIgnoreCase);
        }

        public static bool EnableAndStartAll()
        {
            bool allSucceeded = true;
            var backup = LoadBackupSnapshot();
            if (backup is { Services.Count: > 0 })
            {
                foreach (var entry in backup.Services)
                {
                    if (!IsServiceInstalled(entry.ServiceName))
                        continue;
                    try
                    {
                        SetServiceStartModeRegistry(entry.ServiceName, entry.OriginalStartDword);
                        if (entry.DelayedAutostart.HasValue)
                            SetServiceDelayedAutostartRegistry(entry.ServiceName, entry.DelayedAutostart.Value);

                        if (entry.WasRunning)
                        {
                            using var sc = new ServiceController(entry.ServiceName);
                            if (sc.Status != ServiceControllerStatus.Running)
                            {
                                sc.Start();
                                try { sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(3)); }
                                catch (System.ServiceProcess.TimeoutException) { }
                            }
                        }
                        AppLogger.Log($"AcerServiceDebloater: Restored {entry.ServiceName} to exact baseline (Start={entry.OriginalStartDword}, WasRunning={entry.WasRunning}).");
                    }
                    catch (Exception ex)
                    {
                        allSucceeded = false;
                        AppLogger.Log($"AcerServiceDebloater: Failed to restore {entry.ServiceName}: {ex.Message}");
                    }
                }

                if (backup.DisabledTaskPaths.Count > 0)
                    RestoreRecordedScheduledTasks(backup.DisabledTaskPaths);
                else
                    EnableAcerScheduledTasks();

                if (allSucceeded)
                {
                    try { if (File.Exists(DefaultBackupPath)) File.Delete(DefaultBackupPath); } catch { }
                }

                SaveState(isDebloated: false);
                return allSucceeded;
            }

            var services = GetAllAcerServiceNames();
            foreach (var name in services)
            {
                if (!IsServiceInstalled(name))
                {
                    allSucceeded = false;
                    AppLogger.Log($"AcerServiceDebloater: Service not found while enabling: {name}");
                    continue;
                }

                try
                {
                    SetServiceStartMode(name, "auto");
                    using var sc = new ServiceController(name);
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(3));
                    }
                    AppLogger.Log($"AcerServiceDebloater: Enabled and started {name}");
                }
                catch (Exception ex)
                {
                    allSucceeded = false;
                    AppLogger.Log($"AcerServiceDebloater: Failed to start {name}: {ex.Message}");
                }
            }

            EnableAcerScheduledTasks();
            SaveState(isDebloated: false);
            return allSucceeded;
        }

        private static void RestoreRecordedScheduledTasks(List<string> taskPaths)
        {
            try
            {
                Type? schedulerType = Type.GetTypeFromProgID("Schedule.Service");
                if (schedulerType == null) return;
                dynamic? scheduler = Activator.CreateInstance(schedulerType);
                if (scheduler == null) return;
                scheduler.Connect();
                dynamic root = scheduler.GetFolder("\\");
                foreach (string path in taskPaths)
                {
                    try
                    {
                        dynamic task = root.GetTask(path);
                        if (!(bool)task.Enabled)
                        {
                            task.Enabled = true;
                            AppLogger.Log($"AcerServiceDebloater: Restored scheduled task {path}");
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to restore recorded scheduled tasks: {ex.Message}");
            }
        }

        private static void SetServiceDelayedAutostartRegistry(string serviceName, int delayedValue)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    $@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: true);
                key?.SetValue("DelayedAutostart", delayedValue, RegistryValueKind.DWord);
            }
            catch { }
        }

        private static bool IsServiceInstalled(string serviceName)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    $@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                return key != null;
            }
            catch
            {
                return false;
            }
        }

        public static void SaveState(bool isDebloated)
        {
            try
            {
                Configuration.ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.General.AcerServicesDebloated = isDebloated;
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to write configuration state: {ex.Message}");
            }
        }

        /// <summary>Reads the JSON preference. Returns false if config cannot be loaded.</summary>
        public static bool GetSavedState()
        {
            try
            {
                return Configuration.ConfigurationService.Instance.GetCurrent().General.AcerServicesDebloated;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to read configuration state: {ex.Message}");
                return false;
            }
        }

        private const uint SC_MANAGER_CONNECT = 0x0001;
        private const uint SERVICE_CHANGE_CONFIG = 0x0002;
        private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint dwAccess);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenService(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ChangeServiceConfig(
            IntPtr hService,
            uint nServiceType,
            uint nStartType,
            uint nErrorControl,
            string? lpBinaryPathName,
            string? lpLoadOrderGroup,
            IntPtr lpdwTagId,
            string? lpDependencies,
            string? lpServiceStartName,
            string? lpPassword,
            string? lpDisplayName);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr hSCObject);

        private static void SetServiceStartMode(string serviceName, string mode)
        {
            SetServiceStartModeScm(serviceName, mode.Equals("disabled", StringComparison.OrdinalIgnoreCase) ? 4 : 2);
        }

        private static void SetServiceStartModeRegistry(string serviceName, int startDword) =>
            SetServiceStartModeScm(serviceName, startDword);

        private static void SetServiceStartModeScm(string serviceName, int startDword)
        {
            IntPtr scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
            if (scm != IntPtr.Zero)
            {
                try
                {
                    IntPtr svc = OpenService(scm, serviceName, SERVICE_CHANGE_CONFIG);
                    if (svc != IntPtr.Zero)
                    {
                        try
                        {
                            if (ChangeServiceConfig(svc, SERVICE_NO_CHANGE, (uint)startDword, SERVICE_NO_CHANGE,
                                null, null, IntPtr.Zero, null, null, null, null))
                                return;
                        }
                        finally { CloseServiceHandle(svc); }
                    }
                }
                finally { CloseServiceHandle(scm); }
            }

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    $@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: true);
                key?.SetValue("Start", startDword, RegistryValueKind.DWord);
            }
            catch
            {
                // Non-fatal for services that are not installed.
            }
        }
    }
}
