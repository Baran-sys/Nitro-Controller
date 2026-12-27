using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Views;

public partial class MediaFlyoutWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const uint MonitorDefaultToNearest = 2;
    private const double TopLeftMarginDips = 16.0;
    private const double CornerRadiusDips = 8.0;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    private const string PlayIconGeometry = "M3.2,1.7 C2.3,1.2 1.4,1.8 1.4,2.8 V13.2 C1.4,14.2 2.3,14.8 3.2,14.3 L12.9,8.9 C13.8,8.4 13.8,7.6 12.9,7.1 Z";
    private const string PauseIconGeometry = "M3.6,1.5 H4.6 A1.6,1.6 0 0 1 6.2,3.1 V12.9 A1.6,1.6 0 0 1 4.6,14.5 H3.6 A1.6,1.6 0 0 1 2.0,12.9 V3.1 A1.6,1.6 0 0 1 3.6,1.5 Z M11.4,1.5 H12.4 A1.6,1.6 0 0 1 14.0,3.1 V12.9 A1.6,1.6 0 0 1 12.4,14.5 H11.4 A1.6,1.6 0 0 1 9.8,12.9 V3.1 A1.6,1.6 0 0 1 11.4,1.5 Z";

    private static MediaFlyoutWindow? _currentFlyout;
    private static MediaSessionService? _sessionService;

    private static readonly TimeSpan IdleReleaseDelay = TimeSpan.FromSeconds(45);
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _idleReleaseTimer;
    private readonly OsdCompositionBackdrop _compositionBackdrop = new();
    private bool _isShuttingDown;
    private bool _isHovered;
    private bool _isHiding;
    private int _displayGeneration;
    private byte[]? _lastThumbRef;
    private int _currentSessionCount = 1;
    private HwndSource? _hwndSource;

    public MediaFlyoutWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4000) };
        _hideTimer.Tick += OnHideTimerTick;
        _idleReleaseTimer = new DispatcherTimer { Interval = IdleReleaseDelay };
        _idleReleaseTimer.Tick += OnIdleReleaseTimerTick;
    }

    internal static void AttachService(MediaSessionService service)
    {
        _sessionService = service;
    }

    internal static void RefreshTheme()
    {
        _currentFlyout?.SyncGlassBackdrop();
    }

    internal static void ShowSnapshot(MediaSnapshot snapshot, int durationMs = 4000)
    {
        if (App.Current?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
            return;

        dispatcher.InvokeAsync(() =>
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                return;

            ThemeManager.RefreshWindowsAccent();
            _currentFlyout ??= new MediaFlyoutWindow();
            _currentFlyout.Display(snapshot, durationMs);
        });
    }

    internal static void Shutdown()
    {
        if (_currentFlyout is null)
            return;

        _currentFlyout._isShuttingDown = true;
        _currentFlyout._hideTimer.Stop();
        _currentFlyout._idleReleaseTimer.Stop();
        _currentFlyout.Close();
        _currentFlyout = null;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        int exStyles = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, exStyles | WsExToolWindow | WsExNoActivate);

        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource?.AddHook(WndProc);
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        FluentWindowAnimator.Cancel(CardBorder);
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTimerTick;
        _idleReleaseTimer.Stop();
        _idleReleaseTimer.Tick -= OnIdleReleaseTimerTick;
        _lastThumbRef = null;
        AlbumArtBorder.Background = Brushes.Transparent;
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        _compositionBackdrop.Dispose();
        if (!_isShuttingDown && ReferenceEquals(_currentFlyout, this))
            _currentFlyout = null;
        base.OnClosed(e);
    }

    private void Display(MediaSnapshot snapshot, int durationMs)
    {
        int gen = ++_displayGeneration;
        _idleReleaseTimer.Stop();
        bool alreadyVisible = IsVisible && !_isHiding;
        _isHiding = false;
        _currentSessionCount = Math.Max(1, snapshot.SessionCount);

        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 1500, 10000));
        FluentWindowAnimator.Cancel(CardBorder);

        // Source app icon: prefer real Windows Shell icon, fall back to Spotify vector or generic note
        if (snapshot.AppIcon is not null)
        {
            AppIconImage.Source = snapshot.AppIcon;
            AppIconImage.Visibility = Visibility.Visible;
            SpotifyBadge.Visibility = Visibility.Collapsed;
            GenericAppBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            AppIconImage.Source = null;
            AppIconImage.Visibility = Visibility.Collapsed;
            bool isSpotify = snapshot.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(snapshot.AppName, "Spotify", StringComparison.OrdinalIgnoreCase);
            SpotifyBadge.Visibility = isSpotify ? Visibility.Visible : Visibility.Collapsed;
            GenericAppBadge.Visibility = isSpotify ? Visibility.Collapsed : Visibility.Visible;
        }

        AppNameText.Text = string.IsNullOrWhiteSpace(snapshot.AppName) ? LocalizationService.Translate("Media") : snapshot.AppName;

        // Multi-source switcher chevron '>' shown when 2+ media sources are active
        SwitchSourceButton.Visibility = _currentSessionCount > 1 ? Visibility.Visible : Visibility.Collapsed;

        // Track title & artist
        TrackTitleText.Text = snapshot.Title;
        ArtistText.Text = snapshot.Artist;
        ArtistText.Visibility = string.IsNullOrWhiteSpace(snapshot.Artist) ? Visibility.Collapsed : Visibility.Visible;

        // Transport buttons (match Win11 dimmed state when Previous/Next is unsupported by source)
        PlayPauseIcon.Data = Geometry.Parse(snapshot.IsPlaying ? PauseIconGeometry : PlayIconGeometry);
        PreviousButton.IsEnabled = snapshot.CanPrevious;
        PreviousButton.Opacity = snapshot.CanPrevious ? 1.0 : 0.38;
        NextButton.IsEnabled = snapshot.CanNext;
        NextButton.Opacity = snapshot.CanNext ? 1.0 : 0.38;

        // Album art thumbnail (completely collapsed when absent, matching Win11 Quick Settings)
        UpdateAlbumArt(snapshot.ThumbnailBytes);

        // Subtle glass rim matching Win11 Quick Settings card
        CardBorder.BorderBrush = ThemeManager.IsLightTheme
            ? new SolidColorBrush(Color.FromArgb(0x20, 0x00, 0x00, 0x00))
            : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

        if (alreadyVisible)
        {
            if (WindowState != WindowState.Normal)
                WindowState = WindowState.Normal;
            UpdateLayout();
            PositionTopLeft();
            EnsureTopmostAboveDesktop();
            SyncGlassBackdrop();
            FluentWindowAnimator.ResetOverlayToRest(CardBorder, ActiveBackdrop);
            if (!_isHovered)
                _hideTimer.Start();
            return;
        }

        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;
        CardBorder.Opacity = 0;
        if (!IsVisible)
            Show();
        _sessionService?.SetFlyoutVisible(true);
        UpdateLayout();
        PositionTopLeft();
        EnsureTopmostAboveDesktop();
        SyncGlassBackdrop();

        double scale = GetCurrentDpiScale();
        FluentWindowAnimator.AnimateOverlayEnter(
            CardBorder,
            ActiveBackdrop,
            scale,
            fromOffsetXDips: -14.0,
            fromOffsetYDips: 0.0,
            fromScale: 0.96,
            durationMs: 215,
            onCompleted: () =>
            {
                if (gen == _displayGeneration && IsVisible && !_isHovered && !_isHiding)
                    _hideTimer.Start();
            });
    }

    private double GetCurrentDpiScale()
    {
        var handle = new WindowInteropHelper(this).Handle;
        uint dpi = handle != IntPtr.Zero ? GetDpiForWindow(handle) : 96;
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private void UpdateAlbumArt(byte[]? thumbBytes)
    {
        if (thumbBytes is { Length: > 0 })
        {
            if (ReferenceEquals(thumbBytes, _lastThumbRef) && AlbumArtBorder.Visibility == Visibility.Visible)
                return;

            try
            {
                using var ms = new MemoryStream(thumbBytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 128;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();

                _lastThumbRef = thumbBytes;
                AlbumArtBorder.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                AlbumArtBorder.Visibility = Visibility.Visible;
                TrackTextPanel.Margin = new Thickness(0, 0, 13, 0);
                return;
            }
            catch
            {
                // Fall through to hide album art cleanly if thumbnail bytes cannot be decoded.
            }
        }

        _lastThumbRef = null;
        AlbumArtBorder.Background = Brushes.Transparent;
        AlbumArtBorder.Visibility = Visibility.Collapsed;
        TrackTextPanel.Margin = new Thickness(0);
    }

    private OsdCompositionBackdrop? ActiveBackdrop =>
        ThemeManager.IsGlassEffectEnabled ? _compositionBackdrop : null;

    private void ApplyThemeRimAndBackdrop()
    {
        bool isLight = ThemeManager.IsLightTheme;
        if (ThemeManager.IsGlassEffectEnabled)
        {
            CardBorder.Background = Brushes.Transparent;
            CardBorder.BorderBrush = isLight
                ? new SolidColorBrush(Color.FromArgb(0x20, 0x00, 0x00, 0x00))
                : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            // Solid WinUI 3 flyout card surface when Blur is disabled.
            CardBorder.Background = isLight
                ? new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3))
                : new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24));
            CardBorder.BorderBrush = isLight
                ? new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00))
                : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            _compositionBackdrop.Hide();
        }
    }

    private void SyncGlassBackdrop()
    {
        ApplyThemeRimAndBackdrop();
        if (!ThemeManager.IsGlassEffectEnabled)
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
        float radiusPx = (float)(CornerRadiusDips * scale);

        _compositionBackdrop.ShowAt(
            physX, physY, physW, physH,
            radiusPx,
            ThemeManager.IsLightTheme,
            overlayHwnd: handle,
            darkTintAlphaOverride: 0x28);
    }

    private void EnsureTopmostAboveDesktop()
    {
        // Re-assert HWND_TOPMOST after Win+D (Show Desktop), which otherwise lowers
        // WS_EX_NOACTIVATE topmost windows behind Explorer's desktop WorkerW.
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            _ = SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    private void PositionTopLeft()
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
        double workLeft = monitorInfo.WorkArea.Left / scale;
        double workTop = monitorInfo.WorkArea.Top / scale;

        Left = workLeft + TopLeftMarginDips;
        Top = workTop + TopLeftMarginDips;
    }

    private void OnHideTimerTick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        if (_isHovered || _isHiding)
            return;

        _isHiding = true;
        int gen = _displayGeneration;
        FluentWindowAnimator.AnimateOverlayExit(
            CardBorder,
            ActiveBackdrop,
            GetCurrentDpiScale(),
            toOffsetXDips: -10.0,
            toOffsetYDips: 0.0,
            toScale: 0.965,
            durationMs: 165,
            onCompleted: () =>
            {
                if (gen != _displayGeneration || _isHovered)
                    return;
                _isHiding = false;
                _sessionService?.SetFlyoutVisible(false);
                _sessionService?.ClearPinnedSource();
                _compositionBackdrop.Hide();
                Hide();
                _idleReleaseTimer.Stop();
                _idleReleaseTimer.Start();
            });
    }

    private void OnIdleReleaseTimerTick(object? sender, EventArgs e)
    {
        _idleReleaseTimer.Stop();
        if (_isShuttingDown || IsVisible || _isHiding || _isHovered)
            return;

        Close();
        MemoryOptimizer.ScheduleBackgroundTrim(delayMs: 300, aggressiveWorkingSetTrim: false);
    }

    private void CardBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        _hideTimer.Stop();
        if (_isHiding)
        {
            _isHiding = false;
            FluentWindowAnimator.ResetOverlayToRest(CardBorder, ActiveBackdrop);
        }
    }

    private void CardBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromMilliseconds(1600);
        _hideTimer.Start();
    }

    private void CardBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_currentSessionCount <= 1)
            return;
        e.Handled = true;
        _sessionService?.CycleNextSession();
    }

    private void SwitchSourceButton_Click(object sender, RoutedEventArgs e)
    {
        _sessionService?.CycleNextSession();
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        _sessionService?.SkipPrevious();
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        _sessionService?.TogglePlayPause();
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        _sessionService?.SkipNext();
    }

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
