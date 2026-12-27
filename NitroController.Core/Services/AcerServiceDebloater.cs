using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NitroController.Helpers;

namespace NitroController.Core.Services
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

    public static partial class AcerServiceDebloater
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
            "Nitro-Controller",
            "PreySense",
            "Psched",
            "IntcAzAudAddService",
            "DtsApo4Service",
            "AcerApplicationBaseDriver_Device"
        };

        public static string DefaultBackupPath => NitroController.Core.Configuration.LegacyFiles.LocalAppData("acer-services-backup.json");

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
        /// Nitro-Controller over EC fan/power WMI, Mode key events, or RGB lighting.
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
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    finally { svc.Dispose(); }
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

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

        public static bool SaveBackupSnapshot(AcerServicesBackupSnapshot snapshot, string? backupPath = null)
        {
            string path = backupPath ?? DefaultBackupPath;
            try
            {
                string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                NitroController.Core.Configuration.AtomicJsonDocumentStore.WriteAtomic(path, json, Path.GetFileName(path));
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to save backup snapshot: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Records the original state of services not yet in <paramref name="backup"/> and writes it to disk.
        /// Must succeed before anything is disabled: afterwards the original start type can no longer be read,
        /// so an interrupted run would leave the services disabled with nothing to restore them from.
        /// </summary>
        internal static bool TryBackUpServices(
            AcerServicesBackupSnapshot backup,
            IEnumerable<string> serviceNames,
            Func<string, ServiceBackupEntry?> capture,
            string? backupPath = null)
        {
            var backedUpNames = new HashSet<string>(backup.Services.Select(s => s.ServiceName), StringComparer.OrdinalIgnoreCase);
            bool changed = false;
            foreach (string name in serviceNames)
            {
                if (backedUpNames.Contains(name) || capture(name) is not { } entry) continue;
                backup.Services.Add(entry);
                backedUpNames.Add(name);
                changed = true;
            }
            return !changed || SaveBackupSnapshot(backup, backupPath);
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
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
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

        /// <summary>
        /// What the setting shows. With no Acer service installed there is nothing left to disable, which must not
        /// turn "enabled" back into "disabled".
        /// </summary>
        public static bool IsShownAsDisabled(bool wantsDisabled) =>
            IsShownAsDisabled(wantsDisabled, GetAllAcerServiceNames().Any(IsServiceInstalled), AreAllServicesDisabled());

        internal static bool IsShownAsDisabled(bool wantsDisabled, bool anyInstalled, bool allDisabled) =>
            allDisabled && (wantsDisabled || anyInstalled);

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
            // Not present — silent on disable; nothing to stop.
            var services = GetAllAcerServiceNames().Where(IsServiceInstalled).ToList();
            var backup = LoadBackupSnapshot() ?? new AcerServicesBackupSnapshot();
            if (!TryBackUpServices(backup, services, CaptureServiceBackup))
            {
                AppLogger.Log("AcerServiceDebloater: Failed to back up the service settings; nothing was disabled.");
                return false;
            }

            foreach (var name in services)
            {
                try
                {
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
            if (!DisableAcerScheduledTasks(backup))
                allSucceeded = false;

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

                    if (name.Equals("NitroController", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("PreySense", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isManagedService = managedServices.Any(service =>
                        service.Equals(name, StringComparison.OrdinalIgnoreCase));
                    bool isExtra = ExtraProcessNames.Any(extra =>
                        extra.Equals(name, StringComparison.OrdinalIgnoreCase));
                    // "Acer" at the start of a name is no proof: community tools are named after the laptop too.
                    // A program that cannot be read is left alone.
                    if (!isManagedService && !isExtra && IsAcerOwnedBinary(process) != true)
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

        /// <summary>Null when Windows does not let us read which program the process runs.</summary>
        private static bool? IsAcerOwnedBinary(Process process)
        {
            try
            {
                return process.MainModule is { FileName: { Length: > 0 } path } module
                    ? IsAcerOwnedBinary(path, module.FileVersionInfo.CompanyName)
                    : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The Windows account on an Acer laptop is often called "Acer" too, so the profile folder name says
        /// nothing about who made a program, and "Acer" or "Predator" elsewhere also matches games and community tools.
        /// Only the folders Acer installs into and the company in the file count.
        /// </summary>
        internal static bool IsAcerOwnedBinary(string path, string? company) =>
            MentionsAcerInstallFolder(path) || AcerNameRegex().IsMatch(company ?? "");

        private static bool MentionsAcerInstallFolder(string text) =>
            AcerInstallFolderRegex().IsMatch(UserProfileFolderRegex().Replace(text, ""));

        [GeneratedRegex(
            @"\\(?:(?:Program Files(?: \(x86\))?|ProgramData|OEM|AppData\\(?:Local|Roaming|LocalLow))\\(?:WindowsApps\\|Programs\\|Packages\\)?(?:Acer(?:\\|Incorporated\.)|Predator(?:\\|Sense|Service)|NitroSense)|Windows\\[^""]*\\(?:Acer\\|PredatorS))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex AcerInstallFolderRegex();

        [GeneratedRegex(@"(?:[A-Za-z]:)?\\Users\\[^\\""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex UserProfileFolderRegex();

        // Not inside another word, such as "Tracer".
        [GeneratedRegex(@"(?<![A-Za-z])Acer", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex AcerNameRegex();

        private static dynamic? ConnectToTaskScheduler()
        {
            Type? schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType == null || Activator.CreateInstance(schedulerType) is not { } instance)
                return null;
            dynamic scheduler = instance;
            scheduler.Connect();
            return scheduler;
        }

        private static bool DisableAcerScheduledTasks(AcerServicesBackupSnapshot backup)
        {
            try
            {
                dynamic? scheduler = ConnectToTaskScheduler();
                if (scheduler == null)
                    return false;

                dynamic root = scheduler.GetFolder(@"\");
                bool changed = GiveBackOtherVendorsTasks(root, backup.DisabledTaskPaths);

                var tasks = new List<dynamic>();
                CollectEnabledAcerTasks(root, tasks);
                foreach (dynamic task in tasks)
                {
                    string path = (string)task.Path;
                    if (backup.DisabledTaskPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
                    backup.DisabledTaskPaths.Add(path);
                    changed = true;
                }

                // Same order as the services: on disk first, so an interrupted run can still be undone.
                if (changed && !SaveBackupSnapshot(backup))
                {
                    AppLogger.Log("AcerServiceDebloater: Failed to back up the scheduled tasks; none were disabled.");
                    return false;
                }

                bool allSucceeded = true;
                foreach (dynamic task in tasks)
                {
                    string name = (string)task.Name;
                    try
                    {
                        task.Enabled = false;
                        AppLogger.Log($"AcerServiceDebloater: Disabled scheduled task {name}");
                    }
                    catch (Exception ex)
                    {
                        allSucceeded = false;
                        AppLogger.Log($"AcerServiceDebloater: Failed to disable scheduled task {name}: {ex.Message}");
                    }
                }
                return allSucceeded;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AcerServiceDebloater: Failed to inspect scheduled tasks: {ex.Message}");
                return false;
            }
        }

        private static void CollectEnabledAcerTasks(dynamic folder, List<dynamic> found)
        {
            foreach (dynamic subFolder in folder.GetFolders(0))
                CollectEnabledAcerTasks(subFolder, found);

            foreach (dynamic task in folder.GetTasks(1))
            {
                if (IsAcerScheduledTask(task) == true && (bool)task.Enabled)
                    found.Add(task);
            }
        }

        /// <summary>
        /// Versions up to 3.7.1 disabled every task with "Acer" or "Predator" anywhere in its command, including
        /// the user's own. Those are turned on again once and forgotten.
        /// </summary>
        private static bool GiveBackOtherVendorsTasks(dynamic root, List<string> recordedPaths)
        {
            return TakeOutOtherVendorsTasks(recordedPaths, path =>
            {
                dynamic task;
                try { task = root.GetTask(path); }
                catch { return null; }
                if (IsAcerScheduledTask(task) != false) return null;
                return () =>
                {
                    if ((bool)task.Enabled) return;
                    task.Enabled = true;
                    AppLogger.Log($"AcerServiceDebloater: Turned on {path} again; it is not an Acer task");
                };
            });
        }

        /// <param name="recordedPaths">Paths whose task was given back are removed.</param>
        /// <param name="findGiveBack">Returns how to turn a task on again, or null when it must stay as it is.</param>
        internal static bool TakeOutOtherVendorsTasks(List<string> recordedPaths, Func<string, Action?> findGiveBack)
        {
            return recordedPaths.RemoveAll(path =>
            {
                try
                {
                    if (findGiveBack(path) is not { } giveBack) return false;
                    giveBack();
                    return true;
                }
                catch (Exception ex)
                {
                    AppLogger.Log($"AcerServiceDebloater: Failed to turn on {path} again: {ex.Message}");
                    return false; // Stays recorded, so the next start and a restore try again.
                }
            }) > 0;
        }

        private static void EnableAcerScheduledTasks()
        {
            try
            {
                dynamic? scheduler = ConnectToTaskScheduler();
                if (scheduler == null) return;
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
                if (IsAcerScheduledTask(task) != true)
                    continue;
                try
                {
                    if (!(bool)task.Enabled)
                    {
                        task.Enabled = true;
                        AppLogger.Log($"AcerServiceDebloater: Re-enabled scheduled task {(string)task.Name}");
                    }
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
        }

        /// <summary>Null when the task's definition cannot be read.</summary>
        private static bool? IsAcerScheduledTask(dynamic task)
        {
            try
            {
                const int execAction = 0; // TASK_ACTION_EXEC; the other kinds have no Path.
                var commands = new List<TaskCommand>();
                foreach (dynamic action in task.Definition.Actions)
                {
                    if ((int)action.Type == execAction)
                        commands.Add(new((string?)action.Path, (string?)action.Arguments, (string?)action.WorkingDirectory));
                }
                return IsAcerTask((string)task.Path, commands, ReadCompanyName);
            }
            catch (Exception ignored)
            {
                AppLogger.Ignored(ignored);
                return null;
            }
        }

        private static string? ReadCompanyName(string path) =>
            File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).CompanyName : null;

        internal readonly record struct TaskCommand(string? Path, string? Arguments = null, string? WorkingDirectory = null);

        /// <summary>
        /// Goes by the program a task starts. Its name and arguments are free text: a user's own task that
        /// unlocks something on an Acer laptop also mentions Acer.
        /// </summary>
        internal static bool IsAcerTask(string taskPath, IReadOnlyList<TaskCommand> commands, Func<string, string?> readCompany)
        {
            if (commands.Count == 0)
                return taskPath.StartsWith(@"\Acer\", StringComparison.OrdinalIgnoreCase); // Starts a COM object; only Acer's own folder counts.

            foreach (var command in commands)
            {
                string program = Clean(command.Path);
                string folder = Clean(command.WorkingDirectory);
                if (folder.Length > 0 && !Path.IsPathRooted(program)) program = Path.Combine(folder, program);
                if (IsAcerOwnedBinary(program, readCompany(program))) return true;
                if (ScriptHosts.Contains(Path.GetFileNameWithoutExtension(program))
                    && MentionsAcerInstallFolder(Clean(command.Arguments))) return true;
            }
            return false;

            static string Clean(string? text) => Environment.ExpandEnvironmentVariables(text ?? "").Trim().Trim('"');
        }

        private static readonly HashSet<string> ScriptHosts = new(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "pwsh", "wscript", "cscript", "rundll32", "conhost"
        };

        public static bool EnableAndStartAll()
        {
            bool allSucceeded = true;
            var backup = LoadBackupSnapshot();
            if (backup is not null && (backup.Services.Count > 0 || backup.DisabledTaskPaths.Count > 0))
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
                    try { if (File.Exists(DefaultBackupPath)) File.Delete(DefaultBackupPath); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }

                SaveState(isDebloated: false);
                return allSucceeded;
            }

            var services = GetAllAcerServiceNames();
            foreach (var name in services)
            {
                if (!IsServiceInstalled(name))
                    continue; // No laptop has all of them.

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
                dynamic? scheduler = ConnectToTaskScheduler();
                if (scheduler == null) return;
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
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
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
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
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
