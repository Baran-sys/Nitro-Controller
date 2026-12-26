using System;

namespace NitroController.Mode;

/// <summary>
/// Shared temperature spike filter combining a 3-sample median guard with dt-normalized EMA smoothing.
/// Rejects single-tick idle spikes while bypassing EMA lag immediately on real sustained load jumps
/// (or warm-state sudden jumps >= +8°C), leaving fan ramp smoothness to <see cref="FanCurveFollower.StepTransitionRpm"/>.
/// </summary>
public sealed class TempSpikeFilter
{
    public const int DefaultBypassTempC = 78;
    public const int DefaultBypassDeltaC = 8;
    public const int DefaultWarmInstantBaseTempC = 75;
    public const double DefaultTauSeconds = 1.35;

    private int _h0, _h1, _h2, _histCount;
    private int _prevRaw;
    private bool _hasPrevRaw;
    private double _filtered = double.NaN;
    private int _lastMedian;
    private bool _lastBypassed;

    public double FilteredTemp => _filtered;
    public int LastMedianTemp => _lastMedian;
    public int LastRawTemp => _prevRaw;
    public bool HasSample => _hasPrevRaw;
    public bool LastBypassed => _lastBypassed;

    public void Reset()
    {
        _h0 = _h1 = _h2 = _histCount = 0;
        _prevRaw = 0;
        _hasPrevRaw = false;
        _filtered = double.NaN;
        _lastMedian = 0;
        _lastBypassed = false;
    }

    public void ClampDownTo(double tempC)
    {
        if (!double.IsNaN(_filtered))
            _filtered = Math.Min(_filtered, tempC);
    }

    public void ClampUpTo(double tempC)
    {
        if (double.IsNaN(_filtered))
            _filtered = tempC;
        else
            _filtered = Math.Max(_filtered, tempC);
    }

    public void ClearInactiveSensor()
    {
        _histCount = 0;
        _prevRaw = 0;
        _hasPrevRaw = false;
        _filtered = 0.0;
        _lastMedian = 0;
        _lastBypassed = false;
    }

    /// <summary>
    /// Processes one temperature sample and updates <see cref="FilteredTemp"/> and <see cref="LastMedianTemp"/>.
    /// Returns the effective temperature for threshold/curve evaluation.
    /// </summary>
    public int Step(
        int rawTemp,
        double dtSec,
        bool useSpikeFilter,
        int hardOverrideTempC,
        int criticalTempC,
        double tauTempSec = DefaultTauSeconds,
        int bypassTempC = DefaultBypassTempC,
        int bypassDeltaC = DefaultBypassDeltaC,
        bool allowInstantJumpBypass = false,
        bool fanIsStopped = false)
    {
        bool hadPrev = _hasPrevRaw;
        int prevRaw = _prevRaw;
        int median = useSpikeFilter
            ? FanCurveFollower.PushMedian3(rawTemp, ref _h0, ref _h1, ref _h2, ref _histCount)
            : rawTemp;

        _prevRaw = rawTemp;
        _hasPrevRaw = true;
        _lastMedian = median;
        _lastBypassed = false;

        if (!hadPrev || double.IsNaN(_filtered) || _filtered <= 0.0)
        {
            _filtered = rawTemp;
            return rawTemp;
        }

        int rawDelta = rawTemp - prevRaw;
        double medianJumpOverFiltered = median - _filtered;
        double rawJumpOverFiltered = rawTemp - _filtered;

        bool isCritical = rawTemp >= criticalTempC;
        bool isConfirmedHardOverride = (useSpikeFilter ? median : rawTemp) >= hardOverrideTempC;
        bool confirmedRise = useSpikeFilter ? median > _filtered + 0.5 : rawTemp > _filtered + 0.5;
        bool isSustainedLoadJump = confirmedRise && (useSpikeFilter
            ? (median >= bypassTempC || (median >= DefaultWarmInstantBaseTempC && medianJumpOverFiltered >= bypassDeltaC))
            : (rawTemp >= bypassTempC || (rawTemp >= DefaultWarmInstantBaseTempC && rawJumpOverFiltered >= bypassDeltaC)));
        bool isWarmInstantJump = allowInstantJumpBypass
            && prevRaw >= DefaultWarmInstantBaseTempC
            && rawTemp >= bypassTempC
            && rawDelta >= bypassDeltaC;
        // When a fan is physically stopped at 0 RPM and load suddenly surges from cool idle
        // (e.g. 56°C -> 85°C in a single 1-3s poll), never hold the fan at 0 RPM waiting for
        // a 2nd/3rd median sample (while keeping spinning EC-Auto fans spike-immune).
        bool isZeroRpmSurge = fanIsStopped
            && rawTemp >= 82
            && rawDelta >= 15;

        if (isCritical || isConfirmedHardOverride)
        {
            _filtered = Math.Max(_filtered, rawTemp);
            _lastBypassed = true;
            return rawTemp;
        }

        if (isSustainedLoadJump || isWarmInstantJump || isZeroRpmSurge)
        {
            // Real load confirmed (or 0-RPM warm/cold sudden surge): bypass EMA drag and Math.Min clamp.
            _filtered = Math.Max(_filtered, rawTemp);
            _lastBypassed = true;
            return rawTemp;
        }

        int filterInput = useSpikeFilter ? Math.Min(rawTemp, median) : rawTemp;
        if (dtSec > 0.0)
        {
            double effectiveTau = Math.Clamp(tauTempSec, 0.2, DefaultTauSeconds);
            double alpha = 1.0 - Math.Exp(-dtSec / effectiveTau);
            _filtered += alpha * (filterInput - _filtered);
            if (Math.Abs(filterInput - _filtered) <= 0.1)
                _filtered = filterInput;
        }

        return useSpikeFilter ? median : rawTemp;
    }
}
