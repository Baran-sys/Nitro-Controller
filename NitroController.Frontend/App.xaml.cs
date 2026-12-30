using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace NitroController.Frontend
{
    public partial class App : Application
    {
        public static bool SuppressAutoHide { get; set; }
        private const string SingleInstanceMutexName = "PreySenseApp_Unique_System_Mutex_999";
        private static Mutex? _singleInstanceMutex;
        private static EventWaitHandle? _showAppEvent;
        private static Thread? _showAppThread;
        private static volatile bool _exiting;
        private static bool _ownsSingleInstanceMutex;
        private static volatile bool _startupCompleted;
        private static int _hardwareShutdownDone;
        private nint _direct3D11Module;
        private NitroController.Core.Services.FanGuardHost? _fanGuardHost;
        private readonly object _fanGuardSync = new();
        private volatile bool _fanGuardDesired;
        private ViewModels.MainViewModel? _mainViewModel;
        private NitroController.Core.Services.CliIpcService? _cliIpcServer;
        internal static Services.MediaSessionService? MediaSession { get; private set; }

        private const int AttachParentProcess = -1;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(int dwProcessId);

        private static void WriteCliOutput(string text)
        {
            try { AttachConsole(AttachParentProcess); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { Console.WriteLine(text); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        private void SyncFanGuardState(bool needed)
        {
            _fanGuardDesired = needed;
            _ = Task.Run(() =>
            {
                lock (_fanGuardSync)
                {
                    var host = _fanGuardHost;
                    if (host is null || _exiting)
                        return;

                    if (_fanGuardDesired)
                    {
                        if (!host.IsRunning)
                            host.TryStart();
                    }
                    else
                    {
                        bool wasRunning = host.IsRunning;
                        host.Stop(); // Also cancels a scheduled respawn.
                        if (wasRunning)
                            AppLogger.Log("[FanGuard] Stopped watchdog child (fans returned to Auto).");
                    }
                }
            });
        }

        internal void NotifySleepState(bool enteringSleep)
        {
            try
            {
                if (enteringSleep) _fanGuardHost?.NotifySleep();
                else _fanGuardHost?.NotifyResume();
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        internal void PrepareForUpdateRestart()
        {
            _exiting = true;
            try { _showAppEvent?.Set(); } catch (ObjectDisposedException) { }
            ExecuteHardwareShutdownOnce(persistSession: true, fromUiThread: Dispatcher.CheckAccess());
            ReleaseSingleInstanceMutex();
        }

        private static void ReleaseSingleInstanceMutex()
        {
            if (!_ownsSingleInstanceMutex) return;
            _ownsSingleInstanceMutex = false;
            try { _singleInstanceMutex?.ReleaseMutex(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { _singleInstanceMutex?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _singleInstanceMutex = null;
        }

        /// <summary>
        /// Single idempotent shutdown coordinator used by OnExit, ProcessExit, UnhandledException,
        /// and update restarts. Never touches WPF UI objects off the UI thread and always restores
        /// Direct-EC / WMI fans BEFORE tearing down CpuDriverRuntime or NVML.
        /// </summary>
        private void ExecuteHardwareShutdownOnce(bool persistSession, bool fromUiThread)
        {
            if (!_ownsSingleInstanceMutex && Interlocked.CompareExchange(ref _hardwareShutdownDone, 0, 0) == 0)
            {
                // Still allow running if PrepareForUpdateRestart already owned it, otherwise secondary instance exits untouched.
            }
            if (Interlocked.Exchange(ref _hardwareShutdownDone, 1) != 0)
                return;

            var vm = _mainViewModel;
            bool fansReleased = true;
            if (vm is not null)
            {
                if (persistSession)
                {
                    try { vm.PersistSessionSettings(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }
                // Release custom fans FIRST while CpuDriverRuntime / Direct-EC MMIO & WMI are still alive.
                // This also ends fan control for good, so no later tick can take the fans back.
                try { fansReleased = vm.ReleaseFansForExit(); }
                catch (Exception ex) { fansReleased = false; AppLogger.Error($"Fan release at exit failed: {ex.Message}"); }
                try { vm.ReleaseCpuFrequencyCap(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { vm.SmartBoost?.Reset(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }

            if (fromUiThread)
            {
                try { Views.ModeToastWindow.Shutdown(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { Views.MediaFlyoutWindow.Shutdown(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }

            try { MediaSession?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            MediaSession = null;

            try { _cliIpcServer?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _cliIpcServer = null;

            try { NitroController.Battery.KeepAwakeController.ReleaseAll(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            // FanGuard is only dismissed when the fans are verified back in Auto.
            var fanGuard = _fanGuardHost;
            _fanGuardHost = null;
            if (fansReleased)
            {
                try { fanGuard?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
            try { NitroController.Gpu.NvidiaGpuControl.Shared.ResetClocks(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { NitroController.Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { NitroController.Gpu.NvmlHelper.Shutdown(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            // Dispose CpuDriverRuntime LAST so Direct-EC restoration above never loses MMIO access.
            try { NitroController.Core.Hardware.CpuDriverRuntime.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            if (!fansReleased)
            {
                try { fanGuard?.Abandon(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
        }

        private static void OnAnyWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Escape || sender is not Window window)
                return;
            if (window is Views.ModeToastWindow or Views.MediaFlyoutWindow)
                return;
            if (window is Views.CustomModalDialog modal && !modal.AllowClose)
                return;
            if (window is Views.SettingsWindow { IsSearching: true })
                return; // The window clears its search first.

            // If a ComboBox dropdown is open, let Escape close the dropdown first rather than the window.
            if (e.OriginalSource is DependencyObject src)
            {
                DependencyObject? cur = src;
                while (cur is not null)
                {
                    if (cur is System.Windows.Controls.ComboBox { IsDropDownOpen: true })
                        return;
                    cur = System.Windows.Media.VisualTreeHelper.GetParent(cur)
                        ?? LogicalTreeHelper.GetParent(cur);
                }
            }

            e.Handled = true;
            if (window is MainWindow mw)
                mw.HideApplicationWindowsForAutoHide();
            else
                window.Close();
        }

        private void EmergencyRestoreHardwareState()
        {
            if (!_ownsSingleInstanceMutex) return;
            ExecuteHardwareShutdownOnce(persistSession: false, fromUiThread: false);
        }

        public App()
        {
            // SoftwareOnly avoids Intel D3D9Ex presentation stalls and prevents WPF from creating a
            // D3D9 GPU surface that can pin an idle dGPU awake or block Advanced Optimus return.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

            // Press Escape in any active Nitro-Controller window to close (or hide MainWindow) cleanly.
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent,
                new System.Windows.Input.KeyEventHandler(OnAnyWindowPreviewKeyDown));
            Services.DropdownWheelGuard.Register();
            // Install before InitializeComponent/OnStartup can load resources or configuration.
            DispatcherUnhandledException += (_, args) =>
            {
                args.Handled = true;
                if (!_startupCompleted)
                {
                    EmergencyRestoreHardwareState();
                    ShowStartupFailure(args.Exception);
                    Shutdown(1);
                }
                else
                {
                    AppLogger.Error($"Unhandled UI exception (recovered): {args.Exception}");
                }
            };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                AppLogger.Error($"Unobserved task exception: {args.Exception}");
                args.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                EmergencyRestoreHardwareState();
                Services.StartupDiagnostics.CreateReport(args.ExceptionObject as Exception
                    ?? new Exception(args.ExceptionObject?.ToString() ?? "Unknown application failure."));
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                EmergencyRestoreHardwareState();
            };
        }

        /// <summary>Window tests need the app's resources, but its startup would reach the real hardware or the running copy.</summary>
        internal static bool SkipStartupForTests { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            if (SkipStartupForTests) return;
            Services.DataFolderSetup.UseSharedFolder();
            try { StartApplication(e); }
            catch (Exception ex)
            {
                ShowStartupFailure(ex);
                Shutdown(1);
            }
        }

        /// <summary>
        /// When the lighting is written, counted from the first write. The keyboard controller can appear late and
        /// can be reset to its factory red while Windows is still starting, so two early writes were not enough.
        /// </summary>
        internal static readonly int[] BootLightingPassesMs = [0, 2_500, 5_000, 10_000, 20_000, 35_000, 50_000];

        /// <summary>The app of a signed-in user looks after the lighting itself. This task runs in session 0.</summary>
        private static bool IsAppRunningForAUser()
        {
            var processes = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "NitroController");
            try { return processes.Any(p => p.Id != Environment.ProcessId && p.SessionId != 0); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); return false; }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        /// <summary>
        /// The firmware keeps the saved color over a restart while the keyboard itself falls back to red. Writing the
        /// value it already holds may then change nothing, so a color that differs by one step is written first.
        /// </summary>
        internal static System.Drawing.Color[] NudgedColors(System.Drawing.Color[] colors) =>
            [.. colors.Select(c => System.Drawing.Color.FromArgb(c.R, c.G, c.B == 0 ? 1 : c.B - 1))];

        /// <summary>The write that also turns the light off and on, in case a changed color alone is not enough.</summary>
        internal const int BootLightingRelightPass = 2;

        private static void ApplyBootLightingHeadless()
        {
            try
            {
                AppLogger.Log($"[BootLighting] Started {Environment.TickCount64 / 1000}s after Windows.");
                var cfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent();
                var keyboard = cfg.Lighting.Keyboard;
                var cover = cfg.Lighting.Cover;
                using var wmi = new NitroController.Helpers.WmiController();

                // Wait for Winmgmt / Acer ACPI WMI or HID RGB transport to finish initializing at boot.
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 10_000)
                {
                    if (wmi.IsEnekRgbAvailable || wmi.OemLighting.HasKeyboard || wmi.GetWmiObject() != null)
                        break;
                    System.Threading.Thread.Sleep(400);
                }

                // Until sign-in the firmware runs the fans, by the rules of the power mode it is in. The saved mode
                // makes them as quiet as chosen; its own heat protection stays in charge, nothing is written to the fans.
                if (!IsAppRunningForAUser())
                {
                    byte mode = cfg.Session.ActivePowerMode;
                    AppLogger.Log($"[BootLighting] Power mode 0x{mode:X2} applied: {wmi.SetPowerMode(mode)}.");
                }

                byte appliedBrightness = 0;
                void ApplyOnce(bool relight)
                {
                    void Show(System.Drawing.Color[] colors, byte level)
                    {
                        wmi.SetZoneColors(NudgedColors(colors), relight ? (byte)0 : level);
                        System.Threading.Thread.Sleep(relight ? 250 : 60);
                        wmi.SetZoneColors(colors, level);
                    }

                    bool isMode = string.Equals(keyboard.EffectTag, "MODE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(keyboard.EffectTag, "HW:Mode", StringComparison.OrdinalIgnoreCase);
                    // Read on every pass: the charger can be unplugged while Windows starts.
                    bool onBattery = wmi.TryGetPowerStatus(out bool onAc, out _) && !onAc;
                    var (brightness, timeoutSeconds) = keyboard.ResolveForPowerSource(
                        onBattery, isMode ? cfg.Lighting.ModeBrightness : keyboard.Brightness);
                    appliedBrightness = brightness;

                    if (isMode)
                    {
                        byte activeMode = cfg.Session.ActivePowerMode;
                        var (z1, z2, z3, z4) = NitroController.Rgb.ModeKeyLighting.GetZoneColors(
                            activeMode,
                            new NitroController.Core.Configuration.DeviceLightingConfig { PowerModeColors = cfg.Lighting.PowerModeColors });
                        Show(new[]
                        {
                            System.Drawing.ColorTranslator.FromHtml(z1),
                            System.Drawing.ColorTranslator.FromHtml(z2),
                            System.Drawing.ColorTranslator.FromHtml(z3),
                            System.Drawing.ColorTranslator.FromHtml(z4)
                        }, brightness);
                    }
                    else if (keyboard.EffectTag.StartsWith("HW:", StringComparison.Ordinal)
                        && int.TryParse(keyboard.EffectTag.AsSpan(3), out int hwMode)
                        && hwMode != 0)
                    {
                        var color = System.Drawing.ColorTranslator.FromHtml(keyboard.SelectedColorHex);
                        byte speed = (byte)Math.Clamp((int)Math.Round(keyboard.Speed / 10.0), 1, 9);
                        byte direction = hwMode is 3 or 4 && keyboard.Direction is int dir
                            ? NitroController.Rgb.AcerHidLightingProtocol.NativeDirection(dir)
                            : (byte)1;
                        wmi.SetRgbMode(hwMode, color.R, color.G, color.B, brightness, speed, direction);
                    }
                    else
                    {
                        Show(keyboard.BuildEffectiveZoneColors(), brightness);
                    }

                    wmi.SetLedTimeoutSeconds(timeoutSeconds);

                    if (cover.Enabled && cover.Brightness > 0)
                    {
                        var coverColor = System.Drawing.ColorTranslator.FromHtml(cover.ColorHex);
                        wmi.SetLogoLighting(cover.Mode, coverColor.R, coverColor.G, coverColor.B, (byte)Math.Clamp(cover.Brightness, 0, 100), (byte)Math.Clamp(cover.Speed, 0, 100), true);
                    }
                }

                long firstPass = sw.ElapsedMilliseconds;
                for (int pass = 0; pass < BootLightingPassesMs.Length; pass++)
                {
                    long wait = firstPass + BootLightingPassesMs[pass] - sw.ElapsedMilliseconds;
                    if (wait > 0) System.Threading.Thread.Sleep((int)wait);
                    if (pass > 0 && IsAppRunningForAUser())
                    {
                        AppLogger.Log($"[BootLighting] A user signed in and the app took over after {pass} writes.");
                        break;
                    }
                    string before = wmi.DescribeKeyboardLighting();
                    ApplyOnce(relight: pass == BootLightingRelightPass);
                    AppLogger.Log($"[BootLighting] Write {pass + 1} at {Environment.TickCount64 / 1000}s after Windows " +
                        $"(effect={keyboard.EffectTag}, brightness={appliedBrightness}%, keyboard controller={wmi.IsEnekRgbAvailable}, " +
                        $"before: {before}, after: {wmi.DescribeKeyboardLighting()}, CPU {wmi.CpuTemp}°C, fans {wmi.CpuFanRpm}/{wmi.GpuFanRpm} RPM).");
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[BootLighting] Failed to apply pre-logon lighting: {ex.Message}");
            }
        }

        private bool _failureReported;
        private void ShowStartupFailure(Exception exception)
        {
            if (_failureReported) return;
            _failureReported = true;
            string report = Services.StartupDiagnostics.CreateReport(exception);
            try { MessageBox.Show(report, "Nitro-Controller could not start", MessageBoxButton.OK, MessageBoxImage.Error); }
            catch { /* Logging must still work when Windows cannot display a dialog. */ }
        }

        /// <summary>Without this a damaged settings file keeps the app from ever starting again. "No" leaves the file alone.</summary>
        private static void OfferToReplaceDamagedSettings()
        {
            try { _ = NitroController.Core.Configuration.ConfigurationService.Instance; }
            catch (Exception ex) when (NitroController.Core.Configuration.ConfigurationService.IsDamaged(ex))
            {
                AppLogger.Error($"[Settings] {ex.Message}");
                string language = Services.LocalizationService.Normalize(System.Globalization.CultureInfo.CurrentUICulture.Name);
                string Text(string english) => Services.UiText.For(language) is { } table && table.TryGetValue(english, out string? own) ? own : english;
                if (MessageBox.Show(Text(DamagedSettingsQuestion), "Nitro-Controller", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return; // The start then ends with the usual error message.

                string kept = NitroController.Core.Configuration.ConfigurationService.StartOver();
                AppLogger.Log($"[Settings] Started over with default settings; the damaged file is kept as '{kept}'.");
                NitroController.Core.Hardware.CpuDriverRuntime.ApplyAntiCheatSafeMode(
                    NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.AntiCheatSafeMode);
            }
        }

        internal const string DamagedSettingsQuestion =
            "The settings file is damaged, so Nitro-Controller cannot start with it.\n\nStart with default settings? The damaged file is kept next to it. Check Anti-Cheat Safe Mode afterwards: it may have been turned on.";

        /// <summary>
        /// Startup tasks of older versions run the app below normal priority. A game that keeps every core busy then
        /// stalls fan control for seconds, and the watchdog returns the fans to Auto although nothing is wrong.
        /// </summary>
        internal static void EnsureNormalPriority(System.Diagnostics.Process process)
        {
            try
            {
                if (process.PriorityClass is System.Diagnostics.ProcessPriorityClass.BelowNormal or System.Diagnostics.ProcessPriorityClass.Idle)
                    process.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        private void StartApplication(StartupEventArgs e)
        {
            using (var self = System.Diagnostics.Process.GetCurrentProcess()) EnsureNormalPriority(self);
            base.OnStartup(e);
            try
            {
                string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
                if (!string.IsNullOrWhiteSpace(exeDir) && Directory.Exists(exeDir))
                    Directory.SetCurrentDirectory(exeDir);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            if (NitroController.Core.Audio.DtsHelperProcess.TryHandle(e.Args, Console.Out))
            {
                Shutdown(0);
                return;
            }

            // Enforce Anti-Cheat Safe Mode (pure userspace) BEFORE any hardware or driver initialization.
            try
            {
                NitroController.Core.Hardware.CpuDriverRuntime.ApplyStoredSafeMode(
                    () => NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.AntiCheatSafeMode);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            if (e.Args.Any(a => string.Equals(a, "--apply-lighting", StringComparison.OrdinalIgnoreCase)))
            {
                ApplyBootLightingHeadless();
                Services.BootRuntimeCache.RemoveOlderVersions(Environment.ProcessPath, AppContext.BaseDirectory);
                Shutdown(0);
                return;
            }

            if (TryHandleFanGuardArg(e.Args))
            {
                Shutdown(0);
                return;
            }

            if (NitroController.Core.Services.CliCommandParser.TryParseAll(e.Args, out var cliCommands))
            {
                var (exitCode, output) = NitroController.Core.Services.CliCommandRunner.Run(
                    cliCommands,
                    IsAnotherInstanceRunning(),
                    // Mode switches can take several seconds while the EC settles.
                    cmd => NitroController.Core.Services.CliIpcService.SendCommandAsync(cmd, timeoutMs: 10_000).GetAwaiter().GetResult(),
                    ExecuteHeadlessCliCommand);
                WriteCliOutput(output);
                Shutdown(exitCode);
                return;
            }

            int testMediaIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--test-media", StringComparison.OrdinalIgnoreCase));
            if (testMediaIdx >= 0)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Services.LocalizationService.Initialize();
                Services.ThemeManager.LoadAndApply();
                Services.ThemeManager.RefreshWindowsAccent();
                var svc = new Services.MediaSessionService();
                Views.MediaFlyoutWindow.AttachService(svc);
                svc.Start();
                _ = Task.Run(async () =>
                {
                    await Task.Delay(350);
                    var snap = svc.GetCurrentSnapshotNow()
                        ?? new Services.MediaSnapshot("Spotify.exe", "Spotify", null, "1% Battery Girl", "Sān-Z", false, true, true, null, 0, 1);
                    Views.MediaFlyoutWindow.ShowSnapshot(snap, 4500);
                });
                var exitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4500) };
                exitTimer.Tick += (_, _) =>
                {
                    exitTimer.Stop();
                    Views.MediaFlyoutWindow.Shutdown();
                    svc.Dispose();
                    Shutdown(0);
                };
                exitTimer.Start();
                return;
            }

            int testOsdIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--test-osd", StringComparison.OrdinalIgnoreCase));
            if (testOsdIdx >= 0)
            {
                int percent = 50;
                if (testOsdIdx + 1 < e.Args.Length && int.TryParse(e.Args[testOsdIdx + 1], out int parsed))
                    percent = Math.Clamp(parsed, 0, 100);
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Services.LocalizationService.Initialize();
                Services.ThemeManager.LoadAndApply();
                Services.ThemeManager.RefreshWindowsAccent();
                Views.ModeToastWindow.ShowKeyboardBrightness(percent);
                var exitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) };
                exitTimer.Tick += (_, _) => { exitTimer.Stop(); Views.ModeToastWindow.Shutdown(); Shutdown(0); };
                exitTimer.Start();
                return;
            }

            bool isUpdatedRestart = e.Args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));

            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Deactivated += (_, _) =>
            {
                if (MainWindow is MainWindow mainWindow) mainWindow.QueueAutoHide();
            };

            // Single instance Mutex check (with bounded handoff wait on --updated restarts)
            bool acquiredMutex = TryAcquireSingleInstanceMutex(isUpdatedRestart ? 5000 : 0);
            _ownsSingleInstanceMutex = acquiredMutex;
            if (!acquiredMutex)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting("PreySense_Show_App_Event");
                    ev.Set();
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                Shutdown(0);
                return;
            }

            OfferToReplaceDamagedSettings();
            Services.LocalizationService.Initialize();
            Services.ThemeManager.LoadAndApply();
            _ = Task.Run(NitroController.Overlay.WinRing0Cleanup.RemoveInstalledDriver);

            // Start cross-process show event listener
            try
            {
                _showAppEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "PreySense_Show_App_Event");
                _showAppThread = new Thread(() =>
                {
                    while (!_exiting)
                    {
                        try
                        {
                            _showAppEvent.WaitOne();
                            if (_exiting || Dispatcher.HasShutdownStarted) break;
                            Dispatcher.BeginInvoke(() =>
                            {
                                if (MainWindow is MainWindow mw)
                                {
                                    mw.ShowAndRestore();
                                }
                            });
                        }
                        catch (ObjectDisposedException) { break; }
                        catch (ThreadAbortException) { break; }
                        catch (Exception ex)
                        {
                            AppLogger.Error($"Show-app listener stopped: {ex}");
                            break;
                        }
                    }
                })
                {
                    IsBackground = true,
                    Name = "NitroController_ShowAppListener"
                };
                _showAppThread.Start();
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            bool startMinimized = e.Args.Any(arg =>
                arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));

            // WPF's D3D9 display discovery can leave NVIDIA treating the process as a
            // legacy Direct3D application during an Advanced Optimus return.
            // Retain the system D3D11 runtime while windows exist (creates no graphics device).
            if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "d3d11.dll"), out _direct3D11Module))
                AppLogger.Log("Could not retain the Direct3D 11 runtime for Advanced Optimus compatibility.");

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            _mainViewModel = mainWindow.DataContext as ViewModels.MainViewModel;

            // Start single-instance Named Pipe CLI IPC server for primary instance.
            if (_mainViewModel is not null)
            {
                try
                {
                    _mainViewModel.ExitRequested = mainWindow.QuitApplication;
                    _cliIpcServer = new NitroController.Core.Services.CliIpcService();
                    _cliIpcServer.StartServer(cmd => _mainViewModel.ExecuteCliCommandAsync(cmd));
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"[CLI] Failed to start IPC server: {ex.Message}");
                }
            }

            // Prepare out-of-process FanGuard watchdog (started on-demand only when custom/manual fan override is active).
            _fanGuardHost = new NitroController.Core.Services.FanGuardHost();
            if (_mainViewModel is not null)
            {
                _fanGuardHost.IsFanLoopAlive = _mainViewModel.IsFanLoopProgressing;
                _mainViewModel.FanGuardDemandHandler = SyncFanGuardState;
            }

            // Hidden launches must initialize without waiting for WPF Loaded.
            _mainViewModel?.NotifyApplicationReady();
            if (_mainViewModel is { RequiresFanGuard: true })
                SyncFanGuardState(true);

            Services.OverlayBridge.StartIfNeeded();

            // Start Windows SMTC media watcher only when enabled (on-demand when toggled on in Settings).
            try
            {
                var generalCfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
                var mediaSvc = new Services.MediaSessionService
                {
                    AutoShowOnTrackChange = generalCfg.MediaFlyoutAutoShowOnTrackChange
                };
                mediaSvc.MediaChanged += snapshot =>
                {
                    if (NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.MediaFlyoutEnabled)
                        Views.MediaFlyoutWindow.ShowSnapshot(snapshot);
                };
                Views.MediaFlyoutWindow.AttachService(mediaSvc);
                MediaSession = mediaSvc;
                mediaSvc.Enabled = generalCfg.MediaFlyoutEnabled;
                if (mediaSvc.Enabled)
                    mediaSvc.Start();
            }
            catch (Exception ex)
            {
                AppLogger.Error($"MediaSessionService startup failed: {ex.Message}");
            }

            // Background update check scheduled after startup
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(3000);
                    await Services.UpdateCheckService.CheckForUpdatesAsync(isManualCheck: false);
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            });

            Services.MemoryOptimizer.SchedulePostStartupOptimization();

            if (startMinimized)
            {
                // Ensure HWND/tray exist without a taskbar button; stay tray-only until opened.
                mainWindow.ShowInTaskbar = false;
                mainWindow.WindowState = WindowState.Normal;
                mainWindow.Hide();
            }
            else
            {
                mainWindow.ShowAndRestore();
                // Prompt user to install signed PawnIO driver on first launch if missing.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(800);
                        await Services.PawnIoSetupService.CheckAndPromptAsync(mainWindow);
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                });
            }

            _startupCompleted = true;
            // Only now: a version that fails to start must leave the previous exe in place.
            _ = Task.Run(() =>
            {
                Services.InstalledVersionEntry.Update(Environment.ProcessPath, Services.UpdateCheckService.CurrentVersion);
                return Services.UpdateInstaller.CleanUpLeftoversAsync(Environment.ProcessPath, TimeSpan.FromSeconds(2));
            });
        }

        private static bool TryAcquireSingleInstanceMutex(int maxWaitMs)
        {
            var mutex = new Mutex(false, SingleInstanceMutexName);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (true)
                {
                    try
                    {
                        int remaining = maxWaitMs <= 0 ? 0 : Math.Max(0, maxWaitMs - (int)sw.ElapsedMilliseconds);
                        if (mutex.WaitOne(remaining))
                        {
                            _singleInstanceMutex = mutex;
                            return true;
                        }
                    }
                    catch (AbandonedMutexException)
                    {
                        _singleInstanceMutex = mutex;
                        return true;
                    }

                    if (sw.ElapsedMilliseconds >= maxWaitMs)
                    {
                        mutex.Dispose();
                        return false;
                    }
                    Thread.Sleep(50);
                }
            }
            catch
            {
                mutex.Dispose();
                return false;
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _exiting = true;
            if (!_ownsSingleInstanceMutex && Interlocked.CompareExchange(ref _hardwareShutdownDone, 0, 0) == 0)
            {
                // Secondary instance exiting after signaling primary: do NOT touch hardware state.
                _singleInstanceMutex?.Dispose();
                base.OnExit(e);
                return;
            }

            try { _showAppEvent?.Set(); } catch (ObjectDisposedException) { }
            try
            {
                ExecuteHardwareShutdownOnce(persistSession: true, fromUiThread: true);
            }
            catch (Exception ex) { AppLogger.Error($"Application exit cleanup failed: {ex}"); }
            finally
            {
                try { _showAppEvent?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                _showAppEvent = null;
                ReleaseSingleInstanceMutex();
            }

            try { base.OnExit(e); }
            finally
            {
                if (_direct3D11Module != 0)
                {
                    NativeLibrary.Free(_direct3D11Module);
                    _direct3D11Module = 0;
                }
            }
        }

        private static bool TryHandleFanGuardArg(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], "--fanguard", StringComparison.OrdinalIgnoreCase))
                    continue;
                int parentPid = i + 1 < args.Length && int.TryParse(args[i + 1], out int p) ? p : 0;
                string pipeName = i + 2 < args.Length ? args[i + 2] : $"{NitroController.Core.Services.FanGuardHost.PipePrefix}{parentPid}";
                NitroController.Core.Hardware.PreySenseDriverService.CanAdoptRunningService = false;
                NitroController.Core.Services.FanGuardClient.Run(
                    parentPid,
                    pipeName,
                    NitroController.Core.Services.FanGuardClient.RestoreSystemFansToAuto,
                    applySafeMode: NitroController.Core.Hardware.CpuDriverRuntime.ApplyAntiCheatSafeMode);
                return true;
            }
            return false;
        }

        internal static bool TryParseModeCliArg(string value, out byte mode)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "quiet": case "silent": case "0": mode = 0; return true;
                case "balanced": case "default": case "1": mode = 1; return true;
                case "performance": case "perf": case "4": mode = 4; return true;
                case "turbo": case "5": mode = 5; return true;
                case "eco": case "6": mode = 6; return true;
                default: mode = 1; return false;
            }
        }

        private static bool IsAnotherInstanceRunning()
        {
            try
            {
                if (!Mutex.TryOpenExisting(SingleInstanceMutexName, out var mutex))
                    return false;
                mutex.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true; // Exists, but owned by a differently privileged instance.
            }
        }

        /// <summary>Applies one CLI command directly to the hardware. Only valid when no app instance is running.</summary>
        private static string ExecuteHeadlessCliCommand(NitroController.Core.Services.CliCommand cmd)
        {
            using var wmi = new NitroController.Helpers.WmiController();
            string value = cmd.Value ?? string.Empty;
            bool ok;
            string label;
            switch (cmd.Kind)
            {
                case NitroController.Core.Services.CliCommandKind.SetMode when TryParseModeCliArg(value, out byte mode):
                    ok = wmi.SetPowerMode(mode);
                    label = $"Mode={value}";
                    break;
                case NitroController.Core.Services.CliCommandKind.SetFan when value is "Auto" or "Max":
                    ok = wmi.SetFanBehavior(value == "Max" ? (byte)1 : (byte)0);
                    label = $"Fan={value}";
                    break;
                case NitroController.Core.Services.CliCommandKind.SetBatteryLimit:
                    ok = NitroController.Battery.BatteryControl.SetBatteryLimit(wmi, value == "80" ? 1 : 0);
                    label = $"BatteryLimit={value}%";
                    break;
                default:
                    return $"ERROR: Unsupported headless command '{cmd.Kind}'.";
            }

            AppLogger.Log($"[CLI] Headless {label}: {(ok ? "applied" : "rejected by firmware")}.");
            return ok ? $"OK: {label}" : $"ERROR: Firmware did not accept {label}.";
        }
    }
}
