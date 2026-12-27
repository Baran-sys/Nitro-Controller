using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NitroController.Frontend.Views
{
    public partial class ModeToastWindow : Window
    {
        private const int GwlExStyle = -20;
        private const int WsExTransparent = 0x00000020;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExNoActivate = 0x08000000;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpShowWindow = 0x0040;
        private static readonly IntPtr HwndTopmost = new(-1);
        private const uint MonitorDefaultToNearest = 2;
        private const double PillCornerRadiusDips = 16.0;
        private const double NativeOsdBottomInsetDips = 72.0;
        private const double TaskbarTopGapDips = 8.0;
        private const double WorkAreaBottomGapDips = 16.0;
        private const double HiddenTaskbarBottomGapDips = 20.0;
        private const double TaskbarVisibleMinHeightDips = 20.0;
        private const double EdgeOffsetPhysicalPixels = 14;
        private const double AccentTrackReferenceWidth = 110.0;

        private const string InfoIconPath =
            "M11,9H13V7H11M12,20C7.59,20 4,16.41 4,12C4,7.59 7.59,4 12,4C16.41,4 20,7.59 20,12C20,16.41 16.41,20 12,20M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2M11,17H13V11H11V17Z";
        private const string WarningIconPath =
            "M12,2L1,21H23M12,6L19.53,19H4.47M11,10V14H13V10M11,16V18H13V16";
        private const string CapsLockIconPath =
            "M12,8.41L16.59,13L18,11.58L12,5.58L6,11.58L7.41,13L12,8.41M6,18H18V16H6V18Z";
        private const string NumLockIconPath =
            "M5.41,21L6.12,17H2.12L2.47,15H6.47L7.53,9H3.53L3.88,7H7.88L8.59,3H10.59L9.88,7H15.88L16.59,3H18.59L17.88,7H21.88L21.53,9H17.53L16.47,15H20.47L20.12,17H16.12L15.41,21H13.41L14.12,17H8.12L7.41,21H5.41M9.53,9L8.47,15H14.47L15.53,9H9.53Z";
        private const string ScrollLockIconPath =
            "M12,2L8,6H11V18H8L12,22L16,18H13V6H16L12,2Z";
        private const string InsertKeyIconPath =
            "M9,4V6H11V18H9V20H15V18H13V6H15V4H9Z";
        private const string KeyboardBrightnessIconPath =
            "M4,15H20V17H4V15M11,6H13V10H11V6M5.64,8.05L7.05,6.64L9.88,9.46L8.46,10.88L5.64,8.05M18.36,8.05L15.54,10.88L14.12,9.46L16.95,6.64L18.36,8.05M2,12H5V14H2V12M19,12H22V14H19V12Z";
        private const string TouchpadIconPath =
            "M4,5H20A2,2 0 0,1 22,7V17A2,2 0 0,1 20,19H4A2,2 0 0,1 2,17V7A2,2 0 0,1 4,5M4,7V13H20V7H4M4,15V17H11V15H4M13,15V17H20V15H13Z";
        private const string MicOnIconPath =
            "M12,2A3,3 0 0,1 15,5V11A3,3 0 0,1 12,14A3,3 0 0,1 9,11V5A3,3 0 0,1 12,2M19,11C19,14.53 16.39,17.44 13,17.93V21H11V17.93C7.61,17.44 5,14.53 5,11H7A5,5 0 0,0 12,16A5,5 0 0,0 17,11H19Z";
        private const string MicOffIconPath =
            "M19,11C19,12.19 18.66,13.3 18.1,14.28L16.87,13.05C17.14,12.43 17.3,11.74 17.3,11H19M15,11.16L9,5.18V5A3,3 0 0,1 12,2A3,3 0 0,1 15,5V11L15,11.16M4.27,3L21,19.73L19.73,21L15.54,16.81C14.77,17.27 13.91,17.58 13,17.72V21H11V17.72C7.72,17.23 5,14.41 5,11H6.7C6.7,14 9.24,16.1 12,16.1C12.81,16.1 13.6,15.91 14.31,15.58L12.65,13.92L12,14A3,3 0 0,1 9,11V10.28L3,4.27L4.27,3Z";

        public static readonly string[] SupportedPositions =
        {
            "BottomCenter",
            "TopCenter",
            "TopRight",
            "BottomRight",
            "Off"
        };

        private static readonly Duration BarAnimDuration = new(TimeSpan.FromMilliseconds(180));
        private static ModeToastWindow? _currentToast;
        private static string? _lastNoticeMessage;
        private static long _lastNoticeTicks;

        private static readonly TimeSpan IdleReleaseDelay = TimeSpan.FromSeconds(45);
        private readonly DispatcherTimer _hideTimer;
        private readonly DispatcherTimer _idleReleaseTimer;
        private readonly Services.OsdCompositionBackdrop _compositionBackdrop = new();
        private bool _isShuttingDown;
        private bool _isHiding;
        private bool _lastIsTop;
        private string? _activeToastGroup;
        private int _displayGeneration;

        public ModeToastWindow()
        {
            InitializeComponent();
            _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            _hideTimer.Tick += OnHideTimerTick;
            _idleReleaseTimer = new DispatcherTimer { Interval = IdleReleaseDelay };
            _idleReleaseTimer.Tick += OnIdleReleaseTimerTick;
        }

        internal static void RefreshTheme()
        {
            _currentToast?.SyncGlassBackdrop();
        }

        private Services.OsdCompositionBackdrop? ActiveBackdrop =>
            Services.ThemeManager.IsGlassEffectEnabled ? _compositionBackdrop : null;

        private void ApplySurfaceAppearance()
        {
            bool isLight = Services.ThemeManager.IsLightTheme;
            if (Services.ThemeManager.IsGlassEffectEnabled)
            {
                ToastBorder.Background = Brushes.Transparent;
                ToastBorder.BorderBrush = isLight
                    ? new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00))
                    : new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            }
            else
            {
                // Solid WinUI 3 flyout pill surface when Blur is disabled.
                ToastBorder.Background = isLight
                    ? new SolidColorBrush(Color.FromRgb(0xF9, 0xF9, 0xF9))
                    : new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
                ToastBorder.BorderBrush = isLight
                    ? new SolidColorBrush(Color.FromArgb(0x24, 0x00, 0x00, 0x00))
                    : new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
                _compositionBackdrop.Hide();
            }
        }

        private void SyncGlassBackdrop()
        {
            ApplySurfaceAppearance();
            if (!Services.ThemeManager.IsGlassEffectEnabled)
                return;

            if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0)
                return;

            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
                return;

            uint dpi = GetDpiForWindow(handle);
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;
            int physX = (int)Math.Round(Left * scale);
            int physY = (int)Math.Round(Top * scale);
            int physW = Math.Max(1, (int)Math.Round(ActualWidth * scale));
            int physH = Math.Max(1, (int)Math.Round(ActualHeight * scale));
            float radiusPx = (float)(PillCornerRadiusDips * scale);

            _compositionBackdrop.ShowAt(
                physX, physY, physW, physH,
                radiusPx,
                Services.ThemeManager.IsLightTheme,
                overlayHwnd: handle);
        }

        public static void ShowConfirmedMode(byte mode, string modeName)
        {
            var general = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                return;
            int durationMs = Math.Clamp(general.ModeToastDurationMs, 800, 5000);

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                Services.ThemeManager.RefreshWindowsAccent();
                _currentToast ??= new ModeToastWindow();
                var (label, icon, progressRatio) = GetModeAppearance(mode, modeName);
                _currentToast.Display(
                    Services.LocalizationService.Translate(label),
                    icon,
                    iconBrushKey: "IconForegroundBrush",
                    barBrushKey: "WindowsAccentBrush",
                    toastGroup: "power-mode",
                    position: position,
                    durationMs: durationMs,
                    barFillRatio: progressRatio);
            });
        }

        public static void ShowNotice(string message, string severityBrushKey = "ModeTurboBrush")
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            string trimmed = Services.LocalizationService.Translate(message.Trim());
            long now = Environment.TickCount64;
            if (string.Equals(_lastNoticeMessage, trimmed, StringComparison.Ordinal) && now - _lastNoticeTicks < 600)
                return;
            _lastNoticeMessage = trimmed;
            _lastNoticeTicks = now;

            var general = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                position = "BottomCenter";
            int durationMs = Math.Clamp(Math.Max(general.ModeToastDurationMs, 2400), 800, 5000);

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            bool isWarning = string.Equals(severityBrushKey, "ModeTurboBrush", StringComparison.Ordinal) ||
                             string.Equals(severityBrushKey, "DangerBrush", StringComparison.Ordinal);
            string iconPath = isWarning ? WarningIconPath : InfoIconPath;
            string iconBrush = isWarning ? "DangerBrush" : "IconForegroundBrush";

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                Services.ThemeManager.RefreshWindowsAccent();
                _currentToast ??= new ModeToastWindow();
                _currentToast.Display(
                    trimmed,
                    iconPath,
                    iconBrushKey: iconBrush,
                    barBrushKey: isWarning ? "DangerBrush" : "WindowsAccentBrush",
                    toastGroup: "notice",
                    position: position,
                    durationMs: durationMs,
                    barFillRatio: null);
            });
        }

        public static void ShowLockKeyState(int vkCode, bool isOn)
        {
            var general = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            if (!general.LockKeyOsdEnabled)
                return;

            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                position = "BottomCenter";
            int durationMs = Math.Clamp(Math.Min(general.ModeToastDurationMs, 1600), 800, 5000);

            var (labelKey, iconPath) = vkCode switch
            {
                0x14 => ("Caps Lock", CapsLockIconPath),
                0x90 => ("Num Lock", NumLockIconPath),
                0x91 => ("Scroll Lock", ScrollLockIconPath),
                0x2D => ("Insert", InsertKeyIconPath),
                _ => (string.Empty, InfoIconPath)
            };
            if (string.IsNullOrEmpty(labelKey))
                return;

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                Services.ThemeManager.RefreshWindowsAccent();
                _currentToast ??= new ModeToastWindow();
                string label = Services.LocalizationService.Translate(labelKey);
                string stateText = Services.LocalizationService.Translate(isOn ? "On" : "Off");
                _currentToast.Display(
                    label,
                    iconPath,
                    iconBrushKey: "IconForegroundBrush",
                    barBrushKey: "WindowsAccentBrush",
                    toastGroup: $"lock:{vkCode}",
                    position: position,
                    durationMs: durationMs,
                    stateText: stateText,
                    stateIsActive: isOn,
                    barFillRatio: isOn ? 1.0 : 0.0);
            });
        }

        public static void ShowFnFunctionState(NitroController.Core.Input.FnFunctionKind kind, bool isActive)
        {
            var general = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            if (!general.LockKeyOsdEnabled)
                return;

            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                position = "BottomCenter";
            int durationMs = Math.Clamp(Math.Min(general.ModeToastDurationMs, 1600), 800, 5000);

            var (labelKey, stateKey, iconPath) = kind switch
            {
                NitroController.Core.Input.FnFunctionKind.Touchpad => ("Touchpad", isActive ? "On" : "Off", TouchpadIconPath),
                NitroController.Core.Input.FnFunctionKind.Microphone => ("Microphone", isActive ? "On" : "Muted", isActive ? MicOnIconPath : MicOffIconPath),
                _ => (string.Empty, string.Empty, InfoIconPath)
            };
            if (string.IsNullOrEmpty(labelKey))
                return;

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                Services.ThemeManager.RefreshWindowsAccent();
                _currentToast ??= new ModeToastWindow();
                string label = Services.LocalizationService.Translate(labelKey);
                string stateText = Services.LocalizationService.Translate(stateKey);
                _currentToast.Display(
                    label,
                    iconPath,
                    iconBrushKey: "IconForegroundBrush",
                    barBrushKey: "WindowsAccentBrush",
                    toastGroup: $"fn:{kind}",
                    position: position,
                    durationMs: durationMs,
                    stateText: stateText,
                    stateIsActive: isActive,
                    barFillRatio: isActive ? 1.0 : 0.0);
            });
        }

        public static void ShowKeyboardBrightness(int percent)
        {
            var general = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                return;
            int durationMs = Math.Clamp(Math.Min(general.ModeToastDurationMs, 1600), 800, 5000);
            int clamped = Math.Clamp(percent, 0, 100);

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                Services.ThemeManager.RefreshWindowsAccent();
                _currentToast ??= new ModeToastWindow();
                string label = Services.LocalizationService.Translate("Keyboard Brightness");
                string stateText = clamped <= 0
                    ? Services.LocalizationService.Translate("Off")
                    : $"{clamped}%";
                _currentToast.Display(
                    string.Empty,
                    KeyboardBrightnessIconPath,
                    iconBrushKey: "IconForegroundBrush",
                    barBrushKey: "WindowsAccentBrush",
                    toastGroup: "keyboard-brightness",
                    position: position,
                    durationMs: durationMs,
                    stateText: null,
                    stateIsActive: clamped > 0,
                    barFillRatio: clamped / 100.0,
                    compactBarOnly: true);
            });
        }

        public static string NormalizePosition(string? position) => position?.Trim() switch
        {
            "TopCenter" => "TopCenter",
            "TopRight" => "TopRight",
            "BottomRight" => "BottomRight",
            "Off" => "Off",
            _ => "BottomCenter"
        };

        public static void Shutdown()
        {
            if (_currentToast is null)
                return;

            _currentToast._isShuttingDown = true;
            _currentToast._hideTimer.Stop();
            _currentToast._idleReleaseTimer.Stop();
            _currentToast.Close();
            _currentToast = null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            int exStyles = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, exStyles | WsExTransparent | WsExToolWindow | WsExNoActivate);
        }

        protected override void OnClosed(EventArgs e)
        {
            Services.FluentWindowAnimator.Cancel(ToastBorder);
            _hideTimer.Stop();
            _hideTimer.Tick -= OnHideTimerTick;
            _idleReleaseTimer.Stop();
            _idleReleaseTimer.Tick -= OnIdleReleaseTimerTick;
            _compositionBackdrop.Dispose();
            if (!_isShuttingDown && ReferenceEquals(_currentToast, this))
                _currentToast = null;
            base.OnClosed(e);
        }

        private void Display(
            string modeName,
            string iconPath,
            string iconBrushKey,
            string barBrushKey,
            string toastGroup,
            string position = "BottomCenter",
            int durationMs = 1800,
            string? stateText = null,
            bool stateIsActive = true,
            double? barFillRatio = null,
            bool compactBarOnly = false)
        {
            int gen = ++_displayGeneration;

            // Capture live animated values BEFORE calling BeginAnimation(..., null), which
            // otherwise reverts Width back to its local value.
            bool currentlyVisible = IsVisible && !_isHiding;
            _isHiding = false;
            bool updateInPlace = currentlyVisible && string.Equals(_activeToastGroup, toastGroup, StringComparison.Ordinal);
            double currentBarWidth = 0.0;
            if (updateInPlace && AccentTrackContainer.Visibility == Visibility.Visible)
            {
                currentBarWidth = AccentFillBar.ActualWidth > 0 ? AccentFillBar.ActualWidth : AccentFillBar.Width;
                if (double.IsNaN(currentBarWidth) || currentBarWidth < 0)
                    currentBarWidth = 0.0;
            }

            _hideTimer.Stop();
            _idleReleaseTimer.Stop();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 800, 5000));
            _activeToastGroup = toastGroup;
            Services.FluentWindowAnimator.Cancel(ToastBorder);
            AccentFillBar.BeginAnimation(WidthProperty, null);

            ModeLabel.Text = modeName;
            IconPathShape.Data = Geometry.Parse(iconPath);
            IconPathShape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, iconBrushKey);
            IconPathShape.Opacity = (compactBarOnly || stateText is not null) && !stateIsActive ? 0.45 : 1.0;

            if (compactBarOnly)
            {
                ToastBorder.Width = 174;
                ToastBorder.Height = 48;
                TextRowGrid.Visibility = Visibility.Collapsed;
                StateLabel.Text = string.Empty;
                StateLabel.Visibility = Visibility.Collapsed;
            }
            else
            {
                ToastBorder.Width = double.NaN;
                ToastBorder.Height = double.NaN;
                TextRowGrid.Visibility = Visibility.Visible;
                if (!string.IsNullOrWhiteSpace(stateText))
                {
                    StateLabel.Text = stateText;
                    StateLabel.Visibility = Visibility.Visible;
                    StateLabel.SetResourceReference(
                        TextBlock.ForegroundProperty,
                        stateIsActive ? "WindowsAccentBrush" : "TextSecondaryBrush");
                }
                else
                {
                    StateLabel.Text = string.Empty;
                    StateLabel.Visibility = Visibility.Collapsed;
                }
            }

            if (barFillRatio is double ratio)
            {
                AccentTrackContainer.Visibility = Visibility.Visible;
                AccentTrackContainer.Margin = compactBarOnly ? new Thickness(0) : new Thickness(0, 6, 0, 0);
                AccentTrackContainer.Width = AccentTrackReferenceWidth;
                AccentFillBar.SetResourceReference(Border.BackgroundProperty, barBrushKey);
                double targetWidth = Math.Clamp(ratio, 0.0, 1.0) * AccentTrackReferenceWidth;
                double fromWidth = updateInPlace ? currentBarWidth : 0.0;
                AccentFillBar.Width = targetWidth;
                var barAnim = new DoubleAnimation(fromWidth, targetWidth, BarAnimDuration)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                AccentFillBar.BeginAnimation(WidthProperty, barAnim, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                AccentTrackContainer.Visibility = Visibility.Collapsed;
                AccentFillBar.Width = 0;
            }

            _lastIsTop = position.StartsWith("Top", StringComparison.OrdinalIgnoreCase);

            if (updateInPlace)
            {
                if (WindowState != WindowState.Normal)
                    WindowState = WindowState.Normal;
                UpdateLayout();
                PositionOnMainWindowMonitor(position);
                EnsureTopmostAboveDesktop();
                SyncGlassBackdrop();
                Services.FluentWindowAnimator.ResetOverlayToRest(ToastBorder, ActiveBackdrop);
                _hideTimer.Start();
            }
            else
            {
                double startOffsetY = _lastIsTop ? -10.0 : 10.0;
                if (WindowState != WindowState.Normal)
                    WindowState = WindowState.Normal;
                ToastBorder.Opacity = 0;

                if (!IsVisible)
                    Show();

                UpdateLayout();
                PositionOnMainWindowMonitor(position);
                EnsureTopmostAboveDesktop();
                SyncGlassBackdrop();

                var handle = new WindowInteropHelper(this).Handle;
                uint dpi = handle != IntPtr.Zero ? GetDpiForWindow(handle) : 96;
                double scale = dpi > 0 ? dpi / 96.0 : 1.0;

                Services.FluentWindowAnimator.AnimateOverlayEnter(
                    ToastBorder,
                    ActiveBackdrop,
                    scale,
                    fromOffsetXDips: 0.0,
                    fromOffsetYDips: startOffsetY,
                    fromScale: 0.96,
                    durationMs: 195,
                    onCompleted: () =>
                    {
                        if (gen == _displayGeneration && IsVisible && !_isHiding)
                            _hideTimer.Start();
                    });
            }
        }

        private void OnHideTimerTick(object? sender, EventArgs e)
        {
            _hideTimer.Stop();
            if (_isHiding)
                return;
            _isHiding = true;
            int gen = _displayGeneration;

            var handle = new WindowInteropHelper(this).Handle;
            uint dpi = handle != IntPtr.Zero ? GetDpiForWindow(handle) : 96;
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;

            Services.FluentWindowAnimator.AnimateOverlayExit(
                ToastBorder,
                ActiveBackdrop,
                scale,
                toOffsetXDips: 0.0,
                toOffsetYDips: _lastIsTop ? -8.0 : 8.0,
                toScale: 0.965,
                durationMs: 160,
                onCompleted: () =>
                {
                    if (gen != _displayGeneration)
                        return;
                    _isHiding = false;
                    _activeToastGroup = null;
                    _compositionBackdrop.Hide();
                    Hide();
                    _idleReleaseTimer.Stop();
                    _idleReleaseTimer.Start();
                });
        }

        private void OnIdleReleaseTimerTick(object? sender, EventArgs e)
        {
            _idleReleaseTimer.Stop();
            if (_isShuttingDown || IsVisible || _isHiding)
                return;

            Close();
            Services.MemoryOptimizer.ScheduleBackgroundTrim(delayMs: 300, aggressiveWorkingSetTrim: false);
        }

        private void EnsureTopmostAboveDesktop()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
                _ = SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        }

        private void PositionOnMainWindowMonitor(string position = "BottomCenter")
        {
            nint targetHandle = App.Current?.MainWindow is Window mainWindow &&
                                mainWindow.IsVisible &&
                                mainWindow.WindowState != WindowState.Minimized
                ? new WindowInteropHelper(mainWindow).Handle
                : nint.Zero;
            if (targetHandle == nint.Zero)
                targetHandle = new WindowInteropHelper(this).Handle;

            nint monitor = MonitorFromWindow(targetHandle, MonitorDefaultToNearest);
            var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
                return;

            uint dpi = GetDpiForWindow(targetHandle);
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;
            double monitorLeft = monitorInfo.Monitor.Left / scale;
            double monitorTop = monitorInfo.Monitor.Top / scale;
            double monitorRight = monitorInfo.Monitor.Right / scale;
            double monitorBottom = monitorInfo.Monitor.Bottom / scale;
            double workLeft = monitorInfo.WorkArea.Left / scale;
            double workTop = monitorInfo.WorkArea.Top / scale;
            double workRight = monitorInfo.WorkArea.Right / scale;
            double workBottom = monitorInfo.WorkArea.Bottom / scale;
            double workWidth = workRight - workLeft;
            double edgeMargin = EdgeOffsetPhysicalPixels / scale;

            // Dynamically match Windows 11 native OSD vertical position:
            // - Taskbar visible/open -> sit above the taskbar (standard or Windhawk floating).
            // - Taskbar auto-hidden/closed -> drop cleanly near the bottom edge (~20 DIPs).
            bool taskbarVisibleAtBottom = false;
            double trayTop = monitorBottom;
            nint trayHwnd = FindWindow("Shell_TrayWnd", null);
            if (trayHwnd != nint.Zero && IsWindowVisible(trayHwnd) && GetWindowRect(trayHwnd, out NativeRect trayRect))
            {
                double rectLeft = trayRect.Left / scale;
                double rectRight = trayRect.Right / scale;
                double rectTop = trayRect.Top / scale;
                double visibleTaskbarHeight = monitorBottom - rectTop;
                if (rectRight > monitorLeft && rectLeft < monitorRight &&
                    rectTop > monitorTop + 100 && visibleTaskbarHeight >= TaskbarVisibleMinHeightDips)
                {
                    taskbarVisibleAtBottom = true;
                    trayTop = rectTop;
                }
            }

            bool workAreaReservedAtBottom = (monitorBottom - workBottom) >= TaskbarVisibleMinHeightDips;
            double targetPillBottom;
            if (taskbarVisibleAtBottom || workAreaReservedAtBottom)
            {
                targetPillBottom = Math.Min(workBottom - WorkAreaBottomGapDips, monitorBottom - NativeOsdBottomInsetDips);
                if (taskbarVisibleAtBottom)
                    targetPillBottom = Math.Min(targetPillBottom, trayTop - TaskbarTopGapDips);
            }
            else
            {
                targetPillBottom = monitorBottom - HiddenTaskbarBottomGapDips;
            }
            double visibleBottomOffset = ToastBorder.Margin.Bottom;

            switch (NormalizePosition(position))
            {
                case "TopCenter":
                    Left = workLeft + ((workWidth - ActualWidth) / 2.0);
                    Top = workTop + edgeMargin;
                    break;
                case "TopRight":
                    Left = workRight - ActualWidth - edgeMargin;
                    Top = workTop + edgeMargin;
                    break;
                case "BottomRight":
                    Left = workRight - ActualWidth - edgeMargin;
                    Top = targetPillBottom - (ActualHeight - visibleBottomOffset);
                    break;
                default: // BottomCenter
                    Left = workLeft + ((workWidth - ActualWidth) / 2.0);
                    Top = targetPillBottom - (ActualHeight - visibleBottomOffset);
                    break;
            }
        }

        private static (string Label, string Icon, double ProgressRatio) GetModeAppearance(byte mode, string fallbackName) => mode switch
        {
            0x06 => ("Eco", ModeIconData.Eco, 0.20),
            0x00 => ("Quiet", ModeIconData.Quiet, 0.35),
            0x01 => ("Balanced", ModeIconData.Balanced, 0.58),
            0x04 => ("Performance", ModeIconData.Performance, 0.80),
            0x05 => ("Turbo", ModeIconData.Turbo, 1.00),
            _ => (fallbackName, ModeIconData.Balanced, 0.58)
        };

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect WorkArea;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(nint windowHandle, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(nint windowHandle, int index, int newLong);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern nint FindWindow(string className, string? windowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(nint hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(nint hWnd, out NativeRect lpRect);

        [DllImport("user32.dll")]
        private static extern nint MonitorFromWindow(nint windowHandle, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo monitorInfo);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(nint windowHandle);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);
    }
}
