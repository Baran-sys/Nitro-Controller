using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NitroController.Frontend.Services;

/// <summary>Keeps a window next to the system tray while its height changes, until the user drags it away.</summary>
internal sealed class TrayAnchor
{
    private const int WmMoving = 0x0216;
    private const int WmDisplayChange = 0x007E;
    private const int WmSettingChange = 0x001A;
    private const int SpiSetWorkArea = 0x002F;

    private readonly Window _window;
    private TrayArea? _area;
    private (PixelRect, PixelRect, double)? _screen;
    private bool _watchesMessages;

    public TrayAnchor(Window window)
    {
        _window = window;
        window.SizeChanged += (_, _) =>
        {
            // The native window gets its new size after layout.
            FollowSoon();
        };
    }

    internal Func<Window, (PixelRect Monitor, PixelRect Work, double Scale)?> ScreenReader { get; set; } = WindowPlacement.ReadTrayScreen;

    /// <summary>True after the window was opened next to the tray, also when the user dragged it since.</summary>
    public bool WasPlaced { get; private set; }

    public bool Place()
    {
        if (!_watchesMessages && HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle) is { } source)
        {
            source.AddHook(WatchMessages);
            _watchesMessages = true;
        }
        _area = WindowPlacement.PlaceNextToTray(_window);
        _screen = ScreenReader(_window);
        WasPlaced |= _area is not null;
        return _area is not null;
    }

    public void Release()
    {
        _area = null;
        WasPlaced = false;
    }

    private void FollowSoon()
    {
        if (_area is not null) _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Follow);
    }

    private void Follow()
    {
        if (_area is not { } area || _window.WindowState != WindowState.Normal) return;
        // Another resolution, scale or primary monitor: the old place may not even be on a screen any more.
        if (ScreenReader(_window) != _screen) Place();
        else WindowPlacement.MoveTo(new WindowInteropHelper(_window).Handle, area);
    }

    // Windows sends WM_MOVING only while the user moves the window, not when the app does.
    private nint WatchMessages(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmMoving) _area = null;
        else if (message == WmDisplayChange || (message == WmSettingChange && wParam == SpiSetWorkArea)) FollowSoon();
        return nint.Zero;
    }
}
