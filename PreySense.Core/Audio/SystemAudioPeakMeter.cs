using System;
using System.Runtime.InteropServices;

namespace PreySense.Audio;

/// <summary>
/// Ultra-lightweight Windows Core Audio peak meter using IAudioMeterInformation.
/// Reads the current system render peak level [0.0, 1.0] with near-zero CPU cost,
/// no loopback audio thread, and automatic recovery if the default audio endpoint changes.
/// </summary>
public sealed class SystemAudioPeakMeter : IDisposable
{
    private const uint CLSCTX_ALL = 23;
    private const int ERender = 0;
    private const int EConsole = 0;

    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float pfPeak);
    }

    private readonly object _lock = new();
    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioMeterInformation? _meter;
    private DateTime _lastInitAttemptUtc = DateTime.MinValue;
    private bool _disposed;

    /// <summary>
    /// Reads the current render peak level clamped to [0.0, 1.0]. Returns 0 when silent or unavailable.
    /// </summary>
    public float ReadPeakLevel()
    {
        lock (_lock)
        {
            if (_disposed) return 0f;
            if (_meter == null && !TryInitializeLocked())
                return 0f;

            try
            {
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
        if ((DateTime.UtcNow - _lastInitAttemptUtc).TotalSeconds < 2.0)
            return false;
        _lastInitAttemptUtc = DateTime.UtcNow;

        ReleaseComObjectsLocked();
        try
        {
            var enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
            if (enumType == null) return false;
            _enumerator = Activator.CreateInstance(enumType) as IMMDeviceEnumerator;
            if (_enumerator == null) return false;

            if (_enumerator.GetDefaultAudioEndpoint(ERender, EConsole, out _device) != 0 || _device == null)
            {
                ReleaseComObjectsLocked();
                return false;
            }

            Guid iid = IidIAudioMeterInformation;
            if (_device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object meterObj) != 0 || meterObj is not IAudioMeterInformation meter)
            {
                ReleaseComObjectsLocked();
                return false;
            }

            _meter = meter;
            return true;
        }
        catch
        {
            ReleaseComObjectsLocked();
            return false;
        }
    }

    private void ReleaseComObjectsLocked()
    {
        if (_meter != null) { try { Marshal.FinalReleaseComObject(_meter); } catch { } _meter = null; }
        if (_device != null) { try { Marshal.FinalReleaseComObject(_device); } catch { } _device = null; }
        if (_enumerator != null) { try { Marshal.FinalReleaseComObject(_enumerator); } catch { } _enumerator = null; }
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
