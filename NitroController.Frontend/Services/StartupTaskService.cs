using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
namespace NitroController.Frontend.Services
{
    public static class StartupTaskService
    {
        public const string TaskName = "Nitro-Controller";
        internal const string LegacyTaskName = "PreySense";
        public const string BootLightingTaskName = "Nitro-Controller Boot Lighting";
        private const string LegacyBootLightingTaskName = "PreySenseBootLighting";
        private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        private static string? GetAppExecutablePath()
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
                return null;
            string fileName = Path.GetFileName(exe);
            if (fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("vstest", StringComparison.OrdinalIgnoreCase))
                return null;
            return exe;
        }

        private static readonly StartupTaskRegistration Registration = new(RunSchtasks,
            GetAppExecutablePath, () => WindowsIdentity.GetCurrent().User?.Value);

        public static bool IsStartupEnabled()
        {
            Registration.MigrateLegacyTask();
            return Registration.IsEnabled();
        }

        public static bool SetStartupEnabled(bool enable)
        {
            Registration.MigrateLegacyTask();
            bool ok = Registration.SetEnabled(enable);
            if (ok)
                SetBootLightingEnabled(enable);
            return ok;
        }

        public static bool ReconcileExistingTask()
        {
            Registration.MigrateLegacyTask();
            bool ok = Registration.ReconcileExisting();
            if (ok)
            {
                SetBootLightingEnabled(true);
                if (IsStartupExeReplaceable())
                    AppLogger.Log("[Startup] Nitro-Controller starts with administrator rights from a folder that other programs can change. Installing it in Program Files is safer.");
            }
            return ok;
        }

        // With Fast Startup, turning the laptop on is a resume to Windows, so the boot trigger stays silent.
        // Only that boot type is matched: after sleep and hibernation the app is still running and restores
        // the lighting itself, and a second writer would fight with it.
        internal const string FastStartupEventFilter =
            "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27] and EventData[Data[@Name='BootType']=1]]";

        public static string BuildBootLightingTaskXml(string exePath)
        {
            string fastStartup = SecurityElement.Escape(
                $"<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">{FastStartupEventFilter}</Select></Query></QueryList>");
            string command = SecurityElement.Escape(AdminOnlyPath.SystemTool("cmd.exe"));
            string arguments = SecurityElement.Escape(BootRuntimeCache.BuildCommandLine(exePath, "--apply-lighting"));
            string workingDirectory = SecurityElement.Escape(Path.GetDirectoryName(exePath)) ?? "";
            return $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="{TaskNamespace}">
                  <RegistrationInfo>
                    <URI>\{BootLightingTaskName}</URI>
                  </RegistrationInfo>
                  <Principals>
                    <Principal id="Author">
                      <UserId>S-1-5-18</UserId>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>true</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <RunOnlyIfIdle>false</RunOnlyIfIdle>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>true</Hidden>
                    <ExecutionTimeLimit>PT3M</ExecutionTimeLimit>
                    <Priority>2</Priority>
                  </Settings>
                  <Triggers>
                    <BootTrigger>
                      <Enabled>true</Enabled>
                    </BootTrigger>
                    <EventTrigger>
                      <Enabled>true</Enabled>
                      <Subscription>{fastStartup}</Subscription>
                    </EventTrigger>
                  </Triggers>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{command}</Command>
                      <Arguments>{arguments}</Arguments>
                      <WorkingDirectory>{workingDirectory}</WorkingDirectory>
                    </Exec>
                  </Actions>
                </Task>
                """;
        }

        /// <summary>
        /// Prevents Local Privilege Escalation (LPE) to NT AUTHORITY\SYSTEM: returns true ONLY if
        /// <paramref name="exePath"/> lives inside Program Files and neither the exe nor any folder on
        /// the way to it can be changed without administrator rights.
        /// </summary>
        public static bool IsPathTrustedForSystemTask(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !Path.IsPathFullyQualified(exePath))
                return false;

            string fullPath;
            try { fullPath = Path.GetFullPath(exePath); }
            catch { return false; }

            string[] roots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            ];
            return roots.Any(root => !string.IsNullOrEmpty(root)
                && fullPath.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                && AdminOnlyPath.IsProtected(fullPath, root));
        }

        /// <summary>
        /// True when the startup task would run, with administrator rights and without asking, an exe that
        /// any program of the user can replace. Startup still works there; the user is only told.
        /// </summary>
        public static bool IsStartupExeReplaceable()
        {
            string? exe = GetAppExecutablePath();
            return exe is not null && !IsPathTrustedForSystemTask(exe);
        }

        /// <summary>Whether the keyboard gets its color before sign-in, as of the last registration.</summary>
        internal enum BootLighting { Unknown, Registered, FolderNotProtected, Failed }

        private static volatile BootLighting _bootLightingState;
        internal static BootLighting BootLightingState => _bootLightingState;

        public static bool SetBootLightingEnabled(bool enable)
        {
            _bootLightingState = enable ? BootLighting.Failed : BootLighting.Unknown;
            try
            {
                if (!enable)
                {
                    _ = RunSchtasks($"/Delete /F /TN \"{LegacyBootLightingTaskName}\"");
                    var deleted = RunSchtasks($"/Delete /F /TN \"{BootLightingTaskName}\"");
                    string? installed = GetAppExecutablePath();
                    if (IsPathTrustedForSystemTask(installed)) BootRuntimeCache.Remove(installed!);
                    return deleted.ExitCode == 0;
                }

                string? exe = GetAppExecutablePath();
                if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe) || !File.Exists(exe))
                    return false;

                if (!IsPathTrustedForSystemTask(exe) || !BootRuntimeCache.CanBeLaunched(exe))
                {
                    AppLogger.Log($"[Security] Skipped SYSTEM boot-lighting task registration because '{exe}' is outside an Admin-protected Program Files directory (LPE protection).");
                    // Remove any previously registered unsafe SYSTEM task if one existed.
                    _ = RunSchtasks($"/Delete /F /TN \"{BootLightingTaskName}\"");
                    _ = RunSchtasks($"/Delete /F /TN \"{LegacyBootLightingTaskName}\"");
                    _bootLightingState = BootLighting.FolderNotProtected;
                    return false;
                }

                var result = CreateTask(RunSchtasks, BootLightingTaskName, BuildBootLightingTaskXml(exe));
                if (result.ExitCode != 0)
                {
                    AppLogger.Error($"Boot lighting task registration failed: {result.Output}");
                    return false;
                }
                _ = RunSchtasks($"/Delete /F /TN \"{LegacyBootLightingTaskName}\"");
                _bootLightingState = BootLighting.Registered;
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Boot lighting task operation failed: {ex.Message}");
                return false;
            }
        }

        public static string BuildLogonTaskXml(string exePath, string userId)
        {
            string command = SecurityElement.Escape(exePath) ?? exePath;
            string workingDirectory = SecurityElement.Escape(Path.GetDirectoryName(exePath)) ?? "";
            string user = SecurityElement.Escape(userId) ?? userId;
            return $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="{TaskNamespace}">
                  <RegistrationInfo>
                    <URI>\{TaskName}</URI>
                  </RegistrationInfo>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{user}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>true</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <RunOnlyIfIdle>false</RunOnlyIfIdle>
                    <IdleSettings>
                      <StopOnIdleEnd>false</StopOnIdleEnd>
                      <RestartOnIdle>false</RestartOnIdle>
                    </IdleSettings>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>false</Hidden>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>4</Priority>
                  </Settings>
                  <Triggers>
                    <LogonTrigger>
                      <Enabled>true</Enabled>
                    </LogonTrigger>
                  </Triggers>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{command}</Command>
                      <Arguments>--minimized</Arguments>
                      <WorkingDirectory>{workingDirectory}</WorkingDirectory>
                    </Exec>
                  </Actions>
                </Task>
                """;
        }

        internal readonly record struct SchtasksResult(int ExitCode, string Output);

        /// <summary>
        /// schtasks reads the definition from a file and registers whatever stands in it with administrator or
        /// SYSTEM rights, so the file must not be somewhere another program can edit it in between.
        /// </summary>
        private static SchtasksResult CreateTask(Func<string, SchtasksResult> run, string name, string xml)
        {
            using var folder = AdminOnlyPath.CreateTemporaryFolder();
            string path = folder.Combine("task.xml");
            File.WriteAllText(path, xml, Encoding.Unicode);
            return run($"/Create /F /TN \"{name}\" /XML \"{path}\"");
        }

        // All reads/repairs/toggles share a lock, so an in-flight repair cannot recreate a deleted task.
        internal sealed class StartupTaskRegistration(
            Func<string, SchtasksResult> run, Func<string?> executablePath, Func<string?> currentUser)
        {
            private readonly object _gate = new();

            public bool IsEnabled()
            {
                lock (_gate) return TryRead(out string xml) && CanLaunch(xml);
            }

            /// <summary>
            /// Moves the logon task registered under the app's old name. The old task is only removed once the
            /// new one works, and a task its owner disabled is removed without creating a new one.
            /// </summary>
            public void MigrateLegacyTask()
            {
                lock (_gate)
                {
                    var legacy = run($"/Query /TN \"{LegacyTaskName}\" /XML");
                    if (legacy.ExitCode != 0) return;
                    string? exe = executablePath();
                    string? user = currentUser();
                    if (string.IsNullOrWhiteSpace(exe) || string.IsNullOrWhiteSpace(user)) return;
                    if (IsEnabledTaskXml(legacy.Output, user) && !TryRead(out _) && !Register(exe, user)) return;
                    var deleted = run($"/Delete /F /TN \"{LegacyTaskName}\"");
                    if (deleted.ExitCode != 0) AppLogger.Error($"Old startup task could not be removed: {deleted.Output}");
                }
            }

            public bool ReconcileExisting()
            {
                lock (_gate)
                {
                    // Never create a missing entry or re-enable a task/trigger disabled by its owner.
                    if (!TryRead(out string xml) || !IsEnabledTaskXml(xml, currentUser())) return false;
                    string? exe = executablePath();
                    string? user = currentUser();
                    if (!string.IsNullOrWhiteSpace(exe) && !string.IsNullOrWhiteSpace(user) &&
                        !MatchesTaskXml(xml, exe, user))
                    {
                        if (Register(exe, user)) return true;
                    }
                    return CanLaunch(xml);
                }
            }

            public bool SetEnabled(bool enable)
            {
                lock (_gate)
                {
                    if (!enable)
                    {
                        var deleted = run($"/Delete /F /TN \"{TaskName}\"");
                        if (deleted.ExitCode != 0) AppLogger.Error($"Startup task removal failed: {deleted.Output}");
                        return deleted.ExitCode == 0;
                    }
                    string? exe = executablePath();
                    string? user = currentUser();
                    return !string.IsNullOrWhiteSpace(exe) && !string.IsNullOrWhiteSpace(user) && Register(exe, user);
                }
            }

            private bool CanLaunch(string xml) => IsEnabledTaskXml(xml, currentUser()) &&
                TryReadCommand(xml, out string command) && File.Exists(command);

            private bool TryRead(out string xml)
            {
                var result = run($"/Query /TN \"{TaskName}\" /XML");
                xml = result.Output;
                return result.ExitCode == 0;
            }

            private bool Register(string exe, string user)
            {
                if (!Path.IsPathFullyQualified(exe) || !File.Exists(exe)) return false;
                try
                {
                    var result = CreateTask(run, TaskName, BuildLogonTaskXml(exe, user));
                    if (result.ExitCode != 0)
                    {
                        AppLogger.Error($"Startup task registration failed: {result.Output}");
                        return false;
                    }
                    if (!TryRead(out string saved))
                    {
                        AppLogger.Error("Startup task was created but could not be queried back.");
                        return false;
                    }
                    if (!MatchesTaskXml(saved, exe, user))
                    {
                        AppLogger.Error("Startup task was created but readback did not match the required logon policy.");
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) { AppLogger.Error($"Startup task registration failed: {ex}"); return false; }
            }
        }

        internal static bool IsEnabledTaskXml(string xml, string? user)
        {
            try
            {
                XNamespace ns = TaskNamespace;
                var root = XDocument.Parse(xml).Root;
                if (root?.Name != ns + "Task" || string.IsNullOrWhiteSpace(user)) return false;
                var principal = root.Element(ns + "Principals")?.Element(ns + "Principal");
                string? principalUser = principal?.Element(ns + "UserId")?.Value;
                if (string.IsNullOrWhiteSpace(principalUser) || !UserIdsMatch(principalUser, user)) return false;
                if (!Enabled(root.Element(ns + "Settings")?.Element(ns + "Enabled"))) return false;
                // Logon trigger is intentionally unscoped (any interactive logon). Older builds may still
                // have a per-user UserId that Task Scheduler rewrote to DOMAIN\user — accept both.
                return root.Element(ns + "Triggers")?.Elements(ns + "LogonTrigger").Any(trigger =>
                    Enabled(trigger.Element(ns + "Enabled")) &&
                    UserIdsMatch(trigger.Element(ns + "UserId")?.Value, user, allowEmpty: true)) == true;
            }
            catch { return false; }
        }

        private static bool Enabled(XElement? element) => element == null || element.Value.Trim() is "true" or "1";

        // Principal stays as the enabling account (SID). Scheduler may still rewrite older trigger UserIds.
        internal static bool UserIdsMatch(string? actual, string expected, bool allowEmpty = false)
        {
            if (string.IsNullOrWhiteSpace(actual)) return allowEmpty;
            if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
            try
            {
                static string ToSid(string value) => value.StartsWith("S-", StringComparison.OrdinalIgnoreCase)
                    ? value
                    : ((SecurityIdentifier)new NTAccount(value).Translate(typeof(SecurityIdentifier))).Value;
                return string.Equals(ToSid(actual), ToSid(expected), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        internal static bool MatchesTaskXml(string xml, string exe, string user)
        {
            if (!IsEnabledTaskXml(xml, user) || !TryReadCommand(xml, out string command) ||
                !string.Equals(command, exe, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                XNamespace ns = TaskNamespace;
                var actual = XDocument.Parse(xml).Root!;
                var settings = actual.Element(ns + "Settings");
                var principal = actual.Element(ns + "Principals")?.Element(ns + "Principal");
                var trigger = actual.Element(ns + "Triggers")?.Element(ns + "LogonTrigger");
                var actions = actual.Element(ns + "Actions");
                var exec = actions?.Element(ns + "Exec");
                string workingDirectory = Path.GetDirectoryName(exe) ?? "";
                // Check durable policy only. Scheduler drops many default leaves and may rewrite UserId form.
                return principal?.Element(ns + "LogonType")?.Value == "InteractiveToken" &&
                    principal?.Element(ns + "RunLevel")?.Value == "HighestAvailable" &&
                    ValueOrDefault(settings, ns + "DisallowStartIfOnBatteries") == "false" &&
                    ValueOrDefault(settings, ns + "StopIfGoingOnBatteries") == "false" &&
                    ValueOrDefault(settings, ns + "StartWhenAvailable", "true") == "true" &&
                    ValueOrDefault(settings, ns + "ExecutionTimeLimit", "PT0S") == "PT0S" &&
                    // 7, also the default, runs the app below normal priority: a busy CPU then stalls the fan loop for seconds.
                    int.TryParse(ValueOrDefault(settings, ns + "Priority", "7"), out int priority) && priority < 7 &&
                    ValueOrDefault(settings, ns + "MultipleInstancesPolicy", "IgnoreNew") == "IgnoreNew" &&
                    ValueOrDefault(settings, ns + "RunOnlyIfIdle", "false") == "false" &&
                    ValueOrDefault(settings, ns + "RunOnlyIfNetworkAvailable", "false") == "false" &&
                    ValueOrDefault(settings?.Element(ns + "IdleSettings"), ns + "StopOnIdleEnd", "false") == "false" &&
                    ValueOrDefault(settings?.Element(ns + "IdleSettings"), ns + "RestartOnIdle", "false") == "false" &&
                    actual.Element(ns + "Triggers")?.Elements().Count() == 1 &&
                    actions?.Elements().Count() == 1 &&
                    trigger?.Element(ns + "EndBoundary") == null &&
                    trigger?.Element(ns + "StartBoundary") == null &&
                    trigger?.Element(ns + "Delay") == null &&
                    exec?.Element(ns + "Arguments")?.Value == "--minimized" &&
                    string.Equals(exec?.Element(ns + "WorkingDirectory")?.Value, workingDirectory,
                        StringComparison.OrdinalIgnoreCase) &&
                    (string?)actions?.Attribute("Context") == (string?)principal?.Attribute("id");
            }
            catch { return false; }
        }

        private static string ValueOrDefault(XElement? parent, XName name, string whenMissing = "false") =>
            parent?.Element(name)?.Value.Trim() ?? whenMissing;

        private static bool TryReadCommand(string xml, out string command)
        {
            command = string.Empty;
            try
            {
                XNamespace ns = TaskNamespace;
                command = XDocument.Parse(xml).Root?.Element(ns + "Actions")?.Element(ns + "Exec")?
                    .Element(ns + "Command")?.Value.Trim().Trim('"') ?? string.Empty;
                return command.Length > 0;
            }
            catch { return false; }
        }

        private static SchtasksResult RunSchtasks(string arguments)
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = AdminOnlyPath.SystemTool("schtasks.exe"),
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                if (proc == null)
                    return new SchtasksResult(-1, string.Empty);

                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(15000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    AppLogger.Error("Startup task operation timed out.");
                    return new SchtasksResult(-1, string.Empty);
                }

                string output = stdout.GetAwaiter().GetResult();
                string error = stderr.GetAwaiter().GetResult();
                return new SchtasksResult(proc.ExitCode, string.IsNullOrWhiteSpace(output) ? error : output);
            }
            catch (Exception ex)
            {
                AppLogger.Error($"Startup task operation failed: {ex}");
                return new SchtasksResult(-1, string.Empty);
            }
        }
    }
}
