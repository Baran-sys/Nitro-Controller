using System;
using NitroController.Core.Audio;

namespace NitroController.Audio;

/// <summary>
/// Ultra-lightweight Windows Core Audio peak meter using IAudioMeterInformation.
/// Reads the current system render peak level [0.0, 1.0] with near-zero CPU cost,
/// no loopback audio thread, and follows the default output when the user or Windows switches it.
/// </summary>
public sealed class SystemAudioPeakMeter : IDisposable
{
    private readonly object _lock = new();
    private CoreAudioInterop.IMMDeviceEnumerator? _enumerator;
    private CoreAudioInterop.IMMDevice? _device;
    private CoreAudioInterop.IAudioMeterInformation? _meter;
    private const int DeviceCheckIntervalMs = 2000;
    private string? _deviceId;
    private long _nextInitAttemptMs;
    private long _nextDeviceCheckMs;
    private bool _disposed;

    /// <summary>
    /// Reads the current render peak level clamped to [0.0, 1.0]. Returns 0 when silent or unavailable.
    /// </summary>
    public float ReadPeakLevel()
    {
        lock (_lock)
        {
            if (_disposed) return 0f;
            try
            {
                // The old output stays valid and simply goes silent when another one becomes the default.
                if (_meter != null && DefaultOutputChangedLocked())
                {
                    ReleaseComObjectsLocked();
                    _nextInitAttemptMs = 0;
                }
                if (_meter == null && !TryInitializeLocked())
                    return 0f;

                int hr = _meter!.GetPeakValue(out float peak);
                if (hr == 0 && float.IsFinite(peak))
                    return Math.Clamp(peak, 0f, 1f);

                // Endpoint invalidated (e.g. headphones plugged/unplugged); rebind on next tick.
                ReleaseComObjectsLocked();
            }
            catch
            {
                ReleaseComObjectsLocked();
            }
            return 0f;
        }
    }

    /// <summary>
    /// Computes an audio-reactive brightness multiplier in [minFloor, 1.0] using
    /// fast-attack / smooth-release envelope tracking for ambient beat lighting.
    /// </summary>
    public static double ComputeBeatEnvelope(double currentEnvelope, float rawPeak, double dtMs, double minFloor = 0.34)
    {
        double floor = Math.Clamp(minFloor, 0.15, 0.85);
        double clampedPeak = Math.Clamp(rawPeak, 0.0, 1.0);
        // Subtle nonlinear lift so moderate listening volumes still pulse vividly.
        double shaped = Math.Pow(clampedPeak, 0.72);
        double tauMs = shaped > currentEnvelope ? 35.0 : 210.0;
        double alpha = 1.0 - Math.Exp(-Math.Clamp(dtMs, 5.0, 250.0) / tauMs);
        double nextEnvelope = Math.Clamp(currentEnvelope + (shaped - currentEnvelope) * alpha, 0.0, 1.0);
        return floor + (1.0 - floor) * nextEnvelope;
    }

    private bool TryInitializeLocked()
    {
        long now = Environment.TickCount64;
        if (now < _nextInitAttemptMs)
            return false;
        _nextInitAttemptMs = _nextDeviceCheckMs = now + DeviceCheckIntervalMs;

        ReleaseComObjectsLocked();
        object? rawEnumerator = null;
        object? meterObj = null;
        try
        {
            var enumType = Type.GetTypeFromCLSID(CoreAudioInterop.ClsidMMDeviceEnumerator);
            if (enumType == null) return false;
            rawEnumerator = Activator.CreateInstance(enumType);
            if (rawEnumerator is not CoreAudioInterop.IMMDeviceEnumerator enumerator)
            {
                CoreAudioInterop.SafeReleaseComObject(rawEnumerator);
                return false;
            }
            _enumerator = enumerator;
            rawEnumerator = null;

            if (_enumerator.GetDefaultAudioEndpoint(CoreAudioInterop.ERender, CoreAudioInterop.EConsole, out _device) != 0 || _device == null)
            {
                ReleaseComObjectsLocked();
                return false;
            }

            Guid iid = CoreAudioInterop.IidIAudioMeterInformation;
            int hr = _device.Activate(ref iid, CoreAudioInterop.CLSCTX_ALL, IntPtr.Zero, out meterObj);
            if (hr != 0 || meterObj is not CoreAudioInterop.IAudioMeterInformation meter)
            {
                CoreAudioInterop.SafeReleaseComObject(meterObj);
                ReleaseComObjectsLocked();
                return false;
            }

            _deviceId = _device.GetId(out string id) == 0 ? id : null;
            _meter = meter;
            meterObj = null;
            return true;
        }
        catch
        {
            CoreAudioInterop.SafeReleaseComObject(meterObj);
            CoreAudioInterop.SafeReleaseComObject(rawEnumerator);
            ReleaseComObjectsLocked();
            return false;
        }
    }

    private bool DefaultOutputChangedLocked()
    {
        long now = Environment.TickCount64;
        if (_enumerator == null || _deviceId == null || now < _nextDeviceCheckMs)
            return false;
        _nextDeviceCheckMs = now + DeviceCheckIntervalMs;

        CoreAudioInterop.IMMDevice? current = null;
        try
        {
            return _enumerator.GetDefaultAudioEndpoint(CoreAudioInterop.ERender, CoreAudioInterop.EConsole, out current) == 0
                && current != null
                && current.GetId(out string id) == 0
                && !string.Equals(id, _deviceId, StringComparison.OrdinalIgnoreCase);
        }
        finally { CoreAudioInterop.SafeReleaseComObject(current); }
    }

    private void ReleaseComObjectsLocked()
    {
        _deviceId = null;
        CoreAudioInterop.SafeReleaseComObject(_meter);
        _meter = null;
        CoreAudioInterop.SafeReleaseComObject(_device);
        _device = null;
        CoreAudioInterop.SafeReleaseComObject(_enumerator);
        _enumerator = null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseComObjectsLocked();
        }
    }
}
