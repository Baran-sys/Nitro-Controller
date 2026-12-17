using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace PreySense.Frontend
{
    public partial class App : Application
    {
        public static bool SuppressAutoHide { get; set; }
        private static Mutex? _singleInstanceMutex;
        private static EventWaitHandle? _showAppEvent;
        private static Thread? _showAppThread;
        private static volatile bool _exiting;
        private static bool _ownsSingleInstanceMutex;
        private static volatile bool _startupCompleted;

        private void EmergencyRestoreHardwareState()
        {
            if (!_ownsSingleInstanceMutex) return;
            try
            {
                if (MainWindow?.DataContext is ViewModels.MainViewModel vm)
                {
                    try { vm.ReleaseCustomFans(); } catch { }
                    try { vm.SmartBoost?.Reset(); } catch { }
                }
            }
            catch { }
            try { PreySense.Gpu.NvidiaGpuControl.Shared.ResetClocks(); } catch { }
            try { PreySense.Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling(); } catch { }
            try { PreySense.Gpu.NvmlHelper.Shutdown(); } catch { }
            try { PreySense.Core.Hardware.CpuDriverRuntime.Dispose(); } catch { }
        }

        public App()
        {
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

        protected override void OnStartup(StartupEventArgs e)
        {
            try { StartApplication(e); }
            catch (Exception ex)
            {
                ShowStartupFailure(ex);
                Shutdown(1);
            }
        }

        private static void ApplyBootLightingHeadless()
        {
            try
            {
                var cfg = PreySense.Core.Configuration.ConfigurationService.Instance.GetCurrent();
                var keyboard = cfg.Lighting.Keyboard;
                var cover = cfg.Lighting.Cover;
                using var wmi = new PreySense.Helpers.WmiController();

                bool isMode = string.Equals(keyboard.EffectTag, "MODE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(keyboard.EffectTag, "HW:Mode", StringComparison.OrdinalIgnoreCase);
                byte brightness = (byte)Math.Clamp(isMode ? cfg.Lighting.ModeBrightness : keyboard.Brightness, 0, 100);

                if (isMode)
                {
                    byte activeMode = cfg.Session.ActivePowerMode;
                    var (z1, z2, z3, z4) = PreySense.Rgb.ModeKeyLighting.GetZoneColors(
                        activeMode,
                        new PreySense.Core.Configuration.DeviceLightingConfig { PowerModeColors = cfg.Lighting.PowerModeColors });
                    wmi.SetZoneColors(new[]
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
                        ? PreySense.Rgb.AcerHidLightingProtocol.NativeDirection(dir)
                        : (byte)1;
                    wmi.SetRgbMode(hwMode, color.R, color.G, color.B, brightness, speed, direction);
                }
                else
                {
                    wmi.SetZoneColors(new[]
                    {
                        System.Drawing.ColorTranslator.FromHtml(keyboard.Zone1ColorHex),
                        System.Drawing.ColorTranslator.FromHtml(keyboard.Zone2ColorHex),
                        System.Drawing.ColorTranslator.FromHtml(keyboard.Zone3ColorHex),
                        System.Drawing.ColorTranslator.FromHtml(keyboard.Zone4ColorHex)
                    }, brightness);
                }

                wmi.SetLedTimeoutSeconds(keyboard.BacklightTimeoutSeconds);

                if (cover.Enabled && cover.Brightness > 0)
                {
                    var coverColor = System.Drawing.ColorTranslator.FromHtml(cover.ColorHex);
                    wmi.SetLogoLighting(cover.Mode, coverColor.R, coverColor.G, coverColor.B, (byte)Math.Clamp(cover.Brightness, 0, 100), (byte)Math.Clamp(cover.Speed, 0, 100), true);
                }

                AppLogger.Log($"[BootLighting] Applied saved pre-logon lighting (effect={keyboard.EffectTag}, brightness={brightness}%).");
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
            try { MessageBox.Show(report, "PreySense could not start", MessageBoxButton.OK, MessageBoxImage.Error); }
            catch { /* Logging must still work when Windows cannot display a dialog. */ }
        }

        private void StartApplication(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
                if (!string.IsNullOrWhiteSpace(exeDir) && Directory.Exists(exeDir))
                    Directory.SetCurrentDirectory(exeDir);
            }
            catch { }

            if (e.Args.Any(a => string.Equals(a, "--apply-lighting", StringComparison.OrdinalIgnoreCase)))
            {
                ApplyBootLightingHeadless();
                Shutdown(0);
                return;
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Deactivated += (_, _) =>
            {
                if (MainWindow is MainWindow mainWindow) mainWindow.QueueAutoHide();
            };

            // Single instance Mutex check
            _singleInstanceMutex = new Mutex(true, "PreySenseApp_Unique_System_Mutex_999", out bool createdNew);
            _ownsSingleInstanceMutex = createdNew;
            if (!createdNew)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting("PreySense_Show_App_Event");
                    ev.Set();
                }
                catch { }

                Shutdown(0);
                return;
            }

            Services.LocalizationService.Initialize();
            Services.ThemeManager.LoadAndApply();
            _ = Task.Run(PreySense.Overlay.WinRing0Cleanup.RemoveInstalledDriver);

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
                    Name = "PreySense_ShowAppListener"
                };
                _showAppThread.Start();
            }
            catch { }

            bool startMinimized = e.Args.Any(arg =>
                arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/hidden", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            // Hidden launches must initialize without waiting for WPF Loaded.
            ((ViewModels.MainViewModel)mainWindow.DataContext).NotifyApplicationReady();
            Services.OverlayBridge.StartIfNeeded();

            // Background update check scheduled after startup
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(3000);
                    await Services.UpdateCheckService.CheckForUpdatesAsync(isManualCheck: false);
                }
                catch { }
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
                    catch { }
                });
            }

            _startupCompleted = true;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _exiting = true;
            if (!_ownsSingleInstanceMutex)
            {
                // Secondary instance exiting after signaling primary: do NOT touch hardware state.
                _singleInstanceMutex?.Dispose();
                base.OnExit(e);
                return;
            }

            try { _showAppEvent?.Set(); } catch (ObjectDisposedException) { }
            try
            {
                if (MainWindow?.DataContext is ViewModels.MainViewModel vm)
                {
                    vm.PersistSessionSettings();
                    vm.ReleaseCustomFans();
                    vm.SmartBoost?.Reset();
                }
                Views.ModeToastWindow.Shutdown();
                PreySense.Gpu.NvidiaGpuControl.Shared.ResetClocks();
                PreySense.Gpu.NvidiaGpuControl.Shared.ResetGpuClockCeiling();
                PreySense.Gpu.NvmlHelper.Shutdown();
                PreySense.Core.Hardware.CpuDriverRuntime.Dispose();
            }
            catch (Exception ex) { AppLogger.Error($"Application exit cleanup failed: {ex}"); }
            finally
            {
                _showAppEvent?.Dispose();
                if (_ownsSingleInstanceMutex) _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
            }

            base.OnExit(e);
        }
    }
}
