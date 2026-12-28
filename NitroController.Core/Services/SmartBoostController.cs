using System;
using NitroController.Mode;

namespace NitroController.Core.Services;

/// <summary>
/// Predictive multi-tier CPU thermal protection controller for Intel and AMD processors.
/// Combines thermal rise-rate lookahead (dT/dt) with staggered Windows PERFBOOSTMODE stepping
/// (Base -> Efficient Aggressive -> Efficient Enabled -> Disabled), one tier at a time in both directions, so the
/// mildest step that is enough is the one that stays. The processor protects itself from overheating without this.
/// </summary>
public sealed class SmartBoostController
{
    private readonly object _gate = new();
    private readonly Func<long> _clockMs;

    private int _currentTier;
    private int _recoveryCount;
    private int _deepCoolCount;
    private int _recoveryHoldFactor = 1;
    private long? _lastRecoveryMs;
    private long? _escalationPendingSinceMs;
    private int? _lastAppliedMode;
    private bool _hasPrevSample;
    private int _prevTemp;
    private long _prevTimestampMs;
    private double _tempSlopePerSec;
    private int? _activeCpuLimitC;
    private int _hist0, _hist1, _hist2, _histCount;

    public int? ActiveCpuThrottleLimitCelsius
    {
        get { lock (_gate) return _activeCpuLimitC; }
    }

    public bool IsEnabled { get; set; } = true;
    public int BasePerfBoostMode { get; set; } = 2; // 2=Aggressive default

    public int PredictiveArmCelsius { get; set; } = 78;
    public double LookaheadSeconds { get; set; } = 2.0;

    public int SoftThrottleCelsius { get; set; } = 84;
    public int ModerateThrottleCelsius { get; set; } = 88;
    public int EmergencyThrottleCelsius { get; set; } = 93;
    public int EmergencyPredictiveCelsius { get; set; } = 95;

    public int SoftRecoveryCelsius { get; set; } = 76;
    public int ModerateRecoveryCelsius { get; set; } = 81;
    public int EmergencyRecoveryCelsius { get; set; } = 85;

    public int SoftRecoverySamples { get; set; } = 5;
    public int ModerateRecoverySamples { get; set; } = 4;
    public int EmergencyRecoverySamples { get; set; } = 3;

    /// <summary>
    /// Minimum continuous duration (seconds) temperature must remain above a tier threshold before each step,
    /// preventing brief 1-2s CPU spikes from tripping thermal mitigation or high-RPM fan floors.
    /// There is no shortcut for very high readings: single cores touch the limit in normal use.
    /// </summary>
    public double EscalationSustainSeconds { get; set; } = 5.0;

    /// <summary>
    /// Heating up again this soon after a step back means the step back caused it. Each such round doubles the
    /// time the next one takes, so boost does not swing on and off (and frame rates with it) under a steady load.
    /// </summary>
    public double OscillationWindowSeconds { get; set; } = 60.0;
    public int MaxRecoveryHoldFactor { get; set; } = 8;

    public int CurrentTier
    {
        get { lock (_gate) { return _currentTier; } }
    }

    public bool IsThrottlingMitigated
    {
        get { lock (_gate) { return _currentTier > 0 || (_lastAppliedMode.HasValue && _lastAppliedMode.Value != BasePerfBoostMode); } }
    }

    public int CurrentAppliedBoostMode
    {
        get { lock (_gate) { return _lastAppliedMode ?? BasePerfBoostMode; } }
    }

    public Action<int> BoostApplier { get; set; }

    public SmartBoostController(Action<int>? boostApplier = null, Func<long>? clockMsProvider = null)
    {
        BoostApplier = boostApplier ?? (mode => PowerLimitController.SetCpuBoost(mode));
        _clockMs = clockMsProvider ?? (() => Environment.TickCount64);
    }

    /// <summary>Updates the user's configured base PERFBOOSTMODE and clears active mitigation state.</summary>
    public void SetBaseMode(int boostMode)
    {
        lock (_gate)
        {
            BasePerfBoostMode = Math.Clamp(boostMode, 0, 6);
            _currentTier = 0;
            _recoveryCount = 0;
            _deepCoolCount = 0;
            _escalationPendingSinceMs = null;
            _recoveryHoldFactor = 1;
            _lastRecoveryMs = null;
            _lastAppliedMode = BasePerfBoostMode;
            _hasPrevSample = false;
            _tempSlopePerSec = 0;
            _histCount = 0;
        }
    }

    public void ProcessTelemetry(int? cpuTemp, long? timestampMs = null, int? cpuThrottleLimitC = null)
    {
        int? modeToApply = null;
        string? logMessage = null;
        long nowMs = timestampMs ?? _clockMs();

        lock (_gate)
        {
            _activeCpuLimitC = cpuThrottleLimitC is >= 65 and <= 115 ? cpuThrottleLimitC : null;
            if (!IsEnabled || BasePerfBoostMode <= 0)
            {
                int restore = Math.Clamp(BasePerfBoostMode, 0, 6);
                bool wasMitigated = _currentTier > 0 || (_lastAppliedMode.HasValue && _lastAppliedMode.Value != restore);
                if (wasMitigated)
                {
                    _currentTier = 0;
                    _recoveryCount = 0;
                    _deepCoolCount = 0;
                    _escalationPendingSinceMs = null;
                    _recoveryHoldFactor = 1;
                    _lastRecoveryMs = null;
                    _hasPrevSample = false;
                    _tempSlopePerSec = 0;
                    _histCount = 0;
                    if (_lastAppliedMode != restore)
                    {
                        _lastAppliedMode = restore;
                        modeToApply = restore;
                        logMessage = $"[SmartBoost] Restored base boost mode {restore}.";
                    }
                }
            }
            else if (cpuTemp is int rawTemp && rawTemp > 0)
            {
                int temp = FanCurveFollower.PushMedian3(rawTemp, ref _hist0, ref _hist1, ref _hist2, ref _histCount);

                UpdateThermalTrend(temp, nowMs);

                int armTemp = _activeCpuLimitC is int lim
                    ? Math.Clamp(lim - 12, 70, 88)
                    : PredictiveArmCelsius;
                double lookahead = temp >= armTemp
                    ? Math.Clamp(_tempSlopePerSec, 0.0, 15.0) * LookaheadSeconds
                    : 0.0;
                double effectiveTemp = temp + lookahead;

                int desiredTier = ComputeDesiredTier(temp, effectiveTemp, _activeCpuLimitC);
                if (desiredTier > _currentTier)
                {
                    _recoveryCount = 0;
                    _deepCoolCount = 0;
                    bool sustained = EscalationSustainSeconds <= 0;
                    if (!sustained)
                    {
                        _escalationPendingSinceMs ??= nowMs;
                        sustained = (nowMs - _escalationPendingSinceMs.Value) >= EscalationSustainSeconds * 1000.0;
                    }

                    if (sustained)
                    {
                        int previousTier = _currentTier;
                        _currentTier++;
                        _recoveryHoldFactor = _lastRecoveryMs is long recovered && nowMs - recovered <= OscillationWindowSeconds * 1000.0
                            ? Math.Min(_recoveryHoldFactor * 2, Math.Max(1, MaxRecoveryHoldFactor))
                            : previousTier == 0 ? 1 : _recoveryHoldFactor;
                        _lastRecoveryMs = null;
                        _escalationPendingSinceMs = null;
                        int targetMode = ResolveTierBoostMode(_currentTier, BasePerfBoostMode);
                        if (targetMode != (_lastAppliedMode ?? BasePerfBoostMode))
                        {
                            _lastAppliedMode = targetMode;
                            modeToApply = targetMode;
                            logMessage = $"[SmartBoost] Escalated Tier {previousTier}->{_currentTier} (mode={targetMode}, T={temp}C, Teff={effectiveTemp:F1}C, dT/dt={_tempSlopePerSec:F1}C/s).";
                        }
                    }
                }
                else if (_currentTier > 0 && desiredTier < _currentTier)
                {
                    _escalationPendingSinceMs = null;
                    var (softRecoveryTemp, _) = RecoveryPolicyForTier(1, _activeCpuLimitC);
                    int deepCoolTemp = softRecoveryTemp - 8;
                    if (temp <= deepCoolTemp)
                    {
                        _deepCoolCount++;
                        if (_deepCoolCount >= 2)
                        {
                            int previousTier = _currentTier;
                            _currentTier = 0;
                            _recoveryCount = 0;
                            _deepCoolCount = 0;
                            _recoveryHoldFactor = 1; // This cool, the load itself is gone.
                            _lastRecoveryMs = null;
                            int targetMode = ResolveTierBoostMode(0, BasePerfBoostMode);
                            if (targetMode != (_lastAppliedMode ?? BasePerfBoostMode))
                            {
                                _lastAppliedMode = targetMode;
                                modeToApply = targetMode;
                                logMessage = $"[SmartBoost] Fast-recovered Tier {previousTier}->0 (mode={targetMode}, T={temp}C).";
                            }
                        }
                    }
                    else
                    {
                        _deepCoolCount = 0;
                        var (recoveryTemp, requiredSamples) = RecoveryPolicyForTier(_currentTier, _activeCpuLimitC);
                        // Only require flat/falling slope near the recovery boundary; well below it, ignore 1-2C sensor jitter.
                        bool slopeOk = temp <= recoveryTemp - 5 || _tempSlopePerSec <= 0.5;
                        if (temp <= recoveryTemp && slopeOk)
                        {
                            _recoveryCount++;
                            if (_recoveryCount >= requiredSamples * _recoveryHoldFactor)
                            {
                                int previousTier = _currentTier;
                                _currentTier--;
                                _recoveryCount = 0;
                                _lastRecoveryMs = nowMs;
                                int targetMode = ResolveTierBoostMode(_currentTier, BasePerfBoostMode);
                                if (targetMode != (_lastAppliedMode ?? BasePerfBoostMode))
                                {
                                    _lastAppliedMode = targetMode;
                                    modeToApply = targetMode;
                                    logMessage = $"[SmartBoost] Recovered Tier {previousTier}->{_currentTier} (mode={targetMode}, T={temp}C).";
                                }
                            }
                        }
                        else
                        {
                            _recoveryCount = 0;
                        }
                    }
                }
                else
                {
                    // Inside hysteresis hold band for the current tier.
                    _escalationPendingSinceMs = null;
                    _recoveryCount = 0;
                    _deepCoolCount = 0;
                }
            }
        }

        if (modeToApply.HasValue)
        {
            try { BoostApplier(modeToApply.Value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            if (logMessage != null) AppLogger.Log(logMessage);
        }
    }

    public void Reset(bool forceRestore = false)
    {
        int? modeToApply = null;
        lock (_gate)
        {
            int restore = Math.Clamp(BasePerfBoostMode, 0, 6);
            bool needsRestore = forceRestore
                || _currentTier > 0
                || (_lastAppliedMode.HasValue && _lastAppliedMode.Value != restore);
            _currentTier = 0;
            if (needsRestore)
            {
                _lastAppliedMode = restore;
                modeToApply = restore;
            }
            _recoveryCount = 0;
            _deepCoolCount = 0;
            _escalationPendingSinceMs = null;
            _recoveryHoldFactor = 1;
            _lastRecoveryMs = null;
            _hasPrevSample = false;
            _tempSlopePerSec = 0;
            _histCount = 0;
        }

        if (modeToApply.HasValue)
        {
            try { BoostApplier(modeToApply.Value); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }

    private void UpdateThermalTrend(int temp, long nowMs)
    {
        if (_hasPrevSample)
        {
            double dtSec = (nowMs - _prevTimestampMs) / 1000.0;
            if (dtSec is >= 0.2 and <= 5.0)
            {
                double rawSlope = (temp - _prevTemp) / dtSec;
                _tempSlopePerSec += 0.5 * (rawSlope - _tempSlopePerSec);
            }
            else if (dtSec > 5.0)
            {
                _tempSlopePerSec = 0;
            }
        }
        _prevTemp = temp;
        _prevTimestampMs = nowMs;
        _hasPrevSample = true;
    }

    private static (int Soft, int Moderate, int Emergency, int EmergencyPredictive) ResolveDynamicThresholds(int limit)
    {
        // When an external tool (e.g., ThrottleStop) lowers PROCHOT below 90C, keep a tighter band
        // so SmartBoost does not prematurely throttle at 73C on an 80C PROCHOT cap.
        if (limit < 90)
        {
            int softLow = Math.Clamp(limit - 4, 60, 105);
            int moderateLow = Math.Clamp(limit - 2, softLow + 1, 108);
            int emergencyLow = Math.Clamp(limit, moderateLow + 1, 110);
            int emergencyPredLow = Math.Clamp(limit + 2, emergencyLow + 1, 112);
            return (softLow, moderateLow, emergencyLow, emergencyPredLow);
        }

        int soft = Math.Clamp(limit - 7, 60, 105);
        int moderate = Math.Clamp(limit - 4, soft + 1, 108);
        int emergency = Math.Clamp(limit - 2, moderate + 1, 110);
        int emergencyPredictive = Math.Clamp(limit, emergency + 1, 112);
        return (soft, moderate, emergency, emergencyPredictive);
    }

    private int ComputeDesiredTier(int temp, double effectiveTemp, int? cpuLimitC)
    {
        if (cpuLimitC is int limit)
        {
            var (soft, moderate, emergency, emergencyPredictive) = ResolveDynamicThresholds(limit);

            if (temp >= emergency || effectiveTemp >= emergencyPredictive)
                return 3;
            if (effectiveTemp >= moderate)
                return 2;
            if (effectiveTemp >= soft)
                return 1;
            return 0;
        }

        if (temp >= EmergencyThrottleCelsius || effectiveTemp >= EmergencyPredictiveCelsius)
            return 3;
        if (effectiveTemp >= ModerateThrottleCelsius)
            return 2;
        if (effectiveTemp >= SoftThrottleCelsius)
            return 1;
        return 0;
    }

    private (int RecoveryTemp, int RequiredSamples) RecoveryPolicyForTier(int tier, int? cpuLimitC)
    {
        if (cpuLimitC is int limit)
        {
            var (soft, moderate, emergency, _) = ResolveDynamicThresholds(limit);
            return tier switch
            {
                3 => (emergency - 8, Math.Max(1, EmergencyRecoverySamples)),
                2 => (moderate - 7, Math.Max(1, ModerateRecoverySamples)),
                _ => (soft - 8, Math.Max(1, SoftRecoverySamples))
            };
        }

        return tier switch
        {
            3 => (EmergencyRecoveryCelsius, Math.Max(1, EmergencyRecoverySamples)),
            2 => (ModerateRecoveryCelsius, Math.Max(1, ModerateRecoverySamples)),
            _ => (SoftRecoveryCelsius, Math.Max(1, SoftRecoverySamples))
        };
    }

    /// <summary>
    /// Maps a mitigation tier onto Windows PERFBOOSTMODE while never exceeding the configured base mode's aggressiveness.
    /// Rank order: 0 (Disabled) &lt; 3 (Efficient Enabled) &lt; 1 (Enabled) &lt; 4 (Efficient Aggressive) &lt; 2 (Aggressive) &lt; 6 &lt; 5.
    /// </summary>
    public static int ResolveTierBoostMode(int tier, int baseMode)
    {
        baseMode = Math.Clamp(baseMode, 0, 6);
        if (baseMode == 0 || tier >= 3)
            return 0;
        if (tier <= 0)
            return baseMode;

        int desired = tier switch
        {
            1 => 4, // Efficient Aggressive
            2 => 3, // Efficient Enabled
            _ => 0
        };

        int baseRank = AggressivenessRank(baseMode);
        if (AggressivenessRank(desired) < baseRank)
            return desired;

        // When baseMode itself is already less aggressive (e.g., 1=Enabled or 3=Efficient Enabled), step one rank lower.
        return baseMode switch
        {
            1 => 3,
            3 => 0,
            _ => desired
        };
    }

    private static int AggressivenessRank(int perfBoostMode) => perfBoostMode switch
    {
        0 => 0,
        3 => 1,
        1 => 2,
        4 => 3,
        2 => 4,
        6 => 5,
        5 => 6,
        _ => 2
    };
}
