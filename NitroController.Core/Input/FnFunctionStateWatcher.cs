using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NitroController.Core.Audio;

namespace NitroController.Core.Input;

public enum FnFunctionKind
{
    Touchpad = 1,
    Microphone = 2
}

/// <summary>
/// Watches Touchpad (Acer WMI APGeEvent 0x01/0x83 + PrecisionTouchPad registry + hotkeys)
/// and Microphone Mute (CoreAudio IAudioEndpointVolumeCallback + Acer WMI 0x01/0x4A + hotkeys)
/// for instant, zero-polling Fn-key OSD toasts with 350ms duplicate suppression.
/// </summary>
public sealed class FnFunctionStateWatcher : IDisposable
{
    private const int DedupWindowMs = 350;
    private const uint RegNotifyChangeLastSet = 0x00000004;

    private readonly object _sync = new();
    private readonly Dictionary<FnFunctionKind, (bool State, long TickMs)> _lastEmitted = new();
    private readonly CancellationTokenSource _cts = new();
    private CoreAudioInterop.IMMDeviceEnumerator? _audioEnumerator;
    private CoreAudioInterop.IMMDevice? _micDevice;
    private CoreAudioInterop.IAudioEndpointVolume? _micEndpointVolume;
    private MicVolumeCallback? _micCallback;
    private DefaultMicrophoneChanges? _micChanges;
    private readonly object _micGate = new();
    private bool _hasMicBaseline;
    private bool _lastMicMuted;
    private volatile bool _disposed;

    public event Action<FnFunctionKind, bool>? StateChanged;

    public FnFunctionStateWatcher(bool startBackgroundWatchers = true)
    {
        if (startBackgroundWatchers)
        {
            _ = Task.Run(() => WatchRegistryLoop(
                Registry.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status",
                FnFunctionKind.Touchpad,
                TryReadTouchpadEnabled,
                _cts.Token));

            _ = Task.Run(StartMicrophoneWatch);
        }
    }

    public static bool TryReadTouchpadEnabled(out bool enabled)
    {
        enabled = true;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status");
            if (key?.GetValue("Enabled") is int val)
            {
                enabled = val != 0;
                return true;
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
        return false;
    }

    public static bool TryReadMicrophoneMuted(out bool isMuted)
    {
        bool muted = false;
        bool ok = WithDefaultMicrophone(volume => volume.GetMute(out muted) == 0);
        isMuted = ok && muted;
        return ok;
    }

    /// <summary>Mutes or unmutes the default Windows microphone. Returns false when there is none.</summary>
    public static bool TryToggleMicrophoneMuted() => WithDefaultMicrophone(volume =>
    {
        Guid context = Guid.Empty;
        return volume.GetMute(out bool muted) == 0 && volume.SetMute(!muted, ref context) >= 0;
    });

    private static bool WithDefaultMicrophone(Func<CoreAudioInterop.IAudioEndpointVolume, bool> action)
    {
        CoreAudioInterop.IMMDeviceEnumerator? enumerator = null;
        CoreAudioInterop.IMMDevice? device = null;
        CoreAudioInterop.IAudioEndpointVolume? endpointVolume = null;
        try
        {
            enumerator = (CoreAudioInterop.IMMDeviceEnumerator)new CoreAudioInterop.MMDeviceEnumeratorClass();
            int hr = enumerator.GetDefaultAudioEndpoint(CoreAudioInterop.ECapture, CoreAudioInterop.EConsole, out device);
            if (hr != 0 || device == null) return false;

            Guid iid = CoreAudioInterop.IidIAudioEndpointVolume;
            hr = device.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out object obj);
            if (hr != 0 || obj is not CoreAudioInterop.IAudioEndpointVolume vol) return false;
            endpointVolume = vol;

            return action(endpointVolume);
        }
        catch
        {
            return false;
        }
        finally
        {
            CoreAudioInterop.SafeReleaseComObject(endpointVolume);
            CoreAudioInterop.SafeReleaseComObject(device);
            CoreAudioInterop.SafeReleaseComObject(enumerator);
        }
    }

    /// <summary>
    /// Handles Acer WMI APGeEvent hotkey packets directly from EC:
    /// - Category 0x01, ID 0x83: Touchpad toggle (Param == 0 => Off, Param != 0 => On)
    /// - Category 0x01, ID 0x4A: Microphone mute toggle (reads real CoreAudio mute state)
    /// </summary>
    public bool NotifyAcerWmiHotKey(byte category, byte subEventId, ushort param)
    {
        if (_disposed || category != 0x01)
            return false;

        if (subEventId == 0x83)
        {
            bool touchpadOn = param != 0;
            EmitIfNotDuplicate(FnFunctionKind.Touchpad, touchpadOn, Environment.TickCount64);
            return true;
        }

        if (subEventId == 0x4A)
        {
            NotifyHotkeyPressed(FnFunctionKind.Microphone);
            return true;
        }

        return false;
    }

    public void NotifyHotkeyPressed(FnFunctionKind kind)
    {
        if (_disposed) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(90, _cts.Token).ConfigureAwait(false);
                bool? active = kind switch
                {
                    FnFunctionKind.Touchpad => TryReadTouchpadEnabled(out bool tp) ? tp : ToggleFallback(kind),
                    FnFunctionKind.Microphone => TryReadMicrophoneMuted(out bool muted) ? !muted : ToggleFallback(kind),
                    _ => null
                };
                if (active.HasValue)
                    EmitIfNotDuplicate(kind, active.Value, Environment.TickCount64);
            }
            catch (OperationCanceledException) { }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        });
    }

    internal bool EmitIfNotDuplicate(FnFunctionKind kind, bool isActive, long nowMs)
    {
        lock (_sync)
        {
            if (_disposed) return false;
            if (_lastEmitted.TryGetValue(kind, out var prev)
                && prev.State == isActive
                && nowMs - prev.TickMs < DedupWindowMs)
            {
                return false;
            }
            _lastEmitted[kind] = (isActive, nowMs);
        }

        StateChanged?.Invoke(kind, isActive);
        return true;
    }

    private bool ToggleFallback(FnFunctionKind kind)
    {
        lock (_sync)
        {
            if (_lastEmitted.TryGetValue(kind, out var prev))
                return !prev.State;
            return false;
        }
    }

    private void StartMicrophoneWatch()
    {
        lock (_micGate)
        {
            if (_disposed) return;
            try
            {
                _audioEnumerator = (CoreAudioInterop.IMMDeviceEnumerator)new CoreAudioInterop.MMDeviceEnumeratorClass();
                var changes = new DefaultMicrophoneChanges(() => Task.Run(AttachToDefaultMicrophone));
                if (_audioEnumerator.RegisterEndpointNotificationCallback(changes) == 0)
                    _micChanges = changes;
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
        AttachToDefaultMicrophone();
    }

    /// <summary>Listens to the microphone Windows uses now, in place of the one before it.</summary>
    private void AttachToDefaultMicrophone()
    {
        lock (_micGate)
        {
            DetachMicrophoneLocked();
            if (_disposed || _audioEnumerator is null) return;
            try
            {
                if (_audioEnumerator.GetDefaultAudioEndpoint(CoreAudioInterop.ECapture, CoreAudioInterop.EConsole, out _micDevice) != 0
                    || _micDevice is null)
                    return;

                Guid iid = CoreAudioInterop.IidIAudioEndpointVolume;
                if (_micDevice.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out object obj) != 0)
                {
                    DetachMicrophoneLocked();
                    return;
                }
                _micEndpointVolume = obj as CoreAudioInterop.IAudioEndpointVolume;
                if (_micEndpointVolume is null)
                {
                    CoreAudioInterop.SafeReleaseComObject(obj);
                    DetachMicrophoneLocked();
                    return;
                }

                // Another microphone with another mute state is not a key press, so it only sets the baseline.
                _hasMicBaseline = _micEndpointVolume.GetMute(out bool muted) == 0;
                _lastMicMuted = muted;

                var callback = new MicVolumeCallback(OnCoreAudioMicNotify);
                if (_micEndpointVolume.RegisterControlChangeNotify(callback) == 0)
                    _micCallback = callback;
                else
                    DetachMicrophoneLocked();
            }
            catch (Exception ex)
            {
                AppLogger.Ignored(ex);
                DetachMicrophoneLocked();
            }
        }
    }

    private void DetachMicrophoneLocked()
    {
        try
        {
            if (_micEndpointVolume is not null && _micCallback is not null)
                _micEndpointVolume.UnregisterControlChangeNotify(_micCallback);
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
        _micCallback = null;
        CoreAudioInterop.SafeReleaseComObject(_micEndpointVolume);
        _micEndpointVolume = null;
        CoreAudioInterop.SafeReleaseComObject(_micDevice);
        _micDevice = null;
    }

    private void StopMicrophoneWatch()
    {
        lock (_micGate)
        {
            DetachMicrophoneLocked();
            try
            {
                if (_audioEnumerator is not null && _micChanges is not null)
                    _audioEnumerator.UnregisterEndpointNotificationCallback(_micChanges);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _micChanges = null;
            CoreAudioInterop.SafeReleaseComObject(_audioEnumerator);
            _audioEnumerator = null;
        }
    }

    private void OnCoreAudioMicNotify(bool isMuted)
    {
        if (_disposed) return;
        if (_hasMicBaseline && _lastMicMuted == isMuted)
            return;
        _hasMicBaseline = true;
        _lastMicMuted = isMuted;
        EmitIfNotDuplicate(FnFunctionKind.Microphone, !isMuted, Environment.TickCount64);
    }

    private sealed class MicVolumeCallback : CoreAudioInterop.IAudioEndpointVolumeCallback
    {
        private readonly Action<bool> _onMutedChanged;
        public MicVolumeCallback(Action<bool> onMutedChanged) => _onMutedChanged = onMutedChanged;

        public int OnNotify(IntPtr pNotify)
        {
            try
            {
                if (pNotify != IntPtr.Zero)
                {
                    var data = Marshal.PtrToStructure<CoreAudioInterop.AudioVolumeNotificationData>(pNotify);
                    _onMutedChanged(data.Muted);
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return 0;
        }
    }

    /// <summary>Windows calls this on its own audio thread, which must not call back into the audio objects.</summary>
    internal sealed class DefaultMicrophoneChanges(Action onChanged) : CoreAudioInterop.IMMNotificationClient
    {
        public int OnDefaultDeviceChanged(int dataFlow, int role, string? deviceId)
        {
            // One switch is reported once per role.
            if (dataFlow == CoreAudioInterop.ECapture && role == CoreAudioInterop.EConsole) onChanged();
            return 0;
        }

        public int OnDeviceStateChanged(string deviceId, uint newState) => 0;
        public int OnDeviceAdded(string deviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnPropertyValueChanged(string deviceId, CoreAudioInterop.PropertyKey key) => 0;
    }

    private delegate bool StateReader(out bool value);

    private void WatchRegistryLoop(RegistryKey root, string subKeyPath, FnFunctionKind kind, StateReader reader, CancellationToken token)
    {
        bool hasBaseline = reader(out bool lastState);
        while (!token.IsCancellationRequested && !_disposed)
        {
            try
            {
                using var key = root.OpenSubKey(subKeyPath, writable: false);
                if (key == null) return;

                using var waitEvent = new ManualResetEvent(false);
                int status = RegNotifyChangeKeyValue(
                    key.Handle.DangerousGetHandle(),
                    bWatchSubtree: false,
                    dwNotifyFilter: RegNotifyChangeLastSet,
                    hEvent: waitEvent.SafeWaitHandle.DangerousGetHandle(),
                    fAsynchronous: true);

                if (status != 0) return;

                int signaled = WaitHandle.WaitAny(new[] { waitEvent, token.WaitHandle });
                if (signaled != 0 || token.IsCancellationRequested || _disposed)
                    return;

                if (reader(out bool current))
                {
                    if (!hasBaseline || current != lastState)
                    {
                        hasBaseline = true;
                        lastState = current;
                        EmitIfNotDuplicate(kind, current, Environment.TickCount64);
                    }
                }
            }
            catch
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }
        // The audio objects were made on a pool thread and may refuse calls from the window's thread.
        try { Task.Run(StopMicrophoneWatch).Wait(1000); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        try { _cts.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        try { _cts.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern int RegNotifyChangeKeyValue(
        IntPtr hKey,
        [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        uint dwNotifyFilter,
        IntPtr hEvent,
        [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);
}
