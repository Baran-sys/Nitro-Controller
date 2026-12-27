namespace NitroController.Frontend.Services;

internal enum AutoHideAction { None, Hide, SendBehind }

/// <summary>Tracks one hide/restore cycle; UI-thread-owned, without native window calls.</summary>
internal sealed class WindowVisibilitySession<TWindow> where TWindow : class
{
    public IReadOnlyList<TWindow> HiddenWindows { get; private set; } = Array.Empty<TWindow>();
    public TWindow? PreferredWindow { get; private set; }
    public long Revision { get; private set; }
    public bool IsHidden { get; private set; }
    public bool IsRestoring { get; private set; }
    private bool _hasHadForeground;

    public bool BeginHide(IEnumerable<TWindow> visibleWindows, TWindow? activeWindow)
    {
        if (IsHidden) return false;
        HiddenWindows = visibleWindows.ToArray();
        PreferredWindow = activeWindow;
        IsHidden = true;
        _hasHadForeground = false;
        IsRestoring = false;
        Revision++;
        return true;
    }

    public long BeginRestore()
    {
        IsHidden = false;
        IsRestoring = true;
        _hasHadForeground = false;
        return ++Revision;
    }

    public void CompleteRestore(long revision)
    {
        if (revision != Revision) return;
        HiddenWindows = Array.Empty<TWindow>();
        PreferredWindow = null;
        IsRestoring = false;
    }

    /// <summary>Drops windows that are about to be closed; the others still come back on restore.</summary>
    public void Forget(IReadOnlyCollection<TWindow> closing)
    {
        HiddenWindows = HiddenWindows.Where(window => !closing.Contains(window)).ToArray();
        if (PreferredWindow is not null && closing.Contains(PreferredWindow)) PreferredWindow = null;
    }

    public void RecordForeground(bool? applicationForeground)
    {
        if (!IsHidden && applicationForeground == true) _hasHadForeground = true;
    }

    public bool ShouldAutoHide(long revision, bool? applicationForeground)
    {
        if (revision != Revision) return false;
        RecordForeground(applicationForeground);
        return CanAutoHide(revision) && _hasHadForeground && applicationForeground == false;
    }

    /// <summary>What a click outside the app does. Hiding a dialog would end it as if it had been cancelled.</summary>
    public AutoHideAction OnForegroundChanged(long revision, bool? applicationForeground, bool dialogOpen) =>
        !ShouldAutoHide(revision, applicationForeground) ? AutoHideAction.None
            : dialogOpen ? AutoHideAction.SendBehind
            : AutoHideAction.Hide;

    public bool CanAutoHide(long revision) =>
        revision == Revision && !IsHidden && !IsRestoring;
}
