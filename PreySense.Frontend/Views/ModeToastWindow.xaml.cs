using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PreySense.Frontend.Views
{
    public partial class ModeToastWindow : Window
    {
        private const int GwlExStyle = -20;
        private const int WsExTransparent = 0x00000020;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExNoActivate = 0x08000000;
        private const uint MonitorDefaultToNearest = 2;
        private const double BottomOffsetPhysicalPixels = 54;
        private const double EdgeOffsetPhysicalPixels = 14;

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

        public static readonly string[] SupportedPositions =
        {
            "BottomCenter",
            "TopCenter",
            "TopRight",
            "BottomRight",
            "Off"
        };

        private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(160));
        private static readonly Duration SlideInDuration = new(TimeSpan.FromMilliseconds(180));
        private static readonly Duration FadeOutDuration = new(TimeSpan.FromMilliseconds(220));
        private static ModeToastWindow? _currentToast;
        private static string? _lastNoticeMessage;
        private static long _lastNoticeTicks;

        private readonly DispatcherTimer _hideTimer;
        private bool _isShuttingDown;

        public ModeToastWindow()
        {
            InitializeComponent();
            _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            _hideTimer.Tick += OnHideTimerTick;
        }

        public static void ShowConfirmedMode(byte mode, string modeName)
        {
            var general = PreySense.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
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
                _currentToast ??= new ModeToastWindow();
                var (label, icon, accentBrushKey) = GetModeAppearance(mode, modeName);
                _currentToast.Display(
                    Services.LocalizationService.Translate(label),
                    icon,
                    accentBrushKey,
                    position,
                    durationMs);
            });
        }

        public static void ShowNotice(string message, string accentBrushKey = "ModeTurboBrush")
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            string trimmed = message.Trim();
            long now = Environment.TickCount64;
            if (string.Equals(_lastNoticeMessage, trimmed, StringComparison.Ordinal) && now - _lastNoticeTicks < 600)
                return;
            _lastNoticeMessage = trimmed;
            _lastNoticeTicks = now;

            var general = PreySense.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
            string position = NormalizePosition(general.ModeToastPosition);
            if (string.Equals(position, "Off", StringComparison.OrdinalIgnoreCase))
                position = "BottomCenter";
            int durationMs = Math.Clamp(Math.Max(general.ModeToastDurationMs, 2400), 800, 5000);

            if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;

            bool isWarning = string.Equals(accentBrushKey, "ModeTurboBrush", StringComparison.Ordinal) ||
                             string.Equals(accentBrushKey, "DangerBrush", StringComparison.Ordinal);
            string iconPath = isWarning ? WarningIconPath : InfoIconPath;

            dispatcher.InvokeAsync(() =>
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;
                _currentToast ??= new ModeToastWindow();
                _currentToast.Display(trimmed, iconPath, accentBrushKey, position, durationMs);
            });
        }

        public static void ShowLockKeyState(int vkCode, bool isOn)
        {
            var general = PreySense.Core.Configuration.ConfigurationService.Instance.GetCurrent().General;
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
                _currentToast ??= new ModeToastWindow();
                string label = Services.LocalizationService.Translate(labelKey);
                string stateText = Services.LocalizationService.Translate(isOn ? "On" : "Off");
                string accentKey = isOn ? "AccentBrush" : "TextMutedBrush";
                _currentToast.Display(
                    label,
                    iconPath,
                    accentKey,
                    position,
                    durationMs,
                    stateText: stateText,
                    stateIsActive: isOn);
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
            _currentToast.Close();
            _currentToast = null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            int styles = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, styles | WsExTransparent | WsExToolWindow | WsExNoActivate);
        }

        protected override void OnClosed(EventArgs e)
        {
            _hideTimer.Stop();
            _hideTimer.Tick -= OnHideTimerTick;
            if (!_isShuttingDown && ReferenceEquals(_currentToast, this))
                _currentToast = null;
            base.OnClosed(e);
        }

        private void Display(
            string modeName,
            string iconPath,
            string accentBrushKey,
            string position = "BottomCenter",
            int durationMs = 1800,
            string? stateText = null,
            bool stateIsActive = true)
        {
            _hideTimer.Stop();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 800, 5000));
            BeginAnimation(OpacityProperty, null);
            ToastTranslate.BeginAnimation(TranslateTransform.YProperty, null);

            ModeLabel.Text = modeName;
            IconPathShape.Data = Geometry.Parse(iconPath);
            IconPathShape.Opacity = stateText is null || stateIsActive ? 1.0 : 0.6;
            AccentBar.SetResourceReference(Border.BackgroundProperty, accentBrushKey);

            if (!string.IsNullOrWhiteSpace(stateText))
            {
                StateLabel.Text = stateText;
                StateBadge.Visibility = Visibility.Visible;
                StateBadge.SetResourceReference(
                    Border.BackgroundProperty,
                    stateIsActive ? "AccentBrush" : "ControlTrackBrush");
                StateLabel.SetResourceReference(
                    TextBlock.ForegroundProperty,
                    stateIsActive ? "TextOnAccentBrush" : "TextSecondaryBrush");
            }
            else
            {
                StateLabel.Text = string.Empty;
                StateBadge.Visibility = Visibility.Collapsed;
            }

            Opacity = 0;
            bool isTop = position.StartsWith("Top", StringComparison.OrdinalIgnoreCase);
            double startOffsetY = isTop ? -8 : 8;
            ToastTranslate.Y = startOffsetY;

            if (!IsVisible)
                Show();

            UpdateLayout();
            PositionOnMainWindowMonitor(position);

            var slideIn = new DoubleAnimation(startOffsetY, 0, SlideInDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            ToastTranslate.BeginAnimation(TranslateTransform.YProperty, slideIn, HandoffBehavior.SnapshotAndReplace);

            var fadeIn = new DoubleAnimation(0, 1, FadeInDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            fadeIn.Completed += (_, _) =>
            {
                if (IsVisible)
                    _hideTimer.Start();
            };
            BeginAnimation(OpacityProperty, fadeIn, HandoffBehavior.SnapshotAndReplace);
        }

        private void OnHideTimerTick(object? sender, EventArgs e)
        {
            _hideTimer.Stop();
            var fadeOut = new DoubleAnimation(Opacity, 0, FadeOutDuration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (_, _) =>
            {
                if (Opacity <= 0.01)
                    Hide();
            };
            BeginAnimation(OpacityProperty, fadeOut, HandoffBehavior.SnapshotAndReplace);
        }

        private void PositionOnMainWindowMonitor(string position = "BottomCenter")
        {
            nint targetHandle = App.Current?.MainWindow is Window mainWindow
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
            double workLeft = monitorInfo.WorkArea.Left / scale;
            double workTop = monitorInfo.WorkArea.Top / scale;
            double workRight = monitorInfo.WorkArea.Right / scale;
            double workBottom = monitorInfo.WorkArea.Bottom / scale;
            double workWidth = workRight - workLeft;
            double edgeMargin = EdgeOffsetPhysicalPixels / scale;
            double bottomMargin = BottomOffsetPhysicalPixels / scale;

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
                    Top = workBottom - ActualHeight - edgeMargin;
                    break;
                default: // BottomCenter
                    Left = workLeft + ((workWidth - ActualWidth) / 2.0);
                    Top = workBottom - ActualHeight - bottomMargin;
                    break;
            }
        }

        private static (string Label, string Icon, string AccentBrushKey) GetModeAppearance(byte mode, string fallbackName) => mode switch
        {
            0x00 => ("Quiet", ModeIconData.Quiet, "ModeQuietBrush"),
            0x01 => ("Balanced", ModeIconData.Balanced, "AccentBrush"),
            0x04 => ("Performance", ModeIconData.Performance, "ModePerformanceBrush"),
            0x05 => ("Turbo", ModeIconData.Turbo, "ModeTurboBrush"),
            0x06 => ("Eco", ModeIconData.Eco, "ModeEcoBrush"),
            _ => (fallbackName, ModeIconData.Balanced, "AccentBrush")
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

        [DllImport("user32.dll")]
        private static extern nint MonitorFromWindow(nint windowHandle, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo monitorInfo);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(nint windowHandle);
    }
}
