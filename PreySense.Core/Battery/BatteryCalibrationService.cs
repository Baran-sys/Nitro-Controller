using System;
using System.Runtime.InteropServices;

namespace PreySense.Battery;

/// <summary>
/// Manages Windows execution state to keep the system and/or display awake
/// (used by both the Keep Awake toggle and Battery Calibration).
/// </summary>
public static class KeepAwakeController
{
    [Flags]
    private enum ExecutionState : uint
    {
        ES_SYSTEM_REQUIRED = 0x00000001,
        ES_DISPLAY_REQUIRED = 0x00000002,
        ES_CONTINUOUS = 0x80000000
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

    private static readonly object Gate = new();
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
        }
    }

    private static bool ApplyLocked()
    {
        try
        {
            var flags = (_userKeepAwake || _calibrationWakeLock)
                ? ExecutionState.ES_CONTINUOUS | ExecutionState.ES_SYSTEM_REQUIRED | ExecutionState.ES_DISPLAY_REQUIRED
                : ExecutionState.ES_CONTINUOUS;
            return SetThreadExecutionState(flags) != 0;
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
