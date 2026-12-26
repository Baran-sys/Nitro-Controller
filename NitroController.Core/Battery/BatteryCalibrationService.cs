using System;
using System.Runtime.InteropServices;

namespace NitroController.Battery;

/// <summary>
/// Manages Windows power requests via handle-scoped PowerCreateRequest / PowerSetRequest /
/// PowerClearRequest APIs (thread-independent, unlike SetThreadExecutionState).
/// - User Keep Awake holds both SystemRequired and DisplayRequired.
/// - Battery Calibration holds ONLY SystemRequired so the display can turn off during a 3-6h cycle.
/// </summary>
public static class KeepAwakeController
{
    private const uint POWER_REQUEST_CONTEXT_VERSION = 0;
    private const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x00000001;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private enum PowerRequestType
    {
        PowerRequestDisplayRequired = 0,
        PowerRequestSystemRequired = 1,
        PowerRequestAwayModeRequired = 2,
        PowerRequestExecutionRequired = 3
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct REASON_CONTEXT
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string SimpleReasonString;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT context);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerSetRequest(IntPtr powerRequest, PowerRequestType requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerClearRequest(IntPtr powerRequest, PowerRequestType requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static readonly object Gate = new();
    private static IntPtr _requestHandle = IntPtr.Zero;
    private static bool _systemHeld;
    private static bool _displayHeld;
    private static bool _userKeepAwake;
    private static bool _calibrationWakeLock;

    public static bool IsActive
    {
        get { lock (Gate) return _userKeepAwake || _calibrationWakeLock; }
    }

    public static bool SetUserKeepAwake(bool enabled)
    {
        lock (Gate)
        {
            _userKeepAwake = enabled;
            return ApplyLocked();
        }
    }

    public static bool SetCalibrationWakeLock(bool enabled)
    {
        lock (Gate)
        {
            _calibrationWakeLock = enabled;
            return ApplyLocked();
        }
    }

    public static void ReleaseAll()
    {
        lock (Gate)
        {
            _userKeepAwake = false;
            _calibrationWakeLock = false;
            ApplyLocked();
            CloseHandleLocked();
        }
    }

    private static bool EnsureHandleLocked()
    {
        if (_requestHandle != IntPtr.Zero && _requestHandle != INVALID_HANDLE_VALUE)
            return true;

        var ctx = new REASON_CONTEXT
        {
            Version = POWER_REQUEST_CONTEXT_VERSION,
            Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
            SimpleReasonString = "Nitro-Controller Keep Awake / Battery Calibration"
        };
        IntPtr handle = PowerCreateRequest(ref ctx);
        if (handle == IntPtr.Zero || handle == INVALID_HANDLE_VALUE)
            return false;

        _requestHandle = handle;
        return true;
    }

    private static void CloseHandleLocked()
    {
        if (_requestHandle != IntPtr.Zero && _requestHandle != INVALID_HANDLE_VALUE)
        {
            try { CloseHandle(_requestHandle); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _requestHandle = IntPtr.Zero;
            _systemHeld = false;
            _displayHeld = false;
        }
    }

    private static bool ApplyLocked()
    {
        try
        {
            bool wantSystem = _userKeepAwake || _calibrationWakeLock;
            bool wantDisplay = _userKeepAwake; // Calibration keeps system awake without forcing display on.

            if (!wantSystem && !wantDisplay)
            {
                if (_requestHandle != IntPtr.Zero && _requestHandle != INVALID_HANDLE_VALUE)
                {
                    if (_displayHeld)
                    {
                        PowerClearRequest(_requestHandle, PowerRequestType.PowerRequestDisplayRequired);
                        _displayHeld = false;
                    }
                    if (_systemHeld)
                    {
                        PowerClearRequest(_requestHandle, PowerRequestType.PowerRequestSystemRequired);
                        _systemHeld = false;
                    }
                }
                return true;
            }

            if (!EnsureHandleLocked())
                return false;

            bool ok = true;
            if (wantSystem && !_systemHeld)
            {
                if (PowerSetRequest(_requestHandle, PowerRequestType.PowerRequestSystemRequired))
                    _systemHeld = true;
                else
                    ok = false;
            }
            else if (!wantSystem && _systemHeld)
            {
                PowerClearRequest(_requestHandle, PowerRequestType.PowerRequestSystemRequired);
                _systemHeld = false;
            }

            if (wantDisplay && !_displayHeld)
            {
                if (PowerSetRequest(_requestHandle, PowerRequestType.PowerRequestDisplayRequired))
                    _displayHeld = true;
                else
                    ok = false;
            }
            else if (!wantDisplay && _displayHeld)
            {
                PowerClearRequest(_requestHandle, PowerRequestType.PowerRequestDisplayRequired);
                _displayHeld = false;
            }

            return ok;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Exponential Moving Average (EMA) ETA estimator for battery charge/discharge calibration phases.
/// </summary>
public sealed class BatteryCalibrationEtaEstimator
{
    private readonly double _alpha;
    private double? _smoothedRatePercentPerMinute;
    private double? _lastPercent;
    private DateTimeOffset? _lastSampleTime;

    public BatteryCalibrationEtaEstimator(double alpha = 0.25)
    {
        _alpha = Math.Clamp(alpha, 0.05, 0.9);
    }

    public TimeSpan? Update(double currentPercent, double targetPercent, DateTimeOffset now)
    {
        double remaining = Math.Abs(targetPercent - currentPercent);
        if (remaining < 0.5)
            return TimeSpan.Zero;

        if (_lastPercent.HasValue && _lastSampleTime.HasValue)
        {
            double dtMinutes = (now - _lastSampleTime.Value).TotalMinutes;
            if (dtMinutes >= 0.25)
            {
                double delta = Math.Abs(currentPercent - _lastPercent.Value);
                if (delta > 0.01)
                {
                    double instRate = delta / dtMinutes;
                    _smoothedRatePercentPerMinute = _smoothedRatePercentPerMinute.HasValue
                        ? _alpha * instRate + (1.0 - _alpha) * _smoothedRatePercentPerMinute.Value
                        : instRate;
                    _lastPercent = currentPercent;
                    _lastSampleTime = now;
                }
            }
        }
        else
        {
            _lastPercent = currentPercent;
            _lastSampleTime = now;
        }

        if (_smoothedRatePercentPerMinute is not double rate || rate <= 0.01)
            return null;

        double etaMinutes = Math.Clamp(remaining / rate, 0.0, 24.0 * 60.0);
        return TimeSpan.FromMinutes(etaMinutes);
    }

    public void Reset()
    {
        _smoothedRatePercentPerMinute = null;
        _lastPercent = null;
        _lastSampleTime = null;
    }
}
