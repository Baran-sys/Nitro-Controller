using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NitroController.Frontend.Services;

/// <summary>Keeps a window next to the system tray while its height changes, until the user drags it away.</summary>
internal sealed class TrayAnchor
{
    private const int WmMoving = 0x0216;

    private readonly Window _window;
    private TrayArea? _area;
    private bool _watchesDrag;

    public TrayAnchor(Window window)
    {
        _window = window;
        window.SizeChanged += (_, _) =>
        {
            // The native window gets its new size after layout.
            if (_area is not null) window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Follow);
        };
    }

    /// <summary>True after the window was opened next to the tray, also when the user dragged it since.</summary>
    public bool WasPlaced { get; private set; }

    public bool Place()
    {
        if (!_watchesDrag && HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle) is { } source)
        {
            source.AddHook(WatchDrag);
            _watchesDrag = true;
        }
        _area = WindowPlacement.PlaceNextToTray(_window);
        WasPlaced |= _area is not null;
        return _area is not null;
    }

    public void Release()
    {
        _area = null;
        WasPlaced = false;
    }

    private void Follow()
    {
        if (_area is { } area) WindowPlacement.MoveTo(new WindowInteropHelper(_window).Handle, area);
    }

    // Windows sends this only while the user moves the window, not when the app does.
    private nint WatchDrag(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmMoving) _area = null;
        return nint.Zero;
    }
}
