using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Frontend
{
    public partial class MainWindow : Window
    {
        private Services.KeyboardHook? _keyboardHook;
        private NitroController.Core.Input.FnFunctionStateWatcher? _fnFunctionWatcher;
        private Services.TrayIconManager? _trayIconManager;
        private System.Windows.Interop.HwndSource? _hwndSource;
        private Services.HidDeviceArrivalWatcher? _hidArrivalWatcher;
        private bool _isExplicitExit = false;
        private readonly WindowVisibilitySession<Window> _visibilitySession = new();
        private readonly Dictionary<Type, Window> _toolWindows = new();
        private Window? _lastActiveWindow;
        private ForegroundWindowEvents? _windowActivityEvents;
        private bool _insertLockState;
        private bool? _lastInsertApiState;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        public MainWindow() => InitializeMainWindow(hardwareOverride: null);

        internal MainWindow(IHardwareService hardwareService) =>
            InitializeMainWindow(hardwareOverride: hardwareService ?? throw new ArgumentNullException(nameof(hardwareService)));

        private void InitializeMainWindow(IHardwareService? hardwareOverride)
        {
            InitializeComponent();
            Activated += (_, _) =>
            {
                _lastActiveWindow = this;
                _visibilitySession.RecordForeground(true);
            };
            void SyncMainWindowTelemetry()
            {
                if (DataContext is MainViewModel viewModel)
                    viewModel.SetMainWindowTelemetryVisible(IsVisible && WindowState != WindowState.Minimized);
            }
            StateChanged += (_, _) => SyncMainWindowTelemetry();
            _trayAnchor = new TrayAnchor(this);
            WindowPlacement.KeepGrowthOnScreen(this);
            IsVisibleChanged += (_, _) =>
            {
                SyncMainWindowTelemetry();
                _windowActivityEvents?.Dispose();
                _windowActivityEvents = IsVisible
                    ? new ForegroundWindowEvents(window =>
                    {
                        _visibilitySession.RecordForeground(IsApplicationForeground(window));
                        QueueAutoHide();
                    })
                    : null;
                if (!IsVisible && !_isExplicitExit)
                    MemoryOptimizer.ScheduleBackgroundTrim(delayMs: 300, aggressiveWorkingSetTrim: true);
            };

            var helper = new System.Windows.Interop.WindowInteropHelper(this);
            IntPtr hWnd = helper.EnsureHandle();

            bool isTestHost = hardwareOverride is MockHardwareService;
            if (!isTestHost)
            {
                bool initialTrayVisible = true;
                try
                {
                    initialTrayVisible = !NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General.DisableTrayIcon;
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                _trayIconManager = new Services.TrayIconManager(hWnd, onOpen: ShowAndRestore, onQuit: QuitApplication, initiallyVisible: initialTrayVisible);
                _hwndSource = System.Windows.Interop.HwndSource.FromHwnd(hWnd);
                _hwndSource?.AddHook(_trayIconManager.WndProc);
                try { _hidArrivalWatcher = new Services.HidDeviceArrivalWatcher(hWnd); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }

            IHardwareService hw;
            string? hardwareFallbackWarning = null;
            if (hardwareOverride is not null)
            {
                hw = hardwareOverride;
            }
            else
            {
                try
                {
                    hw = new ProductionHardwareService();
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"Hardware initialization failed; falling back to simulated mode: {ex}");
                    hardwareFallbackWarning = "Hardware initialization failed. Running in simulated mode — fan and power controls are inactive.";
                    hw = new MockHardwareService();
                }
            }

            NitroController.Core.Diagnostics.ExternalTuningLock.Enabled = hw is not MockHardwareService;
            var vm = new MainViewModel(hw);
            if (hardwareFallbackWarning is not null)
            {
                vm.DiagnosticMessage = hardwareFallbackWarning; // Only logged: status notices are off in simulated mode.
                IsVisibleChanged += (_, _) =>
                {
                    if (IsVisible) Views.ModeToastWindow.ShowNotice(LocalizationService.Translate(hardwareFallbackWarning));
                };
            }
            if (!isTestHost)
            {
                vm.WelcomeHandler = ShowWelcome;
                vm.TrayIconVisibilityHandler = visible => _trayIconManager?.SetVisible(visible);
                vm.TrayCpuTempDisplayHandler = show =>
                {
                    var snap = NitroController.Core.Services.TelemetryCoordinator.CurrentSnapshot;
                    _trayIconManager?.SetShowCpuTemperature(show, snap.IsValid ? snap.CpuTemp : null);
                };
                _trayIconManager?.SetShowCpuTemperature(vm.IsShowCpuTempInTrayEnabled);
                _trayIconManager?.SetMenuCallbacks(new Services.TrayIconManager.TrayMenuCallbacks
                {
                    GetState = () =>
                    {
                        var modes = new List<(byte, string)>();
                        foreach (byte m in NitroController.Mode.ProfileManager.AllModes)
                        {
                            if (vm.IsPowerModeSupported(m))
                                modes.Add((m, LocalizationService.Translate(NitroController.Mode.ProfileManager.ModeToProfileName(m))));
                        }
                        return new Services.TrayIconManager.TrayMenuSnapshot(
                            SupportedModes: modes,
                            ActiveMode: (byte)vm.ActivePowerMode,
                            ActiveFanMode: vm.GetActiveFanControlModeLabel(),
                            IsBatteryLimitEnabled: vm.IsBatteryLimitEnabled,
                            IsOneTimeFullChargeActive: vm.IsOneTimeFullChargeActive,
                            IsOverlayActive: OverlayBridge.ShouldRun,
                            IsKeepAwakeEnabled: vm.IsKeepAwakeEnabled,
                            IsRgbAvailable: vm.HardwareService.IsRgbAvailable,
                            IsKeyboardOff: vm.IsKeyboardLightingOff,
                            IsWinKeyLocked: vm.IsWinKeyLocked);
                    },
                    OnSelectMode = mode => RunOnUi(() => { _ = vm.SetModeAsync(mode); }),
                    OnSelectFanMode = modeName => RunOnUi(() => { _ = vm.ApplyQuickFanModeAsync(modeName); }),
                    OnToggleBatteryLimit = () => RunOnUi(() => { _ = vm.ToggleBatteryLimitAsync(); }),
                    OnToggleOneTimeFullCharge = () => RunOnUi(() => { _ = vm.ToggleOneTimeFullChargeAsync(); }),
                    OnToggleOverlay = () => RunOnUi(OverlayBridge.Toggle),
                    OnToggleKeepAwake = () => RunOnUi(vm.ToggleKeepAwake),
                    OnToggleKeyboardOff = () => RunOnUi(vm.ToggleKeyboardLightingOff),
                    OnToggleWinKeyLock = () => RunOnUi(() => vm.IsWinKeyLocked = !vm.IsWinKeyLocked)
                });
                NitroController.Core.Services.TelemetryCoordinator.SnapshotAvailable += OnTrayTelemetrySnapshot;
            }
            vm.ToggleWindowHandler = ToggleAppVisibility;
            DataContext = vm;
            ApplyResponsivePercentageSize();

            // Setup Predator Sense Key & Combos
            if (!isTestHost)
            try
            {
                _keyboardHook = new Services.KeyboardHook(
                    onPredatorSensePressed: ToggleAppVisibility,
                    onPredatorNumberPressed: number =>
                    {
                        byte mode = number switch
                        {
                            1 => 0x06, // Eco
                            2 => 0x00, // Quiet
                            3 => 0x01, // Balanced
                            4 => 0x04, // Performance
                            5 => 0x05, // Turbo
                            _ => 0xFF
                        };
                        if (mode != 0xFF)
                        {
                            RunOnUi(() =>
                            {
                                if (DataContext is MainViewModel mvm)
                                {
                                    _ = mvm.SetModeAsync(mode);
                                }
                            });
                        }
                    },
                    onPredatorRPressed: () =>
                    {
                        RunOnUi(OverlayBridge.Toggle);
                    },
                    onModeKeyPressed: () =>
                    {
                        RunOnUi(() =>
                        {
                            if (DataContext is MainViewModel mvm)
                                mvm.HandleModeKeyPressed();
                        });
                    },
                    onBrightnessDelta: delta =>
                    {
                        RunOnUi(() =>
                        {
                            if (DataContext is MainViewModel mvm)
                                mvm.HandleFnBrightness(delta, "Keyboard");
                        });
                    },
                    onLockKeyToggled: HandleLockKeyToggled,
                    onMediaKeyPressed: () => App.MediaSession?.NotifyMediaKeyPressed(),
                    onFnFunctionKeyPressed: kind => _fnFunctionWatcher?.NotifyHotkeyPressed(kind),
                    onModeCycleHotkey: () => RunOnUi(() => (DataContext as MainViewModel)?.HandleModeCycleHotkey()));
                _fnFunctionWatcher = new NitroController.Core.Input.FnFunctionStateWatcher();
                _fnFunctionWatcher.StateChanged += (kind, isActive) =>
                    Views.ModeToastWindow.ShowFnFunctionState(kind, isActive);
                if (DataContext is MainViewModel hookVm)
                {
                    hookVm.IsKeyboardHookInstalledProvider = () => _keyboardHook?.IsHookInstalled == true;
                    hookVm.KeyboardHookInstance = _keyboardHook;
                    hookVm.AcerWmiHotKeyReceived += OnAcerWmiHotKeyReceived;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }


            StateChanged += (_, _) =>
            {
                if (WindowState == WindowState.Minimized)
                    HideApplicationWindowsForAutoHide();
            };

            Closed += (s, e) =>
            {
                CancelHiddenToolWindowCleanup();
                _windowActivityEvents?.Dispose();
                _windowActivityEvents = null;
                _hidArrivalWatcher?.Dispose();
                _hidArrivalWatcher = null;
                if (DataContext is MainViewModel closingVm)
                    closingVm.AcerWmiHotKeyReceived -= OnAcerWmiHotKeyReceived;
                _fnFunctionWatcher?.Dispose();
                _fnFunctionWatcher = null;
                _keyboardHook?.Dispose();
                _keyboardHook = null;
                NitroController.Core.Services.TelemetryCoordinator.SnapshotAvailable -= OnTrayTelemetrySnapshot;
                if (_hwndSource is not null && _trayIconManager is not null)
                    _hwndSource.RemoveHook(_trayIconManager.WndProc);
                _hwndSource = null;
                _trayIconManager?.Dispose();
                _trayIconManager = null;
                OverlayBridge.Dispose();
                vm.Dispose();
            };
        }

        private void OnAcerWmiHotKeyReceived(object? sender, NitroController.HotKeyEventArgs e)
        {
            _fnFunctionWatcher?.NotifyAcerWmiHotKey(e.Category, e.SubEventId, e.Parameter);
        }

        private void HandleLockKeyToggled(int vkCode)
        {
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(25).ConfigureAwait(false);
                RunOnUi(() =>
                {
                    if (_isExplicitExit) return;
                    bool isOn;
                    if (vkCode == 0x2D) // VK_INSERT
                    {
                        bool apiState = (GetKeyState(vkCode) & 0x0001) != 0;
                        if (_lastInsertApiState.HasValue && _lastInsertApiState.Value != apiState)
                            _insertLockState = apiState;
                        else
                            _insertLockState = !_insertLockState;
                        _lastInsertApiState = apiState;
                        isOn = _insertLockState;
                    }
                    else
                    {
                        isOn = (GetKeyState(vkCode) & 0x0001) != 0;
                    }
                    Views.ModeToastWindow.ShowLockKeyState(vkCode, isOn);
                });
            });
        }

        private void OnTrayTelemetrySnapshot(NitroController.Core.Services.TelemetrySnapshot snapshot)
        {
            if (_trayIconManager is null || !snapshot.IsValid) return;
            RunOnUi(() =>
            {
                if (_trayIconManager is null) return;
                if (DataContext is ViewModels.MainViewModel vm)
                {
                    _trayIconManager.UpdateLiveTooltip(vm.PowerModeName, snapshot.CpuTemp, snapshot.GpuTemp, snapshot.CpuRpm);
                    if (vm.IsShowCpuTempInTrayEnabled)
                        _trayIconManager.UpdateCpuTemperature(snapshot.CpuTemp);
                }
            });
        }

        private void RunOnUi(Action action)
        {
            if (Dispatcher.CheckAccess())
                action();
            else
                _ = Dispatcher.BeginInvoke(action);
        }

        public void QuitApplication()
        {
            RunOnUi(async () =>
            {
                if (_isExplicitExit) return;
                if (_toolWindows.Values.OfType<Views.GamesWindow>().FirstOrDefault() is { } games && !games.ConfirmUnsavedEdits())
                {
                    ShowAndRestore();
                    return;
                }
                _isExplicitExit = true;
                try
                {
                    if (DataContext is MainViewModel vm)
                    {
                        await vm.PrepareGameModeShutdownAsync();
                    }
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
                Close();
                Application.Current.Shutdown();
            });
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExplicitExit)
            {
                e.Cancel = true;
                HideApplicationWindowsForAutoHide();
                return;
            }
            base.OnClosing(e);
        }

        private void ApplyResponsivePercentageSize()
        {
            var workArea = SystemParameters.WorkArea;
            Width = 455;
            double h = double.IsNaN(Height) || Height <= 0 ? 500 : Height;
            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = Math.Max(workArea.Top + 40, workArea.Top + (workArea.Height - h) / 2);
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            ShowToolWindow<Views.SettingsWindow>();
        }

        private void ModeSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel vm)
                vm.EnsureGpuHardwareInitialized();

            ShowModeSettingsWindow();
        }

        private void GamesButton_Click(object sender, RoutedEventArgs e) =>
            ShowToolWindow<Views.GamesWindow>();

        private void FansButton_Click(object sender, RoutedEventArgs e) =>
            ShowToolWindow<Views.FanCurveWindow>();

        private void ShowModeSettingsWindow() => ShowToolWindow<Views.ModeSettingsWindow>();

        private void KeyboardButton_Click(object sender, RoutedEventArgs e)
        {
            ShowToolWindow<Views.KeyboardWindow>();
        }

        private void MetricsButton_Click(object sender, RoutedEventArgs e)
        {
            ShowToolWindow<Views.MetricsWindow>();
        }

        private void ShowToolWindow<TWindow>() where TWindow : Window, new()
        {
            if (_isExplicitExit) return;
            if (!_toolWindows.TryGetValue(typeof(TWindow), out Window? window))
            {
                window = new TWindow { Owner = this, DataContext = DataContext, ShowInTaskbar = false };
                _toolWindows.Add(typeof(TWindow), window);
                WindowPlacement.KeepGrowthOnScreen(window);
                window.Activated += (_, _) => _lastActiveWindow = window;
                window.Closing += (_, _) => GuardToolWindowClose();
                window.Closed += (_, _) =>
                {
                    _toolWindows.Remove(typeof(TWindow));
                    MemoryOptimizer.ScheduleBackgroundTrim(delayMs: 250, aggressiveWorkingSetTrim: false);
                };
            }
            window.Topmost = true;
            if (!window.IsVisible)
            {
                Services.FluentWindowAnimator.PrepareWindowEnter(window, fromOffsetYDips: 12.0, fromScale: 0.98);
                Services.WindowSystemShadow.SuppressBorderNow(window);
                window.Show();
                Services.WindowSystemShadow.SuppressBorderNow(window);
                Services.FluentWindowAnimator.AnimateWindowEnter(window, fromOffsetYDips: 12.0, fromScale: 0.98, durationMs: 195);
            }
            ForceToForeground(window);
        }

        private void QuitButton_Click(object sender, RoutedEventArgs e)
        {
            QuitApplication();
        }
    }
}
