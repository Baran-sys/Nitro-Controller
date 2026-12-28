using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace NitroController.Frontend.Services;

internal sealed record MediaSnapshot(
    string AppId,
    string AppName,
    BitmapSource? AppIcon,
    string Title,
    string Artist,
    bool IsPlaying,
    bool CanPrevious,
    bool CanNext,
    byte[]? ThumbnailBytes,
    int SessionIndex,
    int SessionCount);

/// <summary>
/// Pure WinRT/COM client for Windows Global System Media Transport Controls (SMTC).
/// Supports multi-session enumeration, source switching, real Shell app icon/name resolution,
/// and playback controls capability flags — zero NuGet dependencies, 100% single-file compatible.
/// </summary>
internal sealed class MediaSessionService : IDisposable
{
    private static Guid IidSessionManagerStatics = new("2050C4EE-11A0-57DE-AED7-C97C70338245");
    private static Guid IidSessionManager = new("CACE8EAC-E86E-504A-AB31-5FF8FF1BCE49");
    private static Guid IidSession = new("7148C835-9B14-5AE2-AB85-DC9B1C14E1A8");
    private static Guid IidMediaProperties = new("68856CF6-ADB4-54B2-AC16-05837907ACB6");
    private static Guid IidPlaybackInfo = new("94B4B6CF-E8BA-51AD-87A7-C10ADE106127");
    private static Guid IidPlaybackControls = new("6501A3E6-BC7A-503A-BB1B-68F158F3FB03");
    private static Guid IidStreamRef = new("33EE3134-1DD6-4E3A-8067-D1C162E8642B");
    private static Guid IidRandomAccessStream = new("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
    private static Guid IidDataReaderFactory = new("D7527847-57DA-4E15-914C-06806699A098");
    private static Guid IidDataReader = new("E2B50029-B4C1-4314-A4B8-FB813A2F275E");
    private static Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static Guid IidClosable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");

    private const int PlaybackStatusPlaying = 4;
    private const int PlaybackStatusPaused = 5;
    private const uint MaxThumbnailBytes = 4 * 1024 * 1024;

    private sealed class TrackedSessionState
    {
        public string AppId = string.Empty;
        public string Title = string.Empty;
        public string Artist = string.Empty;
        public int PlaybackStatus = -1;
        public bool CanPrevious = true;
        public bool CanNext = true;
        public byte[]? ThumbnailBytes;
    }

    private readonly CancellationTokenSource _cts = new();
    private readonly AutoResetEvent _pollNow = new(false);
    private readonly object _sync = new();
    private readonly Dictionary<string, TrackedSessionState> _sessionStates = new(StringComparer.OrdinalIgnoreCase);

    private Thread? _workerThread;
    private IntPtr _sessionManager;
    private bool _disposed;
    private volatile bool _enabled = true;
    private volatile bool _autoShowOnTrackChange = false;
    private volatile bool _forceNotifyNext;
    private volatile bool _flyoutVisible;
    private bool _hasBaseline;
    private long? _lastPollEndMs;

    private List<string> _orderedAppIds = new();
    private string? _activeAppId;
    private string? _pinnedAppId;

    public event Action<MediaSnapshot>? MediaChanged;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            if (value && !_disposed)
                Start();
            Wake();
        }
    }

    public bool AutoShowOnTrackChange
    {
        get => _autoShowOnTrackChange;
        set
        {
            _autoShowOnTrackChange = value;
            Wake();
        }
    }

    public void SetFlyoutVisible(bool visible)
    {
        _flyoutVisible = visible;
        if (visible) Wake();
    }

    private void Wake()
    {
        try { _pollNow.Set(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Players are only watched while something on screen depends on it. Otherwise the next media key
    /// or setting change wakes the watcher.
    /// </summary>
    internal static int NextPollDelayMs(bool autoShow, bool flyoutVisible, bool hasSessions)
    {
        if (!autoShow && !flyoutVisible) return Timeout.Infinite;
        return flyoutVisible || hasSessions ? 500 : 1500;
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _workerThread is not null)
                return;

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "NitroController_SmtcWatcher"
            };
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();
        }
    }

    public void ClearPinnedSource()
    {
        lock (_sync)
        {
            _pinnedAppId = null;
        }
    }

    public void CycleNextSession()
    {
        MediaSnapshot? nextSnapshot = null;
        lock (_sync)
        {
            if (_orderedAppIds.Count <= 1)
                return;

            int curIdx = _activeAppId is not null
                ? _orderedAppIds.FindIndex(id => string.Equals(id, _activeAppId, StringComparison.OrdinalIgnoreCase))
                : 0;
            int nextIdx = (curIdx + 1) % _orderedAppIds.Count;
            string nextId = _orderedAppIds[nextIdx];
            _pinnedAppId = nextId;
            _activeAppId = nextId;

            if (_sessionStates.TryGetValue(nextId, out var st) && !string.IsNullOrWhiteSpace(st.Title))
            {
                nextSnapshot = BuildSnapshot(st, nextIdx, _orderedAppIds.Count);
            }
        }

        if (nextSnapshot is not null)
            MediaChanged?.Invoke(nextSnapshot);
    }

    public void NotifyMediaKeyPressed()
    {
        if (_disposed || !_enabled)
            return;
        _forceNotifyNext = true;
        Wake();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(140, _cts.Token);
                _pollNow.Set();
                await Task.Delay(260, _cts.Token);
                _pollNow.Set();
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        });
    }

    public void TogglePlayPause() => InvokeTransportCommand(slot: 20);
    public void SkipNext() => InvokeTransportCommand(slot: 16);
    public void SkipPrevious() => InvokeTransportCommand(slot: 17);

    public MediaSnapshot? GetCurrentSnapshotNow()
    {
        lock (_sync)
        {
            if (_orderedAppIds.Count == 0)
                return null;

            string targetId = _pinnedAppId ?? _activeAppId ?? _orderedAppIds[0];
            int idx = _orderedAppIds.FindIndex(id => string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                idx = 0;
                targetId = _orderedAppIds[0];
            }

            if (_sessionStates.TryGetValue(targetId, out var st) && !string.IsNullOrWhiteSpace(st.Title))
                return BuildSnapshot(st, idx, _orderedAppIds.Count);
            return null;
        }
    }

    private void InvokeTransportCommand(int slot)
    {
        if (_disposed)
            return;

        string? targetAppId;
        lock (_sync)
        {
            targetAppId = _pinnedAppId ?? _activeAppId;
        }

        _ = Task.Run(() =>
        {
            try
            {
                // A player can take a second to answer, and the flyout's buttons need the lock meanwhile.
                IntPtr manager;
                lock (_sync)
                {
                    manager = _sessionManager;
                    if (manager == IntPtr.Zero)
                        return;
                    Marshal.AddRef(manager);
                }
                try
                {
                    IntPtr session = TryFindSessionByAppId(manager, targetAppId);
                    if (session == IntPtr.Zero && !TryGetCurrentSession(manager, out session))
                        return;

                    try
                    {
                        if (Call<GetPtrFn>(session, slot)(session, out IntPtr asyncOp) == 0 && asyncOp != IntPtr.Zero)
                        {
                            try { WaitAsyncOperationBool(asyncOp, 1000); }
                            finally { SafeRelease(ref asyncOp); }
                        }
                    }
                    finally
                    {
                        SafeRelease(ref session);
                    }
                }
                finally
                {
                    SafeRelease(ref manager);
                }
                Thread.Sleep(100);
                Wake();
                Thread.Sleep(250);
                Wake();
            }
            catch (Exception ex)
            {
                AppLogger.Error($"SMTC command failed: {ex.Message}");
            }
        });
    }

    private void ReleaseSessionState()
    {
        lock (_sync)
        {
            SafeRelease(ref _sessionManager);
            _sessionStates.Clear();
            _orderedAppIds.Clear();
            _activeAppId = null;
            _pinnedAppId = null;
            _hasBaseline = false;
        }
        _forceNotifyNext = false;
    }

    private void WorkerLoop()
    {
        _ = RoInitialize(1); // RO_INIT_MULTITHREADED
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (!_enabled)
                {
                    ReleaseSessionState();
                    WaitHandle.WaitAny([_pollNow, _cts.Token.WaitHandle], Timeout.Infinite);
                    continue;
                }

                try
                {
                    PollOnce();
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"SMTC poll error: {ex.Message}");
                }
                _lastPollEndMs = Environment.TickCount64;

                int waitMs;
                lock (_sync)
                {
                    waitMs = NextPollDelayMs(_autoShowOnTrackChange, _flyoutVisible, _orderedAppIds.Count > 0);
                }
                WaitHandle.WaitAny([_pollNow, _cts.Token.WaitHandle], waitMs);
            }
        }
        finally
        {
            ReleaseSessionState();
            RoUninitialize();
        }
    }

    private void PollOnce()
    {
        // Only this thread replaces the manager. Asking Windows for one can take seconds, so not under the lock.
        IntPtr manager = _sessionManager;
        if (manager == IntPtr.Zero)
        {
            manager = TryRequestSessionManager();
            lock (_sync) _sessionManager = manager;
        }
        if (manager == IntPtr.Zero)
            return;

        bool isWatching = Environment.TickCount64 - _lastPollEndMs < 3000;

        var rawSessions = GetAllSessions(manager, out bool managerFailed);
        if (managerFailed)
        {
            // The Windows media service restarted: this manager stays dead, so the next poll asks for a new one.
            // A waiting media key keeps its turn.
            lock (_sync) SafeRelease(ref _sessionManager);
            return;
        }
        if (rawSessions.Count == 0)
        {
            lock (_sync)
            {
                _orderedAppIds.Clear();
                _activeAppId = null;
                _pinnedAppId = null;
                DropClosedThumbnailsLocked([]);
            }
            _forceNotifyNext = false;
            return;
        }

        string? currentSessionAppId = null;
        if (TryGetCurrentSession(manager, out IntPtr curSess))
        {
            try { currentSessionAppId = ReadHStringProperty(curSess, slot: 6); }
            finally { SafeRelease(ref curSess); }
        }

        var validAppIds = new List<string>(rawSessions.Count);
        string? changedAppId = null;

        try
        {
            foreach (IntPtr session in rawSessions)
            {
                string appId = ReadHStringProperty(session, slot: 6);
                if (string.IsNullOrWhiteSpace(appId))
                    continue;
                // Two windows of one player share an id; reading both would look like a new track on every poll.
                if (validAppIds.Exists(id => string.Equals(id, appId, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var (playbackStatus, canPrev, canNext) = ReadPlaybackInfo(session);
                if (!TryReadMediaProperties(session, out string title, out string artist, out IntPtr thumbRef))
                    continue;

                try
                {
                    if (string.IsNullOrWhiteSpace(title))
                        continue;

                    validAppIds.Add(appId);

                    TrackedSessionState state;
                    bool existed;
                    lock (_sync)
                    {
                        existed = _sessionStates.TryGetValue(appId, out state!);
                        if (!existed)
                        {
                            state = new TrackedSessionState { AppId = appId };
                            _sessionStates[appId] = state;
                        }
                    }

                    bool trackChanged =
                        !string.Equals(title, state.Title, StringComparison.Ordinal) ||
                        !string.Equals(artist, state.Artist, StringComparison.Ordinal);

                    bool playbackToggled =
                        existed &&
                        playbackStatus != state.PlaybackStatus &&
                        (playbackStatus == PlaybackStatusPlaying || playbackStatus == PlaybackStatusPaused) &&
                        (state.PlaybackStatus == PlaybackStatusPlaying || state.PlaybackStatus == PlaybackStatusPaused);

                    bool hadThumb = state.ThumbnailBytes is { Length: > 0 };
                    bool hasThumbNow = thumbRef != IntPtr.Zero;
                    byte[]? newThumb = state.ThumbnailBytes;
                    if (!hasThumbNow)
                    {
                        newThumb = null;
                    }
                    else if (trackChanged || !hadThumb)
                    {
                        newThumb = TryReadThumbnailBytes(thumbRef);
                    }

                    lock (_sync)
                    {
                        state.Title = title;
                        state.Artist = artist;
                        state.PlaybackStatus = playbackStatus;
                        state.CanPrevious = canPrev;
                        state.CanNext = canNext;
                        state.ThumbnailBytes = newThumb;
                    }

                    // After a pause in watching, a difference says nothing about what changed just now.
                    if (_hasBaseline && isWatching && (trackChanged || playbackToggled))
                    {
                        // Prefer the session that actually changed (or matches currentSessionAppId).
                        if (changedAppId is null || string.Equals(appId, currentSessionAppId, StringComparison.OrdinalIgnoreCase))
                            changedAppId = appId;
                    }
                }
                finally
                {
                    SafeRelease(ref thumbRef);
                }
            }
        }
        finally
        {
            foreach (IntPtr s in rawSessions)
            {
                IntPtr copy = s;
                SafeRelease(ref copy);
            }
        }

        if (validAppIds.Count == 0)
        {
            _forceNotifyNext = false;
            return;
        }

        bool forced = _forceNotifyNext;
        _forceNotifyNext = false;

        TrackedSessionState? toNotify = null;
        int notifyIndex = 0;
        lock (_sync)
        {
            _orderedAppIds = validAppIds;
            DropClosedThumbnailsLocked(validAppIds);

            // Prune closed sessions
            if (_pinnedAppId is not null && !validAppIds.Exists(id => string.Equals(id, _pinnedAppId, StringComparison.OrdinalIgnoreCase)))
                _pinnedAppId = null;

            string? chosenId = null;
            if (forced)
            {
                chosenId = _pinnedAppId ?? changedAppId ?? currentSessionAppId ?? _activeAppId ?? validAppIds[0];
            }
            else if (changedAppId is not null && (_autoShowOnTrackChange || _flyoutVisible))
            {
                // Only auto-pop on automatic track changes when the user opted in,
                // or update in place if the flyout is already visible on screen.
                chosenId = changedAppId;
                if (_pinnedAppId is not null && !string.Equals(_pinnedAppId, changedAppId, StringComparison.OrdinalIgnoreCase))
                    _pinnedAppId = null;
            }
            else if (!_hasBaseline)
            {
                _activeAppId = currentSessionAppId ?? validAppIds[0];
                _hasBaseline = true;
            }

            if (chosenId is not null)
            {
                int idx = validAppIds.FindIndex(id => string.Equals(id, chosenId, StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                {
                    idx = 0;
                    chosenId = validAppIds[0];
                }
                _activeAppId = chosenId;
                _hasBaseline = true;

                if (_sessionStates.TryGetValue(chosenId, out var st) && !string.IsNullOrWhiteSpace(st.Title))
                {
                    toNotify = st;
                    notifyIndex = idx;
                }
            }
        }

        // Finding an app's name and icon can be slow the first time. Only this thread changes the state.
        if (toNotify is not null)
            MediaChanged?.Invoke(BuildSnapshot(toNotify, notifyIndex, validAppIds.Count));
    }

    /// <summary>Album art can be 4 MB per app. The rest is kept, so a session that returns is not taken for a new track.</summary>
    private void DropClosedThumbnailsLocked(List<string> openAppIds)
    {
        foreach (var (appId, state) in _sessionStates)
        {
            if (!openAppIds.Contains(appId, StringComparer.OrdinalIgnoreCase))
                state.ThumbnailBytes = null;
        }
    }

    private static MediaSnapshot BuildSnapshot(TrackedSessionState st, int sessionIndex, int sessionCount)
    {
        var appInfo = ShellAppInfoResolver.Resolve(st.AppId);
        return new MediaSnapshot(
            st.AppId,
            appInfo.DisplayName,
            appInfo.Icon,
            st.Title,
            st.Artist,
            st.PlaybackStatus == PlaybackStatusPlaying,
            st.CanPrevious,
            st.CanNext,
            st.ThumbnailBytes,
            sessionIndex,
            sessionCount);
    }

    public static string FormatFriendlyAppName(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return "Media";

        string lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("gemini")) return "Gemini";
        if (lower.Contains("chrome")) return "Google Chrome";
        if (lower.Contains("msedge")) return "Microsoft Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("floorp")) return "Floorp";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("vivaldi")) return "Vivaldi";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("zunemusic") || lower.Contains("music.ui")) return "Media Player";
        if (lower.Contains("tidal")) return "TIDAL";
        if (lower.Contains("deezer")) return "Deezer";
        if (lower.Contains("foobar")) return "foobar2000";
        if (lower.Contains("discord")) return "Discord";
        if (lower.Contains("mpv")) return "mpv";
        if (lower.Contains("potplayer")) return "PotPlayer";

        string cleaned = appId;
        int bang = cleaned.IndexOf('!');
        if (bang > 0) cleaned = cleaned[..bang];
        int underscore = cleaned.IndexOf('_');
        if (underscore > 0) cleaned = cleaned[..underscore];
        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[..^4];
        if (cleaned.EndsWith(".windows", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[..^8];
        int dot = cleaned.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < cleaned.Length)
            cleaned = cleaned[(dot + 1)..];

        cleaned = cleaned.Trim();
        if (cleaned.Length == 0)
            return "Media";
        return char.ToUpperInvariant(cleaned[0]) + cleaned[1..];
    }

    private static List<IntPtr> GetAllSessions(IntPtr manager, out bool managerFailed)
    {
        var result = new List<IntPtr>();
        // IGlobalSystemMediaTransportControlsSessionManager::GetSessions -> slot 7
        managerFailed = Call<GetPtrFn>(manager, 7)(manager, out IntPtr vectorView) != 0;
        if (managerFailed || vectorView == IntPtr.Zero)
            return result;

        try
        {
            // IVectorView<T>::get_Size -> slot 7, GetAt -> slot 6
            if (Call<GetUInt32Fn>(vectorView, 7)(vectorView, out uint count) != 0 || count == 0)
                return result;

            uint capped = Math.Min(count, 16u);
            for (uint i = 0; i < capped; i++)
            {
                if (Call<GetAtFn>(vectorView, 6)(vectorView, i, out IntPtr rawSession) == 0 && rawSession != IntPtr.Zero)
                {
                    try
                    {
                        if (TryQi(rawSession, ref IidSession, out IntPtr sess))
                            result.Add(sess);
                    }
                    finally
                    {
                        SafeRelease(ref rawSession);
                    }
                }
            }
        }
        finally
        {
            SafeRelease(ref vectorView);
        }

        return result;
    }

    private static IntPtr TryFindSessionByAppId(IntPtr manager, string? targetAppId)
    {
        if (string.IsNullOrWhiteSpace(targetAppId))
            return IntPtr.Zero;

        var sessions = GetAllSessions(manager, out _);
        IntPtr found = IntPtr.Zero;
        foreach (IntPtr s in sessions)
        {
            if (found == IntPtr.Zero)
            {
                string id = ReadHStringProperty(s, slot: 6);
                if (string.Equals(id, targetAppId, StringComparison.OrdinalIgnoreCase))
                {
                    found = s;
                    continue;
                }
            }
            IntPtr copy = s;
            SafeRelease(ref copy);
        }
        return found;
    }

    private static IntPtr TryRequestSessionManager()
    {
        const string className = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
        if (!TryGetActivationFactory(className, ref IidSessionManagerStatics, out IntPtr statics))
            return IntPtr.Zero;

        try
        {
            if (Call<GetPtrFn>(statics, 6)(statics, out IntPtr asyncOp) != 0 || asyncOp == IntPtr.Zero)
                return IntPtr.Zero;
            try
            {
                IntPtr rawMgr = WaitAsyncOperationPtr(asyncOp, 2000);
                if (rawMgr == IntPtr.Zero)
                    return IntPtr.Zero;
                try
                {
                    return TryQi(rawMgr, ref IidSessionManager, out IntPtr mgr) ? mgr : IntPtr.Zero;
                }
                finally
                {
                    SafeRelease(ref rawMgr);
                }
            }
            finally
            {
                SafeRelease(ref asyncOp);
            }
        }
        finally
        {
            SafeRelease(ref statics);
        }
    }

    private static bool TryGetCurrentSession(IntPtr manager, out IntPtr session)
    {
        session = IntPtr.Zero;
        if (Call<GetPtrFn>(manager, 6)(manager, out IntPtr raw) != 0 || raw == IntPtr.Zero)
            return false;
        try
        {
            return TryQi(raw, ref IidSession, out session);
        }
        finally
        {
            SafeRelease(ref raw);
        }
    }

    private static (int Status, bool CanPrev, bool CanNext) ReadPlaybackInfo(IntPtr session)
    {
        if (Call<GetPtrFn>(session, 9)(session, out IntPtr rawInfo) != 0 || rawInfo == IntPtr.Zero)
            return (-1, true, true);
        try
        {
            if (!TryQi(rawInfo, ref IidPlaybackInfo, out IntPtr info))
                return (-1, true, true);
            try
            {
                int status = Call<GetInt32Fn>(info, 7)(info, out int s) == 0 ? s : -1;
                bool canPrev = true;
                bool canNext = true;

                if (Call<GetPtrFn>(info, 6)(info, out IntPtr rawControls) == 0 && rawControls != IntPtr.Zero)
                {
                    try
                    {
                        if (TryQi(rawControls, ref IidPlaybackControls, out IntPtr controls))
                        {
                            try
                            {
                                if (Call<GetByteFn>(controls, 12)(controls, out byte next) == 0)
                                    canNext = next != 0;
                                if (Call<GetByteFn>(controls, 13)(controls, out byte prev) == 0)
                                    canPrev = prev != 0;
                            }
                            finally { SafeRelease(ref controls); }
                        }
                    }
                    finally { SafeRelease(ref rawControls); }
                }

                return (status, canPrev, canNext);
            }
            finally
            {
                SafeRelease(ref info);
            }
        }
        finally
        {
            SafeRelease(ref rawInfo);
        }
    }

    private static bool TryReadMediaProperties(IntPtr session, out string title, out string artist, out IntPtr thumbRef)
    {
        title = string.Empty;
        artist = string.Empty;
        thumbRef = IntPtr.Zero;

        if (Call<GetPtrFn>(session, 7)(session, out IntPtr asyncOp) != 0 || asyncOp == IntPtr.Zero)
            return false;

        try
        {
            IntPtr rawProps = WaitAsyncOperationPtr(asyncOp, 1500);
            if (rawProps == IntPtr.Zero)
                return false;

            try
            {
                if (!TryQi(rawProps, ref IidMediaProperties, out IntPtr props))
                    return false;
                try
                {
                    title = ReadHStringProperty(props, slot: 6);
                    artist = ReadHStringProperty(props, slot: 9);
                    if (string.IsNullOrWhiteSpace(artist))
                        artist = ReadHStringProperty(props, slot: 8);

                    if (Call<GetPtrFn>(props, 15)(props, out IntPtr rawThumb) == 0 && rawThumb != IntPtr.Zero)
                    {
                        if (!TryQi(rawThumb, ref IidStreamRef, out thumbRef))
                            thumbRef = IntPtr.Zero;
                        SafeRelease(ref rawThumb);
                    }
                    return true;
                }
                finally
                {
                    SafeRelease(ref props);
                }
            }
            finally
            {
                SafeRelease(ref rawProps);
            }
        }
        finally
        {
            SafeRelease(ref asyncOp);
        }
    }

    private static byte[]? TryReadThumbnailBytes(IntPtr streamRef)
    {
        if (Call<GetPtrFn>(streamRef, 6)(streamRef, out IntPtr openOp) != 0 || openOp == IntPtr.Zero)
            return null;

        IntPtr rawStream = IntPtr.Zero;
        IntPtr ras = IntPtr.Zero;
        IntPtr inputStream = IntPtr.Zero;
        IntPtr drFactory = IntPtr.Zero;
        IntPtr rawReader = IntPtr.Zero;
        IntPtr reader = IntPtr.Zero;
        IntPtr loadOp = IntPtr.Zero;

        try
        {
            rawStream = WaitAsyncOperationPtr(openOp, 1500);
            if (rawStream == IntPtr.Zero || !TryQi(rawStream, ref IidRandomAccessStream, out ras))
                return null;

            if (Call<GetUInt64Fn>(ras, 6)(ras, out ulong size) != 0 || size == 0 || size > MaxThumbnailBytes)
                return null;

            if (Call<GetInputStreamAtFn>(ras, 8)(ras, 0UL, out inputStream) != 0 || inputStream == IntPtr.Zero)
                return null;

            if (!TryGetActivationFactory("Windows.Storage.Streams.DataReader", ref IidDataReaderFactory, out drFactory))
                return null;

            if (Call<CreateFromPtrFn>(drFactory, 6)(drFactory, inputStream, out rawReader) != 0 || rawReader == IntPtr.Zero)
                return null;

            if (!TryQi(rawReader, ref IidDataReader, out reader))
                return null;

            uint toRead = (uint)size;
            if (Call<LoadAsyncFn>(reader, 29)(reader, toRead, out loadOp) != 0 || loadOp == IntPtr.Zero)
                return null;

            uint loaded = WaitAsyncOperationUInt32(loadOp, 1500);
            if (loaded == 0 || loaded > MaxThumbnailBytes)
                return null;

            byte[] bytes = new byte[loaded];
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                if (Call<ReadBytesFn>(reader, 14)(reader, loaded, pin.AddrOfPinnedObject()) != 0)
                    return null;
            }
            finally
            {
                pin.Free();
            }

            return bytes;
        }
        catch
        {
            return null;
        }
        finally
        {
            SafeRelease(ref loadOp);
            TryClose(reader);
            SafeRelease(ref reader);
            SafeRelease(ref rawReader);
            SafeRelease(ref drFactory);
            SafeRelease(ref inputStream);
            TryClose(ras);
            SafeRelease(ref ras);
            SafeRelease(ref rawStream);
            SafeRelease(ref openOp);
        }
    }

    private static string ReadHStringProperty(IntPtr comPtr, int slot)
    {
        if (Call<GetPtrFn>(comPtr, slot)(comPtr, out IntPtr hstr) != 0 || hstr == IntPtr.Zero)
            return string.Empty;
        try
        {
            IntPtr raw = WindowsGetStringRawBuffer(hstr, out uint length);
            if (raw == IntPtr.Zero || length == 0)
                return string.Empty;
            return Marshal.PtrToStringUni(raw, (int)length) ?? string.Empty;
        }
        finally
        {
            _ = WindowsDeleteString(hstr);
        }
    }

    private static bool WaitAsyncCompleted(IntPtr asyncOp, int timeoutMs)
    {
        if (!TryQi(asyncOp, ref IidAsyncInfo, out IntPtr info))
            return false;
        try
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                if (Call<GetInt32Fn>(info, 7)(info, out int status) != 0)
                    return false;
                if (status == 1)
                    return true;
                if (status != 0)
                    return false;
                Thread.Sleep(5);
            }
            return false;
        }
        finally
        {
            SafeRelease(ref info);
        }
    }

    private static IntPtr WaitAsyncOperationPtr(IntPtr asyncOp, int timeoutMs)
    {
        if (!WaitAsyncCompleted(asyncOp, timeoutMs))
            return IntPtr.Zero;
        return Call<GetPtrFn>(asyncOp, 8)(asyncOp, out IntPtr result) == 0 ? result : IntPtr.Zero;
    }

    private static uint WaitAsyncOperationUInt32(IntPtr asyncOp, int timeoutMs)
    {
        if (!WaitAsyncCompleted(asyncOp, timeoutMs))
            return 0;
        return Call<GetUInt32Fn>(asyncOp, 8)(asyncOp, out uint result) == 0 ? result : 0;
    }

    private static bool WaitAsyncOperationBool(IntPtr asyncOp, int timeoutMs)
    {
        if (!WaitAsyncCompleted(asyncOp, timeoutMs))
            return false;
        return Call<GetByteFn>(asyncOp, 8)(asyncOp, out byte result) == 0 && result != 0;
    }

    private static void TryClose(IntPtr unk)
    {
        if (unk == IntPtr.Zero) return;
        if (TryQi(unk, ref IidClosable, out IntPtr closable))
        {
            try { _ = Call<VoidFn>(closable, 6)(closable); }
            finally { SafeRelease(ref closable); }
        }
    }

    private static bool TryGetActivationFactory(string className, ref Guid iid, out IntPtr factory)
    {
        factory = IntPtr.Zero;
        if (WindowsCreateString(className, className.Length, out IntPtr hstr) != 0)
            return false;
        try
        {
            return RoGetActivationFactory(hstr, in iid, out factory) == 0 && factory != IntPtr.Zero;
        }
        finally
        {
            _ = WindowsDeleteString(hstr);
        }
    }

    private static bool TryQi(IntPtr unk, ref Guid iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        return unk != IntPtr.Zero && Marshal.QueryInterface(unk, in iid, out result) == 0 && result != IntPtr.Zero;
    }

    private static void SafeRelease(ref IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            Marshal.Release(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static TDelegate Call<TDelegate>(IntPtr comPtr, int vtableSlot) where TDelegate : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, vtableSlot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        Wake();
        // A worker still waiting for a player would crash the app on a disposed handle, so leave them to it.
        if (_workerThread?.Join(TimeSpan.FromSeconds(1)) == false)
            return;
        _pollNow.Dispose();
        _cts.Dispose();
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int VoidFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPtrFn(IntPtr self, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAtFn(IntPtr self, uint index, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFromPtrFn(IntPtr self, IntPtr input, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt32Fn(IntPtr self, out int output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUInt32Fn(IntPtr self, out uint output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUInt64Fn(IntPtr self, out ulong output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetByteFn(IntPtr self, out byte output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInputStreamAtFn(IntPtr self, ulong position, out IntPtr inputStream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int LoadAsyncFn(IntPtr self, uint count, out IntPtr asyncOp);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadBytesFn(IntPtr self, uint length, IntPtr buffer);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern void RoUninitialize();

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
}
