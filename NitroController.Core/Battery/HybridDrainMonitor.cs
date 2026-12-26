using System;
using System.Globalization;

namespace NitroController.Battery;

/// <summary>
/// Tracks sustained battery discharge while AC power is connected ("hybrid power drain",
/// typically caused by an under-wattage adapter under heavy CPU+GPU load).
/// Fires once per cooldown window after discharge persists for at least <see cref="SustainThreshold"/>.
/// </summary>
public sealed class HybridDrainMonitor
{
    public TimeSpan SustainThreshold { get; }
    public TimeSpan AlertCooldown { get; }

    private DateTimeOffset? _drainStartedAt;
    private DateTimeOffset? _lastAlertAt;
    private double _peakDrainWatts;

    public bool IsActivelyDrainingOnAc => _drainStartedAt.HasValue;

    public HybridDrainMonitor(TimeSpan? sustainThreshold = null, TimeSpan? alertCooldown = null)
    {
        SustainThreshold = sustainThreshold ?? TimeSpan.FromSeconds(10);
        AlertCooldown = alertCooldown ?? TimeSpan.FromMinutes(5);
    }

    /// <summary>
    /// Updates the monitor with a new battery power reading.
    /// Returns a non-null warning message if sustained AC drain crossed the threshold and cooldown allows alerting.
    /// </summary>
    public string? Update(BatteryPowerReading reading, DateTimeOffset now)
    {
        bool isDrainingOnAc = reading.HasBattery
            && reading.IsAcConnected
            && reading.State == BatteryPowerState.DischargingOnAc
            && reading.PowerWatts is double w && w < -0.5;

        if (!isDrainingOnAc)
        {
            _drainStartedAt = null;
            _peakDrainWatts = 0;
            return null;
        }

        double drainWatts = Math.Abs(reading.PowerWatts!.Value);
        if (drainWatts > _peakDrainWatts)
            _peakDrainWatts = drainWatts;

        if (_drainStartedAt is null)
        {
            _drainStartedAt = now;
            return null;
        }

        if (now - _drainStartedAt.Value < SustainThreshold)
            return null;

        if (_lastAlertAt.HasValue && now - _lastAlertAt.Value < AlertCooldown)
            return null;

        _lastAlertAt = now;
        string pctText = reading.BatteryPercent.HasValue
            ? $"{reading.BatteryPercent.Value.ToString("0", CultureInfo.InvariantCulture)}%"
            : "current";
        string wattsText = _peakDrainWatts.ToString("0.0", CultureInfo.InvariantCulture);
        return $"Hybrid power drain detected on AC (-{wattsText} W, battery at {pctText}). Consider lowering CPU PL1 or GPU wattage limit.";
    }

    public void Reset()
    {
        _drainStartedAt = null;
        _lastAlertAt = null;
        _peakDrainWatts = 0;
    }
}
