using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NitroController.Frontend;

public partial class MainWindow
{
    private static readonly TimeSpan HiddenToolWindowCleanupDelay = TimeSpan.FromSeconds(60);
    private DispatcherTimer? _hiddenToolWindowCleanupTimer;
    private Services.TrayAnchor? _trayAnchor;

    private void CancelHiddenToolWindowCleanup()
    {
        _hiddenToolWindowCleanupTimer?.Stop();
    }

    private void ScheduleHiddenToolWindowCleanup(long hideRevision)
    {
        if (_isExplicitExit || _toolWindows.Count == 0)
            return;

        if (_hiddenToolWindowCleanupTimer is null)
        {
            _hiddenToolWindowCleanupTimer = new DispatcherTimer { Interval = HiddenToolWindowCleanupDelay };
            _hiddenToolWindowCleanupTimer.Tick += (_, _) =>
            {
                _hiddenToolWindowCleanupTimer?.Stop();
                ReleaseHiddenToolWindowsIfStillHidden();
            };
        }

        _hiddenToolWindowCleanupTimer.Stop();
        if (_visibilitySession.IsHidden && _visibilitySession.Revision == hideRevision)
            _hiddenToolWindowCleanupTimer.Start();
    }

    private void ReleaseHiddenToolWindowsIfStillHidden()
    {
        if (_isExplicitExit || !_visibilitySession.IsHidden || IsVisible || _toolWindows.Count == 0)
            return;

        // Closing a hidden window frees memory, but must not throw away what the user typed there.
        Window[] hiddenTools = _toolWindows.Values
            .Where(tool => tool is not Services.IUnsavedEdits { HasUnsavedEdits: true }).ToArray();
        _visibilitySession.Forget(hiddenTools);
        bool closedAny = false;
        foreach (Window tool in hiddenTools)
        {
            try
            {
                if (!tool.IsVisible)
                {
                    tool.Close();
                    closedAny = true;
                }
            }
            catch (InvalidOperationException) { }
        }

        if (closedAny)
            Services.MemoryOptimizer.ScheduleBackgroundTrim(delayMs: 300, aggressiveWorkingSetTrim: false);
    }

    private void PlaceOnOpen()
    {
        if (DataContext is ViewModels.MainViewModel { IsOpenNearTrayEnabled: true } && _trayAnchor?.Place() == true)
            return;
        if (_trayAnchor?.WasPlaced == true)
        {
            // The option was switched off: go back to the middle, where the window opens without it.
            _trayAnchor.Release();
            ApplyResponsivePercentageSize();
        }
        Services.WindowPlacement.BringBackIfUnreachable(this);
    }

    public void ShowAndRestore()
    {
        RunOnUi(() =>
        {
            if (_isExplicitExit) return;
            CancelHiddenToolWindowCleanup();
            long revision = _visibilitySession.BeginRestore();
            try
            {
                Services.FluentWindowAnimator.Cancel(this);
                ShowInTaskbar = true;
                Topmost = true;
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                bool wasHidden = !IsVisible;
                if (wasHidden)
                {
                    Services.FluentWindowAnimator.PrepareWindowEnter(this, fromOffsetYDips: 14.0, fromScale: 0.975);
                    Services.WindowSystemShadow.SuppressBorderNow(this);
                    Show();
                    PlaceOnOpen();
                    Services.WindowSystemShadow.SuppressBorderNow(this);
                    Services.FluentWindowAnimator.AnimateWindowEnter(this, fromOffsetYDips: 14.0, fromScale: 0.975, durationMs: 205);
                    _ = Services.UpdateCheckService.TryPromptPendingUpdateAsync();
                }
                else if (Content is FrameworkElement root && root.Opacity < 0.99)
                {
                    Services.FluentWindowAnimator.AnimateWindowEnter(this, fromOffsetYDips: 10.0, fromScale: 0.985, durationMs: 165);
                }
                foreach (Window window in _visibilitySession.HiddenWindows)
                {
                    try
                    {
                        Services.FluentWindowAnimator.Cancel(window);
                        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                        window.Topmost = true;
                        if (!window.IsVisible)
                        {
                            Services.FluentWindowAnimator.PrepareWindowEnter(window, fromOffsetYDips: 12.0, fromScale: 0.98);
                            Services.WindowSystemShadow.SuppressBorderNow(window);
                            window.Show();
                            Services.WindowPlacement.BringBackIfUnreachable(window);
                            Services.WindowSystemShadow.SuppressBorderNow(window);
                            Services.FluentWindowAnimator.AnimateWindowEnter(window, fromOffsetYDips: 12.0, fromScale: 0.98, durationMs: 195);
                        }
                    }
                    catch (InvalidOperationException) { /* Window closed while hidden. */ }
                }
                var preferred = _visibilitySession.PreferredWindow;
                var visibleWindows = Application.Current.Windows.Cast<Window>()
                    .Where(window => window is not Views.ModeToastWindow and not Views.MediaFlyoutWindow && window.IsVisible && window.IsEnabled).ToArray();
                Window target = preferred is { IsVisible: true, IsEnabled: true }
                    ? preferred
                    : visibleWindows.LastOrDefault(window => window.IsActive)
                        ?? visibleWindows.OrderBy(OwnerDepth).LastOrDefault() ?? this;
                ForceToForeground(target);
                _visibilitySession.RecordForeground(IsApplicationForeground(GetForegroundWindow()));
            }
            finally
            {
                // Ignore transient activation changes while restoring the window group.
                Dispatcher.BeginInvoke(DispatcherPriority.Input,
                    () =>
                    {
                        _visibilitySession.CompleteRestore(revision);
                        // ShowInTaskbar, native restore and owner activation can replace the
                        // compositor surface after Show; refresh the final visible window group.
                        foreach (Window restored in Application.Current.Windows.Cast<Window>())
                            if (restored.IsVisible) Services.WindowSystemShadow.RefreshAfterRestore(restored);
                        QueueAutoHide();
                    });
            }
        });
    }

    private void GuardToolWindowClose()
    {
        if (_isExplicitExit || !IsVisible || _visibilitySession.IsHidden
            || IsApplicationForeground(GetForegroundWindow()) != true) return;
        // Closing an owned window briefly releases foreground before Windows activates
        // its owner. Invalidate queued hide checks and wait for that activation handoff.
        // Completion also runs when Closing is cancelled; no guard can remain stuck.
        long revision = _visibilitySession.BeginRestore();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _visibilitySession.CompleteRestore(revision);
            _visibilitySession.RecordForeground(IsApplicationForeground(GetForegroundWindow()));
            QueueAutoHide();
        });
    }

    internal void QueueAutoHide()
    {
        if (_isExplicitExit || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        if (DataContext is ViewModels.MainViewModel vm && vm.IsWindowPinned) return;
        long revision = _visibilitySession.Revision;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_isExplicitExit || !IsVisible || !_visibilitySession.CanAutoHide(revision)) return;
            switch (_visibilitySession.OnForegroundChanged(revision, IsApplicationForeground(GetForegroundWindow()), IsDialogOpen))
            {
                case Services.AutoHideAction.Hide:
                    HideApplicationWindowsForAutoHide();
                    break;
                case Services.AutoHideAction.SendBehind:
                    SetApplicationTopmost(false);
                    break;
            }
        });
    }

    /// <summary>
    /// True while a modal window or a file picker is open. WPF ends ShowDialog when its window is hidden, so
    /// the dialog would count as cancelled and come back later with buttons that do nothing.
    /// </summary>
    private static bool IsDialogOpen => App.SuppressAutoHide || ComponentDispatcher.IsThreadModal;

    private static void SetApplicationTopmost(bool topmost)
    {
        foreach (Window window in Application.Current.Windows.Cast<Window>().ToArray())
            if (window is not Views.ModeToastWindow and not Views.MediaFlyoutWindow && (!topmost || window.IsVisible))
                window.Topmost = topmost;
    }

    public void HideApplicationWindowsForAutoHide()
    {
        RunOnUi(() =>
        {
            if (IsDialogOpen) return;
            var visibleWindows = Application.Current.Windows.Cast<Window>()
                .Where(window => window is not Views.ModeToastWindow and not Views.MediaFlyoutWindow && window.IsVisible).ToArray();
            Window? activeWindow = visibleWindows.LastOrDefault(window => window.IsActive)
                ?? (visibleWindows.Contains(_lastActiveWindow) ? _lastActiveWindow : null)
                ?? visibleWindows.OrderBy(OwnerDepth).LastOrDefault();
            SetApplicationTopmost(false);
            if (!_visibilitySession.BeginHide(visibleWindows.Where(window => window != this), activeWindow)) return;
            long hideRevision = _visibilitySession.Revision;
            // Snapshot first: hiding owned windows changes WPF's window/activation state.
            // Keep ShowInTaskbar unchanged until AFTER the exit animation hides the window
            // (toggling ShowInTaskbar on a visible WPF window triggers WM_STYLECHANGED flicker).
            foreach (Window window in visibleWindows.Where(window => window != this).OrderByDescending(OwnerDepth))
            {
                try
                {
                    Window captured = window;
                    Services.FluentWindowAnimator.AnimateWindowExit(captured, () =>
                    {
                        try
                        {
                            if (_visibilitySession.Revision == hideRevision && captured.IsVisible)
                            {
                                captured.Hide();
                                captured.ShowInTaskbar = false;
                            }
                        }
                        catch (InvalidOperationException) { }
                    }, toOffsetYDips: 10.0, toScale: 0.98, durationMs: 140);
                }
                catch (InvalidOperationException) { /* Window closed during this hide cycle. */ }
            }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Services.FluentWindowAnimator.AnimateWindowExit(this, () =>
            {
                if (_visibilitySession.Revision == hideRevision && IsVisible)
                {
                    Hide();
                    ShowInTaskbar = false;
                    ScheduleHiddenToolWindowCleanup(hideRevision);
                }
            }, toOffsetYDips: 10.0, toScale: 0.98, durationMs: 145);
        });
    }

    public void ToggleAppVisibility()
    {
        RunOnUi(() =>
        {
            if (_isExplicitExit) return;
            if (IsVisible && !IsDialogOpen && IsApplicationForeground(GetForegroundWindow()) == true)
                HideApplicationWindowsForAutoHide();
            else ShowAndRestore();
        });
    }

    private static int OwnerDepth(Window window)
    {
        int depth = 0;
        while (window.Owner is Window owner) { depth++; window = owner; }
        return depth;
    }

    private static bool? IsApplicationForeground(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return null;
        if (GetWindowThreadProcessId(foreground, out uint processId) == 0 || processId == 0) return null;
        // Includes WPF dropdown HWNDs and native dialogs, not just top-level WPF windows.
        return processId == (uint)Environment.ProcessId;
    }

    private static void ForceToForeground(Window window)
    {
        if (!window.Dispatcher.CheckAccess())
        {
            _ = window.Dispatcher.BeginInvoke(() => ForceToForeground(window));
            return;
        }
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        ShowWindow(hwnd, SwRestore);
        window.Activate();
        if (GetForegroundWindow() == hwnd) return;
        IntPtr foreground = GetForegroundWindow();
        uint targetThread = GetWindowThreadProcessId(hwnd, out _);
        uint foregroundThread = foreground != IntPtr.Zero ? GetWindowThreadProcessId(foreground, out _) : 0;
        if (foregroundThread == 0 || foregroundThread == targetThread ||
            !AttachThreadInput(targetThread, foregroundThread, true))
        {
            SetForegroundWindow(hwnd);
            return;
        }
        try { SetForegroundWindow(hwnd); window.Activate(); }
        finally { AttachThreadInput(targetThread, foregroundThread, false); }
    }

    private const int SwRestore = 9;
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
}
