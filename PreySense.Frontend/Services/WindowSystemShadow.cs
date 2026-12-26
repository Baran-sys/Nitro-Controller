using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace PreySense.Frontend.Services;

public enum GlassBackdropMode
{
    Acrylic = 0,
    Mica = 1,
    MicaAlt = 2,
    BlurBehind = 3
}

/// <summary>
/// Enables the Windows DWM drop shadow (and Win11 rounded corners) for borderless
/// opaque windows. Replaces WPF <see cref="System.Windows.Media.Effects.DropShadowEffect"/>,
/// which cannot match system chrome when <c>AllowsTransparency</c> is true.
/// </summary>
public static class WindowSystemShadow
{
    public static readonly DependencyProperty EnableProperty = DependencyProperty.RegisterAttached(
        "Enable",
        typeof(bool),
        typeof(WindowSystemShadow),
        new PropertyMetadata(false, OnEnableChanged));

    public static void SetEnable(DependencyObject element, bool value) =>
        element.SetValue(EnableProperty, value);

    public static bool GetEnable(DependencyObject element) =>
        (bool)element.GetValue(EnableProperty);

    private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window)
            return;

        if (e.NewValue is not true)
        {
            window.SourceInitialized -= Window_SourceInitialized;
            window.IsVisibleChanged -= Window_IsVisibleChanged;
            window.Activated -= Window_Activated;
            window.Deactivated -= Window_Deactivated;
            WindowChrome.SetWindowChrome(window, null!);
            return;
        }

        window.IsVisibleChanged -= Window_IsVisibleChanged;
        window.IsVisibleChanged += Window_IsVisibleChanged;
        window.Activated -= Window_Activated;
        window.Activated += Window_Activated;
        window.Deactivated -= Window_Deactivated;
        window.Deactivated += Window_Deactivated;

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            ApplyBackdropCore(window, ThemeManager.IsGlassEffectEnabled, ThemeManager.IsLightTheme);
        else
            window.SourceInitialized += Window_SourceInitialized;
    }

    private static void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (sender is not Window window)
            return;
        window.SourceInitialized -= Window_SourceInitialized;
        ApplyBackdropCore(window, ThemeManager.IsGlassEffectEnabled, ThemeManager.IsLightTheme);
    }

    private static void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Window window && e.NewValue is true && new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
            {
                if (window.IsVisible && new WindowInteropHelper(window).Handle != IntPtr.Zero)
                    ApplyDwmAttributesOnly(window, ThemeManager.IsGlassEffectEnabled, ThemeManager.IsLightTheme);
            });
            ScheduleBorderSuppression(window);
        }
    }

    private static void Window_Activated(object? sender, EventArgs e)
    {
        if (sender is Window window)
            ScheduleBorderSuppression(window);
    }

    private static void Window_Deactivated(object? sender, EventArgs e)
    {
        if (sender is Window window)
            ScheduleBorderSuppression(window);
    }

    /// <summary>
    /// Re-asserts DWMWA_BORDER_COLOR = NONE immediately and after short settle windows (80ms / 250ms)
    /// so Windows accent-border updates or external foreground hooks (e.g. Windhawk) do not leave a
    /// colored 1px border around PreySense windows.
    /// </summary>
    private static void ScheduleBorderSuppression(Window window)
    {
        SuppressSystemBorder(window);
        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () => SuppressSystemBorder(window));

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            int[] delaysMs = [16, 16, 20, 30, 60, 110];
            foreach (int delay in delaysMs)
            {
                await System.Threading.Tasks.Task.Delay(delay).ConfigureAwait(false);
                _ = window.Dispatcher.BeginInvoke(() => SuppressSystemBorder(window));
            }
        });
    }

    private static readonly DependencyProperty BorderHookAttachedProperty = DependencyProperty.RegisterAttached(
        "BorderHookAttached",
        typeof(bool),
        typeof(WindowSystemShadow),
        new PropertyMetadata(false));

    private const int WmActivate = 0x0006;
    private const int WmSetText = 0x000C;
    private const int WmSetIcon = 0x0080;
    private const int WmShowWindow = 0x0018;
    private const int WmWindowPosChanged = 0x0047;
    private const int WmDwmNcRenderingChanged = 0x031F;

    public static void SuppressBorderNow(Window window)
    {
        if (window.AllowsTransparency || !GetEnable(window))
            return;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        EnsureBorderWndProcHook(window, hwnd);
        ApplyNoBorderAndNoDwmTransition(hwnd);
    }

    private static void EnsureBorderWndProcHook(Window window, IntPtr hwnd)
    {
        if ((bool)window.GetValue(BorderHookAttachedProperty))
            return;

        var source = HwndSource.FromHwnd(hwnd);
        if (source is null)
            return;

        source.AddHook(BorderSuppressionWndProc);
        window.SetValue(BorderHookAttachedProperty, true);
    }

    private static IntPtr BorderSuppressionWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WPF's WindowChromeWorker reads GWL_STYLE with IntPtr.ToInt32() for these messages, which overflows once
        // WS_POPUP (bit 31) is set and drops the title/icon change. It only hides the native caption from being
        // redrawn, and these windows have none, so go straight to the default handler.
        if (msg is WmSetText or WmSetIcon && (GetWindowLongPtr(hwnd, GwlStyle) & WsPopup) != 0)
        {
            handled = true;
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        if (msg is WmNcActivate or WmActivate or WmShowWindow or WmWindowPosChanging or WmWindowPosChanged or WmDwmNcRenderingChanged)
        {
            ApplyNoBorderAndNoDwmTransition(hwnd);
        }
        return IntPtr.Zero;
    }

    private static void ApplyNoBorderAndNoDwmTransition(IntPtr hwnd)
    {
        try
        {
            uint borderColor = DwmwaColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(uint));

            int disableTransitions = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaTransitionsForcedDisabled, ref disableTransitions, sizeof(int));
        }
        catch { }
    }

    private static void SuppressSystemBorder(Window window)
    {
        if (!window.IsVisible)
            return;
        SuppressBorderNow(window);
    }

    /// <summary>
    /// Computes the native window style ensuring Windows system caption buttons (close, minimize, maximize)
    /// are strictly suppressed in both normal and liquid glass modes, leaving PreySense's custom XAML header exclusively.
    /// </summary>
    public static nint CalculateWindowStyle(nint currentStyle) =>
        currentStyle & ~(WsCaption | WsSysMenu | WsMaximizeBox);

    /// <summary>
    /// Dynamically updates the DWM blur backdrop and WindowChrome on an existing window.
    /// </summary>
    public static void UpdateGlassEffect(Window window, bool glass, bool isLight)
    {
        ApplyBackdropCore(window, glass, isLight);
    }

    /// <summary>
    /// Computes the ABGR (0xAABBGGRR) tint color for WCA_ACCENT_POLICY from theme and opacity percent (5-85).
    /// </summary>
    public static uint CalculateAccentGradientColor(bool isLight, int opacityPercent)
    {
        int clamped = Math.Clamp(opacityPercent, 5, 85);
        byte alpha = (byte)Math.Clamp((int)Math.Round(clamped * 255.0 / 100.0), 0x0D, 0xD9);
        // ABGR layout: 0xAABBGGRR
        // Dark: deep obsidian #050608 (B=08, G=06, R=05)
        // Light: frosted white #F4F6FA (B=FA, G=F6, R=F4)
        uint bgr = isLight ? 0x00FAF6F4u : 0x00080605u;
        return ((uint)alpha << 24) | bgr;
    }

    /// <summary>
    /// Applies live DWM blur (Acrylic / BlurBehind), dark mode, and Win11 rounded corners
    /// to any native HWND such as Win32 #32768 tray menus, ToolTips, or OSD toasts.
    /// </summary>
    public static void ApplyNativeMenuBackdrop(IntPtr hwnd, bool glass, bool isLight, GlassBackdropMode mode, int opacityPercent)
    {
        if (hwnd == IntPtr.Zero)
            return;

        try
        {
            int darkMode = isLight ? 0 : 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int));

            int backdrop = DwmsbtNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));

            // Popups, Win32 menus, and transient overlays turn flat gray with DWMSBT_MAINWINDOW/TABBEDWINDOW
            // when unfocused, so Mica/MicaAlt map to smooth Acrylic on transient menus.
            GlassBackdropMode effectiveMode = mode == GlassBackdropMode.BlurBehind
                ? GlassBackdropMode.BlurBehind
                : GlassBackdropMode.Acrylic;
            ApplyAccentPolicy(hwnd, glass, isLight, effectiveMode, opacityPercent);

            int preference = DwmWcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));

            uint borderColor = DwmwaColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            AppLogger.Error($"ApplyNativeMenuBackdrop skipped unsupported DWM call: {ex.Message}");
        }
    }

    /// <summary>
    /// Refreshes DWM attributes and WCA Acrylic policy after a hidden window group is restored.
    /// </summary>
    public static void RefreshAfterRestore(Window window)
    {
        ApplyDwmAttributesOnly(window, ThemeManager.IsGlassEffectEnabled, ThemeManager.IsLightTheme);
        ScheduleBorderSuppression(window);
    }

    /// <summary>
    /// Applies our live WCA_ACCENT_POLICY Acrylic blur (or disables it cleanly) to a raw
    /// WPF Popup HWND created with <c>AllowsTransparency="False"</c>.
    /// </summary>
    public static void ApplyPopupBackdrop(HwndSource source, bool glass, bool isLight)
    {
        if (source.IsDisposed || source.Handle == IntPtr.Zero)
            return;

        IntPtr hwnd = source.Handle;

        if (source.CompositionTarget is { } target)
        {
            target.BackgroundColor = glass
                ? Colors.Transparent
                : (isLight ? Color.FromRgb(0xF5, 0xF6, 0xF8) : Color.FromRgb(0x1C, 0x1C, 0x1C));
        }

        try
        {
            var margins = glass
                ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 }
                : new Margins { Left = 0, Right = 0, Top = 0, Bottom = 1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            ApplyNativeMenuBackdrop(hwnd, glass, isLight, ThemeManager.GlassBackdropMode, ThemeManager.GlassOpacityPercent);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            AppLogger.Error($"ApplyPopupBackdrop skipped unsupported DWM call: {ex.Message}");
        }
    }

    private static void ApplyBackdropCore(Window window, bool glass, bool isLight)
    {
        // AllowsTransparency disables DWM shadows and system backdrop; leave those windows alone.
        if (window.AllowsTransparency || !GetEnable(window))
            return;

        var glassFrame = glass ? new Thickness(-1) : new Thickness(0, 0, 0, 1);
        var chrome = WindowChrome.GetWindowChrome(window);
        if (chrome != null)
        {
            if (chrome.GlassFrameThickness != glassFrame)
                chrome.GlassFrameThickness = glassFrame;
        }
        else
        {
            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                // Glass frame thickness: -1 for full DWM Acrylic blur backdrop, or 1px bottom for standard opaque shadow.
                GlassFrameThickness = glassFrame,
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        // Strip WS_CAPTION, WS_SYSMENU, WS_MAXIMIZEBOX, and WS_THICKFRAME BEFORE applying DWM attributes
        // so SetWindowPos(SWP_FRAMECHANGED) does not reset DWMWA_BORDER_COLOR or Acrylic state.
        // Note: WS_POPUP (bit 31) is deferred until after WPF WindowChromeWorker._ApplyNewCustomChrome()
        // completes, because WPF's internal _ModifyStyle calls IntPtr.ToInt32() on GWL_STYLE which
        // throws OverflowException on 64-bit if bit 31 is already set during SourceInitialized.
        nint style = GetWindowLongPtr(hwnd, GwlStyle);
        nint desiredStyle = CalculateWindowStyle(style) & ~WsThickFrame;
        if (desiredStyle != style)
        {
            _ = SetWindowLongPtr(hwnd, GwlStyle, desiredStyle);
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }

        ApplyDwmAttributesOnly(window, glass, isLight);
        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => ApplyFramelessPopupStyle(window));
    }

    private static void ApplyFramelessPopupStyle(Window window)
    {
        if (window.AllowsTransparency || !GetEnable(window))
            return;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        nint style = GetWindowLongPtr(hwnd, GwlStyle);
        // HwndSource runs the newest hook first. Move ours ahead of WindowChrome's before WS_POPUP is set, or the
        // next title/icon change overflows there.
        if (HwndSource.FromHwnd(hwnd) is { } source)
        {
            source.RemoveHook(BorderSuppressionWndProc);
            source.AddHook(BorderSuppressionWndProc);
            window.SetValue(BorderHookAttachedProperty, true);
        }
        nint desiredStyle = (CalculateWindowStyle(style) & ~WsThickFrame) | WsPopup;
        if (desiredStyle != style)
        {
            _ = SetWindowLongPtr(hwnd, GwlStyle, desiredStyle);
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            ApplyNoBorderAndNoDwmTransition(hwnd);
        }
    }

    private static void ApplyDwmAttributesOnly(Window window, bool glass, bool isLight)
    {
        if (window.AllowsTransparency || !GetEnable(window))
            return;

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = glass
                ? Colors.Transparent
                : (isLight ? Color.FromRgb(0xF5, 0xF6, 0xF8) : Color.FromRgb(0x1C, 0x1C, 0x1C));
        }

        try
        {
            var margins = glass
                ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 }
                : new Margins { Left = 0, Right = 0, Top = 0, Bottom = 1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int darkMode = isLight ? 0 : 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int));

            GlassBackdropMode mode = ThemeManager.GlassBackdropMode;
            int opacityPercent = ThemeManager.GlassOpacityPercent;

            if (glass && mode is GlassBackdropMode.Mica or GlassBackdropMode.MicaAlt)
            {
                // Disable legacy WCA accent so Win11 DWM Mica / Mica Alt takes over cleanly.
                ApplyAccentPolicy(hwnd, glass: false, isLight, mode, opacityPercent);
                int backdrop = mode == GlassBackdropMode.Mica ? DwmsbtMainWindow : DwmsbtTabbedWindow;
                int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
                if (hr != 0)
                {
                    // Fallback to Acrylic on Windows 10 or older Win11 builds where DWMSBT is unsupported.
                    int none = DwmsbtNone;
                    _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref none, sizeof(int));
                    ApplyAccentPolicy(hwnd, glass: true, isLight, GlassBackdropMode.Acrylic, opacityPercent);
                }
            }
            else
            {
                int backdrop = DwmsbtNone;
                _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
                ApplyAccentPolicy(hwnd, glass, isLight, mode, opacityPercent);
            }

            // Win11: round the HWND like a normal app window (~8px). Ignored on older OS builds.
            int preference = DwmWcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));

            // Hide the system 1px border and disable native DWM open/close transition frames
            // (which otherwise flash the Windows accent border during custom FluentWindowAnimator transitions).
            EnsureBorderWndProcHook(window, hwnd);
            ApplyNoBorderAndNoDwmTransition(hwnd);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            AppLogger.Error($"ApplyDwmAttributesOnly skipped unsupported DWM call: {ex.Message}");
        }
    }

    private static void ApplyAccentPolicy(IntPtr hwnd, bool glass, bool isLight, GlassBackdropMode mode, int opacityPercent)
    {
        uint abgrTint = CalculateAccentGradientColor(isLight, opacityPercent);
        int accentState = !glass
            ? AccentDisabled
            : mode == GlassBackdropMode.BlurBehind
                ? AccentEnableBlurBehind
                : AccentEnableAcrylicBlurBehind;

        var accent = new AccentPolicy
        {
            AccentState = accentState,
            AccentFlags = glass ? 2 : 0,
            GradientColor = glass ? unchecked((int)abgrTint) : 0,
            AnimationId = 0
        };

        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, buffer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = buffer,
                SizeOfData = size
            };
            _ = SetWindowCompositionAttribute(hwnd, ref data);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLogger.Error($"ApplyAccentPolicy skipped unavailable user32 API: {ex.Message}");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private const int WmWindowPosChanging = 0x0046;
    private const int WmNcCalcSize = 0x0083;
    private const int WmNcActivate = 0x0086;
    private const uint SwpShowWindow = 0x0040;
    private const uint MonitorDefaultToNearest = 2;

    private static IntPtr BorderlessWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging && lParam != IntPtr.Zero)
        {
            ClampWindowPosition(hwnd, lParam);
            return IntPtr.Zero;
        }
        if (msg == WmNcCalcSize && wParam != IntPtr.Zero)
        {
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WmNcActivate)
        {
            handled = true;
            return DefWindowProc(hwnd, msg, wParam, (IntPtr)(-1));
        }
        return IntPtr.Zero;
    }

    private static void ClampWindowPosition(IntPtr hwnd, IntPtr data)
    {
        var position = Marshal.PtrToStructure<WindowPosition>(data);
        bool showing = (position.Flags & SwpShowWindow) != 0;
        bool sizing = (position.Flags & SwpNoSize) == 0;
        if ((!showing && (!sizing || !IsWindowVisible(hwnd))) || !GetWindowRect(hwnd, out RectNative current))
            return;

        bool moving = (position.Flags & SwpNoMove) == 0;
        int left = moving ? position.X : current.Left;
        int top = moving ? position.Y : current.Top;
        int width = sizing ? position.Width : current.Right - current.Left;
        int height = sizing ? position.Height : current.Bottom - current.Top;
        if (width <= 0 || height <= 0)
            return;

        var proposed = new RectNative { Left = left, Top = top, Right = left + width, Bottom = top + height };
        IntPtr monitor = MonitorFromRect(ref proposed, MonitorDefaultToNearest);
        if (!TryGetWorkArea(monitor, out RectNative work))
            return;

        int clampedLeft = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        int clampedTop = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        if (clampedLeft == left && clampedTop == top)
            return;

        position.X = clampedLeft;
        position.Y = clampedTop;
        position.Flags &= ~SwpNoMove;
        Marshal.StructureToPtr(position, data, false);
    }

    private static bool TryGetWorkArea(IntPtr monitor, out RectNative work)
    {
        work = default;
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return false;
        work = info.rcWork;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public RectNative rcMonitor;
        public RectNative rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RectNative lpRect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RectNative rect, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr hwnd);

    private const int DwmwaTransitionsForcedDisabled = 3;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmWcpRound = 2;
    private const int DwmwaBorderColor = 34;
    private const uint DwmwaColorNone = 0xFFFFFFFE;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtNone = 1;
    private const int DwmsbtMainWindow = 2;
    private const int DwmsbtTabbedWindow = 4;
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentEnableBlurBehind = 3;
    private const int AccentEnableAcrylicBlurBehind = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    private const int GwlStyle = -16;
    public const nint WsCaption = 0x00C00000;
    public const nint WsSysMenu = 0x00080000;
    public const nint WsThickFrame = 0x00040000;
    public const nint WsPopup = unchecked((int)0x80000000);
    public const nint WsMinimizeBox = 0x00020000;
    public const nint WsMaximizeBox = 0x00010000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(IntPtr hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, int uMsg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attr, ref uint attrValue, int attrSize);
}
