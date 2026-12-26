namespace PreySense.Mode;

/// <summary>
/// EC-style stage machine: rise on CPU or GPU trip; retreat when both sensors drop
/// below the previous stage's rise. Optional shared delay holds stage changes.
/// </summary>
public sealed class FanCurveFollower
{
    private int? _stage;
    private int? _pendingStage;
    private long _pendingSince;

    public (int CpuPercent, int GpuPercent, int Stage) Evaluate(
        int cpuTemp, int gpuTemp, FanStage[] stages, int delaySeconds = 0, long nowMs = 0)
    {
        if (stages == null || stages.Length == 0)
            return (0, 0, 0);

        int stage = Math.Clamp(_stage ?? 0, 0, stages.Length - 1);
        int desired = stage;
        while (desired < stages.Length - 1 && ShouldAdvance(cpuTemp, gpuTemp, stages[desired]))
            desired++;
        while (desired > 0 && ShouldRetreat(cpuTemp, gpuTemp, stages, desired))
            desired--;

        int delay = Math.Clamp(delaySeconds, 0, 5);
        if (delay <= 0 || desired == stage)
        {
            _pendingStage = null;
            _stage = desired;
        }
        else
        {
            if (_pendingStage != desired)
            {
                _pendingStage = desired;
                _pendingSince = nowMs;
            }
            if (nowMs - _pendingSince >= delay * 1000L)
            {
                _stage = desired;
                _pendingStage = null;
            }
        }

        int applied = Math.Clamp(_stage ?? desired, 0, stages.Length - 1);
        var current = stages[applied];
        // Curves keep separate CPU/GPU duties; both fans run at the higher of the two.
        int duty = Math.Max(current.CpuDutyPercent, current.GpuDutyPercent);
        return (duty, duty, applied);
    }

    public (int CpuPercent, int GpuPercent, int Stage) EvaluateIndependent(
        int cpuTemp, int gpuTemp, FanStage[] stages, int delaySeconds = 0, long nowMs = 0)
    {
        if (stages == null || stages.Length == 0)
            return (0, 0, 0);

        int cpuStage = EvaluateSingleSensorStage(ref _cpuStage, ref _pendingCpuStage, ref _pendingCpuSince,
            cpuTemp, stages, gpu: false, delaySeconds, nowMs);
        int gpuStage = gpuTemp > 0
            ? EvaluateSingleSensorStage(ref _gpuStage, ref _pendingGpuStage, ref _pendingGpuSince,
                gpuTemp, stages, gpu: true, delaySeconds, nowMs)
            : 0;

        int cpuDuty = stages[cpuStage].CpuDutyPercent;
        bool fixedDutyStages = stages[0].CpuRiseC >= FanStage.DisabledTripCelsius && stages[0].GpuRiseC >= FanStage.DisabledTripCelsius;
        int gpuDuty = gpuTemp > 0
            ? stages[gpuStage].GpuDutyPercent
            : fixedDutyStages
                ? Math.Max(stages[cpuStage].CpuDutyPercent, stages[cpuStage].GpuDutyPercent)
                : (cpuTemp >= 85 ? stages[cpuStage].GpuDutyPercent : stages[0].GpuDutyPercent);
        return (cpuDuty, gpuDuty, Math.Max(cpuStage, gpuStage));
    }

    private int? _cpuStage, _gpuStage;
    private int? _pendingCpuStage, _pendingGpuStage;
    private long _pendingCpuSince, _pendingGpuSince;

    private int EvaluateSingleSensorStage(
        ref int? currentStageField, ref int? pendingStageField, ref long pendingSinceField,
        int temp, FanStage[] stages, bool gpu, int delaySeconds, long nowMs)
    {
        int stage = Math.Clamp(currentStageField ?? 0, 0, stages.Length - 1);
        int desired = stage;
        while (desired < stages.Length - 1)
        {
            int rise = stages[desired].RiseCelsius(gpu);
            if (rise < FanStage.DisabledTripCelsius && temp >= rise)
                desired++;
            else
                break;
        }
        int hyst = Math.Max(0, RetreatHysteresisCelsius);
        while (desired > 0)
        {
            int prevRise = stages[desired - 1].RiseCelsius(gpu);
            if (prevRise >= FanStage.DisabledTripCelsius || temp < (prevRise - hyst))
                desired--;
            else
                break;
        }

        int delay = Math.Clamp(delaySeconds, 0, 5);
        if (delay <= 0 || desired == stage)
        {
            pendingStageField = null;
            currentStageField = desired;
        }
        else
        {
            if (pendingStageField != desired)
            {
                pendingStageField = desired;
                pendingSinceField = nowMs;
            }
            if (nowMs - pendingSinceField >= delay * 1000L)
            {
                currentStageField = desired;
                pendingStageField = null;
            }
        }

        return Math.Clamp(currentStageField ?? desired, 0, stages.Length - 1);
    }

    private static bool ShouldAdvance(int cpu, int gpu, FanStage stage)
    {
        bool cpuTrip = stage.CpuRiseC < FanStage.DisabledTripCelsius && cpu >= stage.CpuRiseC;
        bool gpuTrip = stage.GpuRiseC < FanStage.DisabledTripCelsius && gpu >= stage.GpuRiseC;
        return cpuTrip || gpuTrip;
    }

    /// <summary>
    /// Hysteresis deadband in Celsius below the previous stage's rise before retreating,
    /// preventing rapid fan speed oscillation when temperature hovers near a trip point.
    /// </summary>
    public int RetreatHysteresisCelsius { get; set; } = 3;

    /// <summary>
    /// Leave the current stage once both sensors are below the rise that entered it
    /// minus the retreat hysteresis deadband.
    /// </summary>
    private bool ShouldRetreat(int cpu, int gpu, FanStage[] stages, int stageIndex)
    {
        if (stageIndex <= 0) return false;
        var previous = stages[stageIndex - 1];
        int hyst = Math.Max(0, RetreatHysteresisCelsius);
        bool cpuClear = previous.CpuRiseC >= FanStage.DisabledTripCelsius || cpu < (previous.CpuRiseC - hyst);
        bool gpuClear = previous.GpuRiseC >= FanStage.DisabledTripCelsius || gpu < (previous.GpuRiseC - hyst);
        return cpuClear && gpuClear;
    }

    private double _smoothedCpuTemp = double.NaN;
    private double _smoothedGpuTemp = double.NaN;
    private double _currentSmoothCpuDuty = double.NaN;
    private double _currentSmoothGpuDuty = double.NaN;
    private long _lastSmoothMs;

    /// <summary>
    /// Evaluates the fan curve using continuous EMA temperature smoothing, continuous piecewise-linear
    /// curve interpolation between configured stage points, and imperceptible slew-rate limiting.
    /// Zero percent routes strictly to EC Auto minimum RPM.
    /// </summary>
    public (int CpuPercent, int GpuPercent, int Stage) EvaluateSmooth(
        int cpuTemp, int gpuTemp, FanStage[] stages, int delaySeconds = 0, long nowMs = 0)
    {
        if (stages == null || stages.Length == 0)
            return (0, 0, 0);

        bool isFirstSample = double.IsNaN(_currentSmoothCpuDuty);
        double dtSec = !isFirstSample && _lastSmoothMs > 0 && nowMs > _lastSmoothMs
            ? Math.Clamp((nowMs - _lastSmoothMs) / 1000.0, 0.25, 3.0)
            : 1.0;

        if (isFirstSample)
        {
            _smoothedCpuTemp = cpuTemp;
            _smoothedGpuTemp = gpuTemp > 0 ? gpuTemp : 0;
        }
        else
        {
            // dt-normalized exponential moving average filters brief spikes smoothly without integer quantization jumps.
            double tauTempSec = 2.8 + Math.Clamp(delaySeconds, 0, 5) * 0.8;
            double alpha = 1.0 - Math.Exp(-dtSec / tauTempSec);
            _smoothedCpuTemp += alpha * (cpuTemp - _smoothedCpuTemp);
            if (Math.Abs(cpuTemp - _smoothedCpuTemp) < 0.08)
                _smoothedCpuTemp = cpuTemp;

            if (gpuTemp > 0)
            {
                _smoothedGpuTemp = _smoothedGpuTemp <= 0
                    ? gpuTemp
                    : _smoothedGpuTemp + alpha * (gpuTemp - _smoothedGpuTemp);
                if (Math.Abs(gpuTemp - _smoothedGpuTemp) < 0.08)
                    _smoothedGpuTemp = gpuTemp;
            }
            else
            {
                _smoothedGpuTemp = 0;
            }
        }

        double targetCpuDuty, targetGpuDuty;
        int appliedStage;

        bool fixedDutyStages = stages[0].CpuRiseC >= FanStage.DisabledTripCelsius && stages[0].GpuRiseC >= FanStage.DisabledTripCelsius;
        if (fixedDutyStages)
        {
            double shared = Math.Max(stages[0].CpuDutyPercent, stages[0].GpuDutyPercent);
            targetCpuDuty = shared;
            targetGpuDuty = shared;
            appliedStage = 0;
        }
        else
        {
            targetCpuDuty = EvaluateContinuousDuty(_smoothedCpuTemp, stages, gpu: false, out int cpuStage);
            if (gpuTemp > 0)
            {
                targetGpuDuty = EvaluateContinuousDuty(_smoothedGpuTemp, stages, gpu: true, out int gpuStage);
                appliedStage = Math.Max(cpuStage, gpuStage);
            }
            else
            {
                targetGpuDuty = _smoothedCpuTemp >= 85.0 ? stages[Math.Clamp(cpuStage, 0, stages.Length - 1)].GpuDutyPercent : stages[0].GpuDutyPercent;
                appliedStage = cpuStage;
            }
        }

        _lastSmoothMs = nowMs;

        if (isFirstSample)
        {
            _currentSmoothCpuDuty = targetCpuDuty;
            _currentSmoothGpuDuty = targetGpuDuty;
            return (ToFinalDuty(targetCpuDuty), ToFinalDuty(targetGpuDuty), appliedStage);
        }

        _currentSmoothCpuDuty = StepSmoothDuty(_currentSmoothCpuDuty, targetCpuDuty, dtSec);
        _currentSmoothGpuDuty = StepSmoothDuty(_currentSmoothGpuDuty, targetGpuDuty, dtSec);

        return (ToFinalDuty(_currentSmoothCpuDuty), ToFinalDuty(_currentSmoothGpuDuty), appliedStage);
    }

    private static int ToFinalDuty(double duty) =>
        duty <= 0.5 ? 0 : Math.Clamp((int)Math.Round(duty, MidpointRounding.AwayFromZero), 1, 100);

    /// <summary>
    /// Evaluates continuous piecewise-linear target duty along active curve points, hitting each configured
    /// stage point cleanly with no step jumps or asymmetric retreat lag.
    /// </summary>
    public static double EvaluateContinuousDuty(double temp, FanStage[] stages, bool gpu, out int activeStage)
    {
        activeStage = 0;
        if (stages == null || stages.Length == 0)
            return 0.0;

        double leadIn = stages[0].DutyPercent(gpu);
        int count = 0;
        Span<(int EntryC, double Duty, int StageIndex)> points = stackalloc (int, double, int)[stages.Length];

        for (int i = 1; i < stages.Length; i++)
        {
            if (!stages[i - 1].HasActiveRise(gpu))
                break;

            int entryC = stages[i - 1].RiseCelsius(gpu);
            if (count > 0 && entryC <= points[count - 1].EntryC)
                entryC = Math.Min(FanStage.DisabledTripCelsius - 1, points[count - 1].EntryC + 1);

            points[count++] = (entryC, stages[i].DutyPercent(gpu), i);
        }

        if (count == 0 || temp < points[0].EntryC)
            return leadIn;

        if (temp >= points[count - 1].EntryC)
        {
            activeStage = points[count - 1].StageIndex;
            return points[count - 1].Duty;
        }

        for (int i = 0; i < count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            if (temp >= a.EntryC && temp <= b.EntryC)
            {
                activeStage = a.StageIndex;
                if (a.Duty <= 0.0 && b.Duty <= 0.0)
                    return 0.0;

                double span = Math.Max(1.0, b.EntryC - a.EntryC);
                double t = (temp - a.EntryC) / span;
                return a.Duty + t * (b.Duty - a.Duty);
            }
        }

        activeStage = points[count - 1].StageIndex;
        return points[count - 1].Duty;
    }

    private static double StepSmoothDuty(double currentDuty, double targetDuty, double dtSec)
    {
        const double autoEquivalentDuty = 5.0; // ~2200 RPM hardware Auto floor on 1..100% EC scale
        const double maxRampUpPerSec = 1.5;
        const double maxRampDownPerSec = 1.0;

        if (targetDuty <= 0.5)
        {
            if (currentDuty <= autoEquivalentDuty + 0.5)
                return 0.0;
            return Math.Max(autoEquivalentDuty, currentDuty - maxRampDownPerSec * dtSec);
        }

        if (currentDuty <= 0.5)
            currentDuty = Math.Min(targetDuty, autoEquivalentDuty);

        double diff = targetDuty - currentDuty;
        if (Math.Abs(diff) < 0.05)
            return targetDuty;
        if (diff > 0)
            return Math.Min(targetDuty, currentDuty + maxRampUpPerSec * dtSec);
        return Math.Max(targetDuty, currentDuty - maxRampDownPerSec * dtSec);
    }

    private sealed class ClosedLoopFanState
    {
        public double SmoothedTargetRpm = double.NaN;
        public double Integral;
        public double RefTargetRpm = double.NaN;
        public long LastTargetChangeMs;
        public bool WasEcAuto;
        public int TicksSinceAutoExit;
        public int AutoExitStreak;

        // Slope-inversion guard state
        public int PrevManualDuty;
        public int PrevMeasuredRpm = -1;
        public int PrevPrevMeasuredRpm = -1;
        public int RuntimeMinDuty;
        public bool DropWindowActive;
        public int DropRiseStreak;
        public int PreDropSafeDuty;
        public int PreDropBaselineRpm = -1;
        public long DropWindowStartMs;
        public long DropWindowEndMs;
        public bool SlopeInversionTriggered;

        // EC discrete gear plateau anti-hunt tracker
        public int PlateauHoldDir;
        public long PlateauHoldStartMs;
        public int PlateauStartDuty;
        public int PlateauStartRpm = -1;

        // Glitch-resistant tachometer & derivative-on-measurement damping state
        public double FilteredMeasuredRpm = double.NaN;
        public double PrevFilteredMeasuredRpm = double.NaN;
        public int ZeroGlitchStreak;
        public long? DescentPendingSinceMs;
        public bool RecoveringFromEmergency;

        // Uncalibrated EC Auto -> Custom kick-zone guard state
        public bool AutoExitKickWatchActive;
        public int AutoExitBaselineRpm = -1;
        public int AutoExitBaselineDuty;
        public int AutoExitKickStreak;

        public void Reset(bool resetRuntimeMin = true)
        {
            SmoothedTargetRpm = double.NaN;
            Integral = 0.0;
            RefTargetRpm = double.NaN;
            LastTargetChangeMs = 0;
            WasEcAuto = false;
            TicksSinceAutoExit = 0;
            AutoExitStreak = 0;

            PrevManualDuty = 0;
            PrevMeasuredRpm = -1;
            PrevPrevMeasuredRpm = -1;
            DropWindowActive = false;
            DropRiseStreak = 0;
            PreDropSafeDuty = 0;
            PreDropBaselineRpm = -1;
            DropWindowStartMs = 0;
            DropWindowEndMs = 0;

            PlateauHoldDir = 0;
            PlateauHoldStartMs = 0;
            PlateauStartDuty = 0;
            PlateauStartRpm = -1;

            FilteredMeasuredRpm = double.NaN;
            PrevFilteredMeasuredRpm = double.NaN;
            ZeroGlitchStreak = 0;
            DescentPendingSinceMs = null;
            RecoveringFromEmergency = false;

            AutoExitKickWatchActive = false;
            AutoExitBaselineRpm = -1;
            AutoExitBaselineDuty = 0;
            AutoExitKickStreak = 0;

            if (resetRuntimeMin)
            {
                RuntimeMinDuty = 0;
                SlopeInversionTriggered = false;
            }
        }
    }

    public const int SustainedEmergencyCpuTempC = 95;
    public const int SustainedEmergencyGpuTempC = 87;
    public const int CriticalEmergencyCpuTempC = 100;
    public const int CriticalEmergencyGpuTempC = 91;
    public const int EmergencyConfirmSamples = 3;
    public const int EmergencyReleaseCpuTempC = 88;
    public const int EmergencyReleaseGpuTempC = 80;

    private bool _hasClosedLoopSample;
    private long _lastClosedLoopMs;
    private int _emergencyTriggerStreak;
    private readonly TempSpikeFilter _cpuTempFilter = new();
    private readonly TempSpikeFilter _gpuTempFilter = new();
    private double _heldCpuTemp = double.NaN;
    private double _heldGpuTemp = double.NaN;
    private bool _cpuCoolingActive;
    private bool _gpuCoolingActive;
    private bool _gpuSharedHeatsinkHot;
    private readonly ClosedLoopFanState _cpuLoop = new();
    private readonly ClosedLoopFanState _gpuLoop = new();
    private string? _lastCalibrationSignature;

    public double LastFilteredCpuTemp => double.IsNaN(_cpuTempFilter.FilteredTemp) ? 0.0 : _cpuTempFilter.FilteredTemp;
    public double LastFilteredGpuTemp => double.IsNaN(_gpuTempFilter.FilteredTemp) ? 0.0 : _gpuTempFilter.FilteredTemp;
    public int LastMedianCpuTemp => _cpuTempFilter.LastMedianTemp;
    public int LastMedianGpuTemp => _gpuTempFilter.LastMedianTemp;
    public FanOverrideReason LastOverrideReason { get; private set; } = FanOverrideReason.Curve;
    public double LastTargetCpuRpm { get; private set; }
    public double LastTargetGpuRpm { get; private set; }
    public double LastFeedforwardCpuDuty { get; private set; }
    public double LastFeedforwardGpuDuty { get; private set; }
    public double LastPiTrimCpuDuty { get; private set; }
    public double LastPiTrimGpuDuty { get; private set; }
    public double LastCpuIntegral => _cpuLoop.Integral;
    public double LastGpuIntegral => _gpuLoop.Integral;
    public bool EmergencyActive { get; private set; }
    public bool LastCpuEcAuto { get; private set; }
    public bool LastGpuEcAuto { get; private set; }
    public bool SlopeInversionTriggered => _cpuLoop.SlopeInversionTriggered || _gpuLoop.SlopeInversionTriggered;
    public int RuntimeMinCpuDuty => _cpuLoop.RuntimeMinDuty;
    public int RuntimeMinGpuDuty => _gpuLoop.RuntimeMinDuty;

    private static string BuildCalibrationSignature(FanCalibrationData? cal)
    {
        if (cal == null)
            return "none";

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{cal.CalibratedAtUtc?.Ticks ?? 0}|{SingleSignature(cal.Cpu)}|{SingleSignature(cal.Gpu)}");

        static string SingleSignature(SingleFanCalibration? s)
        {
            if (s == null) return "null";
            return $"{s.MinQuietDuty}:{s.MinQuietRpm}:{s.MinStableDuty}:{s.MinStableRpm}:{s.BlackoutMaxDuty}:{s.MaxRpm}:{s.Points?.Count ?? 0}";
        }
    }

    public const int SafetyMinRpmFloor = 1600;
    public const int DirectEcSafetyMinRpmFloor = 1000;

    public static int ResolveEffectiveMinRpm(int profileMinRpmFloor, SingleFanCalibration? fanCal, bool useDirectEc = false)
    {
        int safetyFloor = useDirectEc ? DirectEcSafetyMinRpmFloor : SafetyMinRpmFloor;
        if (fanCal is { IsCalibrated: true, MinStableRpm: > 0 })
        {
            int minRpm = Math.Max(fanCal.MinStableRpm, safetyFloor);
            int upper = Math.Max(minRpm, 4000);
            return Math.Clamp(profileMinRpmFloor, minRpm, upper);
        }
        if (useDirectEc)
            return Math.Clamp(profileMinRpmFloor, safetyFloor, 4000);
        return Math.Max(Math.Max(profileMinRpmFloor, FanStage.MinManualRpmFloor), safetyFloor);
    }

    /// <summary>
    /// Closed-loop fan controller combining dt-normalized EMA temperature smoothing,
    /// cooldown hysteresis, decoupled ramp-up/ramp-down target RPM shaping,
    /// calibration feedforward, and anti-windup PI RPM trim.
    /// </summary>
    /// <param name="useDirectEc">
    /// Whether Direct-EC actually drives the fans now. The profile flag only says it is preferred: in Anti-Cheat
    /// Safe Mode the same profile runs through WMI, which cannot reach the lower Direct-EC RPM floor.
    /// </param>
    public (int CpuPercent, int GpuPercent, int Stage) EvaluateClosedLoop(
        int cpuTemp,
        int gpuTemp,
        int measuredCpuRpm,
        int measuredGpuRpm,
        FanCurveProfile profile,
        FanCalibrationData? calibration = null,
        long nowMs = 0,
        int minCpuRpmFloorOverride = 0,
        int minGpuRpmFloorOverride = 0,
        ThermalLimits? thermalLimits = null,
        bool? useDirectEc = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        // Preserve legacy fixed-duty stage tables when no RPM curve points are present.
        bool hasCpuPoints = profile.CpuPoints is { Count: > 0 };
        bool hasGpuPoints = profile.GpuPoints is { Count: > 0 };
        bool legacyFixedDuty = !hasCpuPoints && !hasGpuPoints &&
            profile.Stages is { Length: > 0 } &&
            profile.Stages[0].CpuRiseC >= FanStage.DisabledTripCelsius &&
            profile.Stages[0].GpuRiseC >= FanStage.DisabledTripCelsius;

        string calSignature = BuildCalibrationSignature(calibration);
        if (_lastCalibrationSignature != null && _lastCalibrationSignature != calSignature)
        {
            _cpuLoop.RuntimeMinDuty = 0;
            _cpuLoop.SlopeInversionTriggered = false;
            _cpuLoop.DropWindowActive = false;
            _cpuLoop.DropRiseStreak = 0;
            _gpuLoop.RuntimeMinDuty = 0;
            _gpuLoop.SlopeInversionTriggered = false;
            _gpuLoop.DropWindowActive = false;
            _gpuLoop.DropRiseStreak = 0;
        }
        _lastCalibrationSignature = calSignature;

        bool wasEmergency = EmergencyActive;
        UpdateEmergencyState(cpuTemp, gpuTemp);
        bool justExitedEmergency = wasEmergency && !EmergencyActive;

        bool isFirstSample = !_hasClosedLoopSample;
        double dtSec = !isFirstSample && nowMs > _lastClosedLoopMs
            ? Math.Clamp((nowMs - _lastClosedLoopMs) / 1000.0, 0.05, 5.0)
            : (isFirstSample ? 1.0 : 0.0);
        _hasClosedLoopSample = true;
        _lastClosedLoopMs = nowMs;

        int hystC = Math.Clamp(profile.HysteresisCelsius, 0, 5);
        int idleStopHystC = Math.Clamp(profile.IdleStopHysteresisCelsius, 0, 15);
        bool useSpikeFilter = profile.RampUpSeconds > 0;
        var limits = thermalLimits ?? ThermalLimits.Default;
        int cpuHardOverrideC = limits.EffectiveHardOverrideCpuTempC;
        int gpuHardOverrideC = limits.EffectiveHardOverrideGpuTempC;

        int prevRawCpuTemp = _cpuTempFilter.HasSample ? _cpuTempFilter.LastRawTemp : cpuTemp;
        int cpuEvalTemp = _cpuTempFilter.Step(
            cpuTemp,
            dtSec,
            useSpikeFilter,
            cpuHardOverrideC,
            CriticalEmergencyCpuTempC,
            tauTempSec: TempSpikeFilter.DefaultTauSeconds,
            allowInstantJumpBypass: _cpuLoop.WasEcAuto && profile.UseEcAutoBelowMin,
            fanIsStopped: profile.AllowZeroRpmSilentIdle && measuredCpuRpm == 0);

        int gpuEvalTempFromSensor;
        if (gpuTemp > 0)
        {
            gpuEvalTempFromSensor = _gpuTempFilter.Step(
                gpuTemp,
                dtSec,
                useSpikeFilter,
                gpuHardOverrideC,
                CriticalEmergencyGpuTempC,
                tauTempSec: TempSpikeFilter.DefaultTauSeconds,
                allowInstantJumpBypass: _gpuLoop.WasEcAuto && profile.UseEcAutoBelowMin,
                fanIsStopped: profile.AllowZeroRpmSilentIdle && measuredGpuRpm == 0);
        }
        else
        {
            _gpuTempFilter.ClearInactiveSensor();
            gpuEvalTempFromSensor = 0;
        }

        UpdateHeldTempsFromFilters(gpuTemp, isFirstSample, dtSec, hystC);

        if (justExitedEmergency)
        {
            _cpuTempFilter.ClampDownTo(cpuTemp);
            _heldCpuTemp = Math.Min(_heldCpuTemp, cpuTemp);
            _cpuCoolingActive = true;
            if (gpuTemp > 0)
            {
                _gpuTempFilter.ClampDownTo(gpuTemp);
                _heldGpuTemp = Math.Min(_heldGpuTemp, gpuTemp);
                _gpuCoolingActive = true;
            }
        }

        bool cpuHardOverrideActive = cpuEvalTemp >= cpuHardOverrideC || cpuTemp >= CriticalEmergencyCpuTempC;
        bool gpuHardOverrideActive = gpuTemp > 0 && (gpuEvalTempFromSensor >= gpuHardOverrideC || gpuTemp >= CriticalEmergencyGpuTempC);
        if (cpuHardOverrideActive)
        {
            _cpuTempFilter.ClampUpTo(cpuTemp);
            _heldCpuTemp = Math.Max(_heldCpuTemp, cpuTemp);
            _cpuCoolingActive = false;
        }
        if (gpuHardOverrideActive)
        {
            _gpuTempFilter.ClampUpTo(gpuTemp);
            _heldGpuTemp = Math.Max(_heldGpuTemp, gpuTemp);
            _gpuCoolingActive = false;
        }

        int maxCpuRpm = FanCurveProfile.GetMaxRpm(gpu: false, calibration);
        int maxGpuRpm = FanCurveProfile.GetMaxRpm(gpu: true, calibration);

        if (EmergencyActive)
        {
            _cpuLoop.Reset(resetRuntimeMin: false);
            _gpuLoop.Reset(resetRuntimeMin: false);
            _cpuLoop.SmoothedTargetRpm = maxCpuRpm;
            _gpuLoop.SmoothedTargetRpm = maxGpuRpm;
            _cpuLoop.RefTargetRpm = maxCpuRpm;
            _gpuLoop.RefTargetRpm = maxGpuRpm;
            _cpuLoop.LastTargetChangeMs = nowMs;
            _gpuLoop.LastTargetChangeMs = nowMs;

            LastTargetCpuRpm = maxCpuRpm;
            LastTargetGpuRpm = maxGpuRpm;
            LastFeedforwardCpuDuty = 100.0;
            LastFeedforwardGpuDuty = 100.0;
            LastPiTrimCpuDuty = 0.0;
            LastPiTrimGpuDuty = 0.0;
            LastCpuEcAuto = false;
            LastGpuEcAuto = false;
            LastOverrideReason = FanOverrideReason.Emergency;
            return (100, 100, 0);
        }

        if (legacyFixedDuty)
        {
            int sharedDuty = Math.Clamp(Math.Max(profile.Stages[0].CpuDutyPercent, profile.Stages[0].GpuDutyPercent), 0, 100);
            LastTargetCpuRpm = FanStage.DutyToPhysicalRpm(sharedDuty, maxCpuRpm);
            LastTargetGpuRpm = FanStage.DutyToPhysicalRpm(sharedDuty, maxGpuRpm);
            LastFeedforwardCpuDuty = sharedDuty;
            LastFeedforwardGpuDuty = sharedDuty;
            LastPiTrimCpuDuty = 0.0;
            LastPiTrimGpuDuty = 0.0;
            LastCpuEcAuto = sharedDuty <= 0;
            LastGpuEcAuto = sharedDuty <= 0;
            LastOverrideReason = FanOverrideReason.Curve;
            return (sharedDuty, sharedDuty, 0);
        }

        IReadOnlyList<FanCurvePoint> cpuPoints;
        IReadOnlyList<FanCurvePoint> gpuPoints;
        if (hasCpuPoints || hasGpuPoints)
        {
            (IReadOnlyList<FanCurvePoint>? fallbackCpu, IReadOnlyList<FanCurvePoint>? fallbackGpu) =
                !hasCpuPoints || !hasGpuPoints
                    ? FanCurveProfile.MigrateFromLegacyStages(profile.Stages, calibration)
                    : (null, null);
            cpuPoints = hasCpuPoints ? profile.CpuPoints! : fallbackCpu!;
            gpuPoints = hasGpuPoints ? profile.GpuPoints! : fallbackGpu!;
        }
        else
        {
            (cpuPoints, gpuPoints) = FanCurveProfile.MigrateFromLegacyStages(profile.Stages, calibration);
        }

        bool directEcActive = useDirectEc ?? profile.UseDirectEcFanControl;
        int effectiveMinCpuRpm = ResolveEffectiveMinRpm(profile.MinRpmFloor, calibration?.Cpu, directEcActive);
        int effectiveMinGpuRpm = ResolveEffectiveMinRpm(profile.MinRpmFloor, calibration?.Gpu, directEcActive);

        bool useMaxSensor = profile.UseMaxCpuGpuSensor && gpuTemp is > 0 and <= 125;
        int effectiveMaxRawTemp = useMaxSensor ? FanCurveProfile.CoolingTemperature(cpuTemp, gpuTemp) : cpuTemp;
        int effectiveMaxEvalTemp = useMaxSensor ? Math.Max(cpuEvalTemp, gpuEvalTempFromSensor) : cpuEvalTemp;
        double effectiveMaxHeldTemp = useMaxSensor ? Math.Max(_heldCpuTemp, _heldGpuTemp) : _heldCpuTemp;

        int cpuCurveRawTemp = useMaxSensor ? effectiveMaxRawTemp : cpuTemp;
        int cpuCurveEvalTemp = useMaxSensor ? effectiveMaxEvalTemp : cpuEvalTemp;
        double cpuCurveHeldTemp = useMaxSensor ? effectiveMaxHeldTemp : _heldCpuTemp;

        int? cpuFirstNonZeroTemp = FirstNonZeroPointTemp(cpuPoints);
        bool cpuSuddenHotJump = cpuCurveEvalTemp >= 75 || (cpuTemp - prevRawCpuTemp >= 8 && cpuCurveEvalTemp >= 70);
        bool cpuImmediateAutoExit = _cpuLoop.WasEcAuto
            && profile.UseEcAutoBelowMin
            && (cpuSuddenHotJump
                || (cpuFirstNonZeroTemp.HasValue && cpuCurveEvalTemp >= cpuFirstNonZeroTemp.Value + 7)
                || minCpuRpmFloorOverride > 0);
        if (cpuImmediateAutoExit && cpuFirstNonZeroTemp.HasValue && _cpuTempFilter.FilteredTemp < cpuFirstNonZeroTemp.Value)
        {
            _cpuTempFilter.ClampUpTo(cpuFirstNonZeroTemp.Value);
            _heldCpuTemp = Math.Max(_heldCpuTemp, cpuFirstNonZeroTemp.Value);
            _cpuCoolingActive = false;
            if (!useMaxSensor)
                cpuCurveHeldTemp = _heldCpuTemp;
            else
                cpuCurveHeldTemp = Math.Max(_heldCpuTemp, _heldGpuTemp);
        }

        double rawCpuRpm = EvaluateCurveRpm(cpuCurveHeldTemp, cpuPoints);
        if (cpuImmediateAutoExit && rawCpuRpm < effectiveMinCpuRpm)
            rawCpuRpm = EvaluateCurveRpm(cpuCurveEvalTemp, cpuPoints);
        bool cpuAntiThrottleRaised = minCpuRpmFloorOverride > 0 && minCpuRpmFloorOverride > rawCpuRpm;
        if (minCpuRpmFloorOverride > 0)
            rawCpuRpm = Math.Max(rawCpuRpm, minCpuRpmFloorOverride);
        bool cpuRawCurveZero = EvaluateCurveRpm(cpuCurveEvalTemp, cpuPoints) < effectiveMinCpuRpm;

        if (gpuTemp > 0)
        {
            _gpuSharedHeatsinkHot = false;
        }
        else if (!_gpuSharedHeatsinkHot && _heldCpuTemp >= 78.0)
        {
            _gpuSharedHeatsinkHot = true;
        }
        else if (_gpuSharedHeatsinkHot && _heldCpuTemp <= 72.0)
        {
            _gpuSharedHeatsinkHot = false;
        }
        bool gpuSharedHeatsinkHot = _gpuSharedHeatsinkHot;
        int? gpuFirstNonZeroTemp = FirstNonZeroPointTemp(gpuPoints);
        int effectiveRawGpuTemp = useMaxSensor
            ? effectiveMaxRawTemp
            : (gpuTemp > 0 ? gpuTemp : (gpuSharedHeatsinkHot ? cpuTemp : 0));
        int gpuEvalTemp = useMaxSensor
            ? effectiveMaxEvalTemp
            : (gpuTemp > 0
                ? gpuEvalTempFromSensor
                : (gpuSharedHeatsinkHot ? cpuEvalTemp : 0));
        double gpuCurveHeldTemp = useMaxSensor ? effectiveMaxHeldTemp : _heldGpuTemp;
        bool gpuImmediateAutoExit = _gpuLoop.WasEcAuto
            && profile.UseEcAutoBelowMin
            && gpuEvalTemp > 0
            && ((gpuSharedHeatsinkHot && rawCpuRpm > 0.0)
                || (gpuFirstNonZeroTemp.HasValue && gpuEvalTemp >= gpuFirstNonZeroTemp.Value + 7)
                || minGpuRpmFloorOverride > 0);
        if (gpuImmediateAutoExit && gpuTemp > 0 && gpuFirstNonZeroTemp.HasValue && _gpuTempFilter.FilteredTemp < gpuFirstNonZeroTemp.Value)
        {
            _gpuTempFilter.ClampUpTo(gpuFirstNonZeroTemp.Value);
            _heldGpuTemp = Math.Max(_heldGpuTemp, gpuFirstNonZeroTemp.Value);
            _gpuCoolingActive = false;
            gpuCurveHeldTemp = useMaxSensor ? Math.Max(_heldCpuTemp, _heldGpuTemp) : _heldGpuTemp;
        }

        double sharedGpuCoolingRpm = Math.Clamp(Math.Max(effectiveMinGpuRpm, rawCpuRpm - 200.0), effectiveMinGpuRpm, maxGpuRpm);
        double rawGpuRpm = gpuTemp > 0
            ? EvaluateCurveRpm(gpuCurveHeldTemp, gpuPoints)
            : (gpuSharedHeatsinkHot && rawCpuRpm > 0.0
                ? sharedGpuCoolingRpm
                : 0.0);
        if (gpuImmediateAutoExit && rawGpuRpm < effectiveMinGpuRpm && gpuEvalTemp > 0)
        {
            rawGpuRpm = gpuSharedHeatsinkHot
                ? (rawCpuRpm > 0.0 ? sharedGpuCoolingRpm : 0.0)
                : EvaluateCurveRpm(gpuEvalTemp, gpuPoints);
        }
        bool gpuAntiThrottleRaised = minGpuRpmFloorOverride > 0 && minGpuRpmFloorOverride > rawGpuRpm;
        if (minGpuRpmFloorOverride > 0)
            rawGpuRpm = Math.Max(rawGpuRpm, minGpuRpmFloorOverride);
        bool gpuRawCurveZero = gpuTemp > 0
            ? EvaluateCurveRpm(gpuEvalTemp, gpuPoints) < effectiveMinGpuRpm
            : (!gpuSharedHeatsinkHot || cpuRawCurveZero);

        if (profile.AcousticFanBalancing)
        {
            double preBalanceCpuRpm = !cpuRawCurveZero && rawCpuRpm > 0.0
                ? Math.Max(rawCpuRpm, effectiveMinCpuRpm)
                : rawCpuRpm;
            double preBalanceGpuRpm = !gpuRawCurveZero && rawGpuRpm > 0.0
                ? Math.Max(rawGpuRpm, effectiveMinGpuRpm)
                : rawGpuRpm;
            int balanceCpuTemp = !double.IsNaN(_heldCpuTemp)
                ? (int)Math.Round(_heldCpuTemp, MidpointRounding.AwayFromZero)
                : cpuEvalTemp;
            int balanceGpuTemp = gpuTemp > 0
                ? (!double.IsNaN(_heldGpuTemp)
                    ? (int)Math.Round(_heldGpuTemp, MidpointRounding.AwayFromZero)
                    : gpuEvalTemp)
                : 0;

            var (balancedCpuRpm, balancedGpuRpm) = ApplyAcousticFanBalancing(
                preBalanceCpuRpm,
                preBalanceGpuRpm,
                balanceCpuTemp,
                balanceGpuTemp,
                effectiveMinCpuRpm,
                maxCpuRpm,
                effectiveMinGpuRpm,
                maxGpuRpm);

            rawCpuRpm = balancedCpuRpm;
            rawGpuRpm = balancedGpuRpm;
            if (rawCpuRpm >= effectiveMinCpuRpm)
                cpuRawCurveZero = false;
            if (rawGpuRpm >= effectiveMinGpuRpm)
                gpuRawCurveZero = false;
        }

        bool cpuDrivenByGpu = useMaxSensor && gpuTemp > cpuTemp;
        bool gpuDrivenByCpu = gpuSharedHeatsinkHot || (useMaxSensor && cpuTemp > gpuTemp);

        int cpuDuty = EvaluateSingleClosedLoopFan(
            _cpuLoop,
            "CPU",
            cpuCurveRawTemp,
            cpuFirstNonZeroTemp,
            rawCpuRpm,
            cpuRawCurveZero,
            profile.UseEcAutoBelowMin,
            effectiveMinCpuRpm,
            maxCpuRpm,
            measuredCpuRpm,
            calibration?.Cpu,
            isFirstSample,
            dtSec,
            profile.RampUpSeconds,
            profile.RampDownSeconds,
            profile.CooldownDwellSeconds,
            hystC,
            cpuDrivenByGpu ? gpuHardOverrideC : cpuHardOverrideC,
            nowMs,
            minCpuRpmFloorOverride,
            out double activeTargetCpuRpm,
            out double ffCpu,
            out double trimCpu,
            out bool cpuAuto,
            forceImmediateAutoExit: cpuSuddenHotJump && rawCpuRpm > 0.0,
            spikeFilteredTemp: cpuCurveEvalTemp,
            idleStopHysteresisCelsius: idleStopHystC,
            criticalRawTempC: cpuDrivenByGpu ? CriticalEmergencyGpuTempC : CriticalEmergencyCpuTempC,
            justExitedEmergency: justExitedEmergency);

        int gpuDuty = EvaluateSingleClosedLoopFan(
            _gpuLoop,
            "GPU",
            effectiveRawGpuTemp,
            gpuFirstNonZeroTemp,
            rawGpuRpm,
            gpuRawCurveZero,
            profile.UseEcAutoBelowMin,
            effectiveMinGpuRpm,
            maxGpuRpm,
            measuredGpuRpm,
            calibration?.Gpu,
            isFirstSample,
            dtSec,
            profile.RampUpSeconds,
            profile.RampDownSeconds,
            profile.CooldownDwellSeconds,
            hystC,
            gpuDrivenByCpu ? cpuHardOverrideC : gpuHardOverrideC,
            nowMs,
            minGpuRpmFloorOverride,
            out double activeTargetGpuRpm,
            out double ffGpu,
            out double trimGpu,
            out bool gpuAuto,
            forceImmediateAutoExit: (gpuSharedHeatsinkHot || (useMaxSensor && gpuEvalTemp >= 75)) && rawGpuRpm > 0.0,
            spikeFilteredTemp: gpuEvalTemp,
            idleStopHysteresisCelsius: idleStopHystC,
            criticalRawTempC: gpuDrivenByCpu ? CriticalEmergencyCpuTempC : CriticalEmergencyGpuTempC,
            justExitedEmergency: justExitedEmergency);

        LastTargetCpuRpm = activeTargetCpuRpm;
        LastTargetGpuRpm = activeTargetGpuRpm;
        LastFeedforwardCpuDuty = ffCpu;
        LastFeedforwardGpuDuty = ffGpu;
        LastPiTrimCpuDuty = trimCpu;
        LastPiTrimGpuDuty = trimGpu;
        LastCpuEcAuto = cpuAuto;
        LastGpuEcAuto = gpuAuto;
        LastOverrideReason = cpuHardOverrideActive || gpuHardOverrideActive
            ? FanOverrideReason.HardOverride
            : (cpuAntiThrottleRaised || gpuAntiThrottleRaised)
                ? FanOverrideReason.AntiThrottle
                : (gpuSharedHeatsinkHot && gpuTemp <= 0 && rawGpuRpm > 0.0)
                    ? FanOverrideReason.SharedHeatsink
                    : FanOverrideReason.Curve;

        return (cpuDuty, gpuDuty, 0);
    }

    public void UpdateEmergencyState(int cpuTemp, int gpuTemp)
    {
        if (cpuTemp >= CriticalEmergencyCpuTempC || (gpuTemp > 0 && gpuTemp >= CriticalEmergencyGpuTempC))
        {
            _emergencyTriggerStreak = EmergencyConfirmSamples;
            EmergencyActive = true;
            return;
        }

        if (cpuTemp >= SustainedEmergencyCpuTempC || (gpuTemp > 0 && gpuTemp >= SustainedEmergencyGpuTempC))
        {
            if (_emergencyTriggerStreak < EmergencyConfirmSamples)
                _emergencyTriggerStreak++;
            if (_emergencyTriggerStreak >= EmergencyConfirmSamples)
                EmergencyActive = true;
            return;
        }

        _emergencyTriggerStreak = 0;

        if (EmergencyActive && cpuTemp <= EmergencyReleaseCpuTempC && (gpuTemp <= 0 || gpuTemp <= EmergencyReleaseGpuTempC))
        {
            EmergencyActive = false;
        }
    }

    public static int Median3(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) b = c;
        return a > b ? a : b;
    }

    public static int PushMedian3(int sample, ref int h0, ref int h1, ref int h2, ref int count)
    {
        if (count <= 0)
        {
            h0 = h1 = h2 = sample;
            count = 1;
            return sample;
        }
        h0 = h1;
        h1 = h2;
        h2 = sample;
        if (count < 3)
            count++;
        return Median3(h0, h1, h2);
    }

    private void UpdateHeldTempsFromFilters(int gpuTemp, bool isFirstSample, double dtSec, int hystC)
    {
        if (isFirstSample || double.IsNaN(_heldCpuTemp))
        {
            _heldCpuTemp = _cpuTempFilter.FilteredTemp;
            _cpuCoolingActive = false;
        }
        else if (dtSec > 0.0)
        {
            UpdateSensorHeldTemp(_cpuTempFilter.FilteredTemp, hystC, ref _heldCpuTemp, ref _cpuCoolingActive);
        }

        if (gpuTemp > 0)
        {
            if (isFirstSample || double.IsNaN(_heldGpuTemp) || _heldGpuTemp <= 0.0)
            {
                _heldGpuTemp = _gpuTempFilter.FilteredTemp;
                _gpuCoolingActive = false;
            }
            else if (dtSec > 0.0)
            {
                UpdateSensorHeldTemp(_gpuTempFilter.FilteredTemp, hystC, ref _heldGpuTemp, ref _gpuCoolingActive);
            }
        }
        else
        {
            _heldGpuTemp = 0.0;
            _gpuCoolingActive = false;
        }
    }

    private static void UpdateSensorHeldTemp(double filteredTemp, int hystC, ref double heldTemp, ref bool coolingActive)
    {
        if (hystC <= 0 || filteredTemp >= heldTemp)
        {
            heldTemp = filteredTemp;
            coolingActive = false;
            return;
        }

        if (coolingActive)
        {
            heldTemp = filteredTemp;
            return;
        }

        if (filteredTemp <= heldTemp - hystC)
        {
            heldTemp = filteredTemp;
            coolingActive = true;
        }
    }

    public static int? GetFirstNonZeroPointTemp(IReadOnlyList<FanCurvePoint>? points)
    {
        if (points == null || points.Count == 0)
            return null;
        return FirstNonZeroPointTemp(points);
    }

    private static int? FirstNonZeroPointTemp(IReadOnlyList<FanCurvePoint> points)
    {
        for (int i = 0; i < points.Count; i++)
        {
            if (points[i].Rpm > 0)
                return points[i].TempC;
        }
        return null;
    }

    private static double EvaluateCurveRpm(double temp, IReadOnlyList<FanCurvePoint> points)
    {
        if (points == null || points.Count == 0)
            return 0.0;
        if (points.Count == 1)
            return Math.Max(0.0, points[0].Rpm);

        var xs = new double[points.Count];
        var ys = new double[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            xs[i] = points[i].TempC;
            ys[i] = points[i].Rpm;
        }
        return Math.Max(0.0, MonotoneCubicInterpolator.Evaluate(temp, xs, ys));
    }

    public static double StepTransitionRpm(
        double currentRpm,
        double desiredRpm,
        double dtSec,
        int rampUpSeconds,
        int rampDownSeconds,
        double maxUpRatePerSec = 600.0,
        double maxDownRatePerSec = 600.0)
    {
        if (dtSec <= 0.0)
            return currentRpm;

        double diff = desiredRpm - currentRpm;
        if (Math.Abs(diff) <= 15.0)
            return desiredRpm;

        bool rampingUp = diff > 0.0;
        int rampSec = rampingUp ? Math.Clamp(rampUpSeconds, 0, 10) : Math.Clamp(rampDownSeconds, 0, 10);
        if (rampSec <= 0)
            return desiredRpm;

        double tauRpm = rampingUp
            ? Math.Max(0.22, rampSec * 0.18)
            : rampSec <= 4
                ? Math.Max(0.25, rampSec * 0.30)
                : Math.Max(0.35, rampSec * 0.40);

        double alpha = 1.0 - Math.Exp(-dtSec / tauRpm);
        double step = diff * alpha;

        double maxRatePerSec = rampingUp
            ? Math.Min(maxUpRatePerSec, 1200.0 / rampSec)
            : rampSec <= 4
                ? Math.Min(maxDownRatePerSec, 1800.0 / rampSec)
                : Math.Min(maxDownRatePerSec, 1400.0 / rampSec);
        double maxStep = maxRatePerSec * dtSec;
        if (Math.Abs(step) > maxStep)
            step = Math.Sign(step) * maxStep;

        return currentRpm + step;
    }

    private static double StepTargetRpm(
        double currentRpm,
        double desiredRpm,
        double dtSec,
        int rampUpSeconds,
        int rampDownSeconds) =>
        StepTransitionRpm(currentRpm, desiredRpm, dtSec, rampUpSeconds, rampDownSeconds);

    private static double PhysicalRpmToDutyDouble(double rpm, int maxRpm)
    {
        if (rpm <= 0.0) return 0.0;
        double span = Math.Max(1.0, maxRpm - FanStage.MinManualRpmFloor);
        double clamped = Math.Clamp(rpm, FanStage.MinManualRpmFloor, maxRpm);
        return Math.Clamp((clamped - FanStage.MinManualRpmFloor) * 100.0 / span, 1.0, 100.0);
    }

    private static int EvaluateSingleClosedLoopFan(
        ClosedLoopFanState state,
        string fanLabel,
        int rawTemp,
        int? firstNonZeroTempC,
        double rawRpm,
        bool rawCurveIsZeroAtRawTemp,
        bool useEcAutoBelowMin,
        int effectiveMinRpm,
        int maxRpm,
        int measuredRpm,
        SingleFanCalibration? fanCal,
        bool isFirstSample,
        double dtSec,
        int rampUpSeconds,
        int rampDownSeconds,
        int cooldownDwellSeconds,
        int hysteresisCelsius,
        int hardOverrideTempC,
        long nowMs,
        int minRpmFloorOverride,
        out double activeTargetRpmOut,
        out double feedforwardDuty,
        out double piTrimDuty,
        out bool isEcAuto,
        bool forceImmediateAutoExit = false,
        int? spikeFilteredTemp = null,
        int idleStopHysteresisCelsius = 0,
        int criticalRawTempC = CriticalEmergencyCpuTempC,
        bool justExitedEmergency = false)
    {
        int evalTemp = spikeFilteredTemp ?? rawTemp;
        bool wantEcAuto = useEcAutoBelowMin && rawRpm < effectiveMinRpm;
        // While already in Custom manual mode, require temperature to cool meaningfully below the
        // first active knee before releasing back to EC Auto / 0 RPM, preventing MixedAuto <-> Custom ping-pong.
        int effectiveIdleStopHyst = idleStopHysteresisCelsius > 0
            ? Math.Clamp(idleStopHysteresisCelsius, 1, 15)
            : (hysteresisCelsius > 0 ? Math.Max(2, hysteresisCelsius) : 0);
        if (wantEcAuto
            && !state.WasEcAuto
            && !isFirstSample
            && effectiveIdleStopHyst > 0
            && firstNonZeroTempC.HasValue
            && evalTemp > firstNonZeroTempC.Value - effectiveIdleStopHyst)
        {
            wantEcAuto = false;
        }
        if (state.WasEcAuto && useEcAutoBelowMin)
        {
            if (rawCurveIsZeroAtRawTemp && minRpmFloorOverride <= 0)
            {
                state.AutoExitStreak = 0;
                wantEcAuto = true;
            }
            else
            {
                bool immediateExit = forceImmediateAutoExit
                    || minRpmFloorOverride > 0
                    || !firstNonZeroTempC.HasValue
                    || evalTemp >= firstNonZeroTempC.Value + 7;
                if (immediateExit)
                {
                    state.AutoExitStreak = 2;
                    wantEcAuto = false;
                }
                else
                {
                    state.AutoExitStreak++;
                    wantEcAuto = state.AutoExitStreak < 2;
                }
            }
        }
        else if (wantEcAuto)
        {
            state.AutoExitStreak = 0;
        }

        double clampedActiveRpm = Math.Clamp(rawRpm, effectiveMinRpm, maxRpm);
        bool hardOverride = evalTemp >= hardOverrideTempC || rawTemp >= criticalRawTempC;
        int dwellSec = Math.Clamp(cooldownDwellSeconds, 0, 10);

        if (justExitedEmergency)
        {
            state.RecoveringFromEmergency = true;
            state.DescentPendingSinceMs = null;
            if (!double.IsNaN(state.SmoothedTargetRpm) && measuredRpm > 0)
            {
                double measuredClamped = Math.Clamp(measuredRpm, effectiveMinRpm, maxRpm);
                double floorRpm = wantEcAuto ? effectiveMinRpm : clampedActiveRpm;
                state.SmoothedTargetRpm = Math.Min(state.SmoothedTargetRpm, Math.Max(floorRpm, measuredClamped));
            }
        }

        if (isFirstSample || double.IsNaN(state.SmoothedTargetRpm))
        {
            state.DescentPendingSinceMs = null;
            if (wantEcAuto)
            {
                state.SmoothedTargetRpm = 0.0;
            }
            else if (!hardOverride
                && (measuredRpm > 0 || (measuredRpm == 0 && rampUpSeconds > 0))
                && (rampUpSeconds > 0 || rampDownSeconds > 0))
            {
                double seededRpm = measuredRpm > 0
                    ? Math.Clamp(measuredRpm, effectiveMinRpm, maxRpm)
                    : effectiveMinRpm;
                state.SmoothedTargetRpm = StepTargetRpm(
                    seededRpm,
                    clampedActiveRpm,
                    Math.Max(dtSec, 1.0),
                    rampUpSeconds,
                    rampDownSeconds);
            }
            else
            {
                state.SmoothedTargetRpm = clampedActiveRpm;
            }
        }
        else if (hardOverride)
        {
            state.DescentPendingSinceMs = null;
            if (!wantEcAuto)
            {
                if (state.WasEcAuto || double.IsNaN(state.SmoothedTargetRpm))
                {
                    state.SmoothedTargetRpm = measuredRpm > 0
                        ? Math.Clamp(measuredRpm, effectiveMinRpm, maxRpm)
                        : effectiveMinRpm;
                }

                state.SmoothedTargetRpm = StepTransitionRpm(
                    state.SmoothedTargetRpm,
                    clampedActiveRpm,
                    Math.Max(dtSec, 1.0),
                    rampUpSeconds > 0 ? Math.Max(1, rampUpSeconds / 2) : 0,
                    rampDownSeconds,
                    maxUpRatePerSec: 700.0,
                    maxDownRatePerSec: 450.0);
            }
        }
        else
        {
            bool wantsDescent = (wantEcAuto && !state.WasEcAuto)
                || (!wantEcAuto && clampedActiveRpm < state.SmoothedTargetRpm - 15.0);

            if (!wantsDescent)
                state.RecoveringFromEmergency = false;

            if (wantsDescent && dwellSec > 0 && !state.RecoveringFromEmergency)
            {
                state.DescentPendingSinceMs ??= nowMs;
                if (nowMs - state.DescentPendingSinceMs.Value < dwellSec * 1000L)
                {
                    wantEcAuto = false;
                    // Hold current SmoothedTargetRpm during the cooldown dwell window.
                }
                else if (wantEcAuto)
                {
                    state.SmoothedTargetRpm = StepTargetRpm(
                        state.SmoothedTargetRpm,
                        effectiveMinRpm,
                        dtSec,
                        rampUpSeconds,
                        rampDownSeconds);
                }
                else
                {
                    state.SmoothedTargetRpm = StepTargetRpm(
                        state.SmoothedTargetRpm,
                        clampedActiveRpm,
                        dtSec,
                        rampUpSeconds,
                        rampDownSeconds);
                }
            }
            else
            {
                state.DescentPendingSinceMs = null;
                if (wantEcAuto)
                {
                    if (state.WasEcAuto)
                    {
                        state.SmoothedTargetRpm = 0.0;
                    }
                    else
                    {
                        state.SmoothedTargetRpm = StepTargetRpm(
                            state.SmoothedTargetRpm,
                            effectiveMinRpm,
                            dtSec,
                            rampUpSeconds,
                            rampDownSeconds);
                    }
                }
                else
                {
                    if (state.WasEcAuto)
                    {
                        if (measuredRpm >= 0 && measuredRpm < effectiveMinRpm && (rampUpSeconds > 0 || rampDownSeconds > 0))
                        {
                            // Land on the lowest manual gear (effectiveMinRpm) on the exit tick
                            // rather than jumping above it in the same sample; StepTargetRpm resumes on tick 2+.
                            state.SmoothedTargetRpm = effectiveMinRpm;
                        }
                        else
                        {
                            // Never seed above clampedActiveRpm on EC Auto -> Custom exit; otherwise an
                            // EC Auto rev spike locks Custom mode at a high RPM/duty for the full dwell window.
                            double seedBase = measuredRpm > 0
                                ? Math.Min(measuredRpm, clampedActiveRpm)
                                : effectiveMinRpm;
                            state.SmoothedTargetRpm = Math.Clamp(Math.Max(seedBase, effectiveMinRpm), effectiveMinRpm, maxRpm);
                            state.SmoothedTargetRpm = StepTargetRpm(
                                state.SmoothedTargetRpm,
                                clampedActiveRpm,
                                dtSec,
                                rampUpSeconds,
                                rampDownSeconds);
                        }
                    }
                    else
                    {
                        state.SmoothedTargetRpm = StepTargetRpm(
                            state.SmoothedTargetRpm,
                            clampedActiveRpm,
                            dtSec,
                            rampUpSeconds,
                            rampDownSeconds);
                    }
                }
            }
        }

        double desiredForRampCheck = wantEcAuto ? effectiveMinRpm : clampedActiveRpm;
        return ComputeClosedLoopDuty(
            state,
            fanLabel,
            desiredForRampCheck,
            wantEcAuto,
            effectiveMinRpm,
            maxRpm,
            measuredRpm,
            fanCal,
            dtSec,
            rampUpSeconds,
            rampDownSeconds,
            nowMs,
            out activeTargetRpmOut,
            out feedforwardDuty,
            out piTrimDuty,
            out isEcAuto,
            hardOverride);
    }

    private static bool IsHoldingCalibratedGearPlateau(
        SingleFanCalibration? fanCal,
        double activeTargetRpm,
        int measuredRpm)
    {
        if (fanCal is not { IsCalibrated: true } || fanCal.Points is not { Count: >= 3 } pts)
            return false;

        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            if (a.Duty <= 0 || b.Rpm - a.Rpm < 150 || b.Duty - a.Duty > 11)
                continue;

            bool aPlateau = i > 0 && pts[i - 1].Duty > 0 && a.Duty - pts[i - 1].Duty >= 2 && a.Rpm - pts[i - 1].Rpm <= 50;
            bool bPlateau = i + 2 < pts.Count && pts[i + 2].Duty - b.Duty >= 2 && pts[i + 2].Rpm - b.Rpm <= 50;
            if (!aPlateau && !bPlateau)
                continue;

            if (activeTargetRpm > a.Rpm + 40 && activeTargetRpm < b.Rpm - 40)
            {
                int closerGearRpm = Math.Abs(activeTargetRpm - a.Rpm) <= Math.Abs(b.Rpm - activeTargetRpm)
                    ? a.Rpm
                    : b.Rpm;
                if (Math.Abs(measuredRpm - closerGearRpm) <= 60)
                    return true;
            }
        }

        int runStart = 0;
        for (int i = 1; i <= pts.Count; i++)
        {
            bool continues = i < pts.Count && pts[i].Duty > 0 && pts[runStart].Duty > 0 &&
                Math.Abs(pts[i].Rpm - pts[runStart].Rpm) <= 40;
            if (!continues)
            {
                int runEnd = i - 1;
                if (pts[runStart].Duty > 0 && pts[runEnd].Duty - pts[runStart].Duty >= 2)
                {
                    int plateauRpm = pts[runStart].Rpm;
                    if (Math.Abs(measuredRpm - plateauRpm) <= 40 && Math.Abs(activeTargetRpm - plateauRpm) <= 150)
                        return true;
                }
                runStart = i;
            }
        }

        return false;
    }

    private static int SanitizeMeasuredRpm(ClosedLoopFanState state, int rawRpm)
    {
        if (rawRpm < 0)
            return -1;
        if (rawRpm > 9500)
            return state.PrevMeasuredRpm >= 0 ? state.PrevMeasuredRpm : -1;

        // Suppress single-tick EC tachometer 0-RPM dropouts while the fan is actively driven.
        if (rawRpm == 0 && state.PrevMeasuredRpm >= 1500 && state.PrevManualDuty >= 15)
        {
            state.ZeroGlitchStreak++;
            if (state.ZeroGlitchStreak < 2)
                return state.PrevMeasuredRpm;
            return 0;
        }

        state.ZeroGlitchStreak = 0;
        return rawRpm;
    }

    private static int ComputeClosedLoopDuty(
        ClosedLoopFanState state,
        string fanLabel,
        double desiredRpm,
        bool wantEcAuto,
        int effectiveMinRpm,
        int maxRpm,
        int measuredRpm,
        SingleFanCalibration? fanCal,
        double dtSec,
        int rampUpSeconds,
        int rampDownSeconds,
        long nowMs,
        out double activeTargetRpmOut,
        out double feedforwardDuty,
        out double piTrimDuty,
        out bool isEcAuto,
        bool hardOverride = false)
    {
        measuredRpm = SanitizeMeasuredRpm(state, measuredRpm);

        bool wasEcAuto = state.WasEcAuto;
        if (wantEcAuto && (state.WasEcAuto || state.SmoothedTargetRpm <= effectiveMinRpm + 15.0))
        {
            isEcAuto = true;
            activeTargetRpmOut = 0.0;
            feedforwardDuty = 0.0;
            piTrimDuty = 0.0;
            state.SmoothedTargetRpm = 0.0;
            state.Integral = 0.0;
            state.RefTargetRpm = 0.0;
            state.WasEcAuto = true;
            state.TicksSinceAutoExit = 0;
            state.PrevManualDuty = 0;
            state.PrevPrevMeasuredRpm = state.PrevMeasuredRpm;
            state.PrevMeasuredRpm = measuredRpm;
            state.FilteredMeasuredRpm = measuredRpm >= 0 ? measuredRpm : double.NaN;
            state.PrevFilteredMeasuredRpm = state.FilteredMeasuredRpm;
            state.DropWindowActive = false;
            state.DropRiseStreak = 0;
            state.PlateauHoldDir = 0;
            state.DescentPendingSinceMs = null;
            state.AutoExitKickWatchActive = false;
            state.AutoExitBaselineRpm = -1;
            state.AutoExitBaselineDuty = 0;
            state.AutoExitKickStreak = 0;
            return 0;
        }

        if (wantEcAuto && state.Integral > 0.0)
            state.Integral = 0.0;

        isEcAuto = false;
        state.WasEcAuto = false;
        state.TicksSinceAutoExit = wasEcAuto ? 1 : state.TicksSinceAutoExit + 1;
        state.AutoExitStreak = 0;
        double activeTargetRpm = Math.Clamp(state.SmoothedTargetRpm, effectiveMinRpm, maxRpm);
        activeTargetRpmOut = activeTargetRpm;

        int baseMinDuty;
        if (fanCal is { IsCalibrated: true })
        {
            int calMinDuty = fanCal.MinQuietDuty > 0 ? fanCal.MinQuietDuty : fanCal.MinStableDuty;
            int blackoutMinDuty = fanCal.BlackoutMaxDuty > 0 ? fanCal.BlackoutMaxDuty + 1 : 1;
            baseMinDuty = Math.Clamp(Math.Max(calMinDuty, blackoutMinDuty), 1, 100);
            feedforwardDuty = fanCal.RpmToDutyDouble(activeTargetRpm, maxRpm);
        }
        else
        {
            baseMinDuty = 1;
            feedforwardDuty = PhysicalRpmToDutyDouble(activeTargetRpm, maxRpm);
        }

        int minManualDuty = Math.Clamp(Math.Max(baseMinDuty, state.RuntimeMinDuty), 1, 100);
        feedforwardDuty = Math.Clamp(feedforwardDuty, minManualDuty, 100.0);

        // Bumpless transfer on EC Auto -> Manual handoff: seed filter & integral cleanly to eliminate transition kick.
        if (wasEcAuto)
        {
            state.Integral = 0.0;
            state.FilteredMeasuredRpm = measuredRpm >= 0 ? measuredRpm : activeTargetRpm;
            state.PrevFilteredMeasuredRpm = state.FilteredMeasuredRpm;
        }
        else if (measuredRpm >= 0)
        {
            if (double.IsNaN(state.FilteredMeasuredRpm) || dtSec <= 0.0)
            {
                state.FilteredMeasuredRpm = measuredRpm;
                state.PrevFilteredMeasuredRpm = measuredRpm;
            }
            else
            {
                state.PrevFilteredMeasuredRpm = state.FilteredMeasuredRpm;
                double tachAlpha = 1.0 - Math.Exp(-dtSec / 0.6);
                state.FilteredMeasuredRpm += tachAlpha * (measuredRpm - state.FilteredMeasuredRpm);
            }
        }

        if (double.IsNaN(state.RefTargetRpm))
        {
            state.RefTargetRpm = activeTargetRpm;
            state.LastTargetChangeMs = nowMs;
        }
        else if (Math.Abs(activeTargetRpm - state.RefTargetRpm) > 100.0)
        {
            state.RefTargetRpm = activeTargetRpm;
            state.LastTargetChangeMs = nowMs;
        }

        bool targetRamping = Math.Abs(desiredRpm - state.SmoothedTargetRpm) > 25.0;
        bool freezeIntegral = targetRamping || (nowMs - state.LastTargetChangeMs) < 2000L;

        bool isCalibrated = fanCal is { IsCalibrated: true };
        bool isMeasuredCalibration = isCalibrated && !fanCal!.IsEstimatedLinear;
        double kp = isMeasuredCalibration ? 0.004 : (isCalibrated ? 0.003 : 0.0025);
        double ki = isMeasuredCalibration ? 0.0025 : (isCalibrated ? 0.0025 : 0.0022);
        double kd = isMeasuredCalibration ? 0.0012 : 0.0018;
        // Uncalibrated and synthetic Direct-EC linear curves can be off by 1000+ RPM on Acer Nitro/Predator fans;
        // wider trim authority + derivative-on-measurement damping converges to exact target RPM without hunting.
        double maxTrim = isMeasuredCalibration ? 8.0 : (isCalibrated ? 28.0 : 32.0);
        double deadbandRpm = isMeasuredCalibration ? 75.0 : 60.0;

        double error = 0.0;
        if (measuredRpm >= 0)
        {
            double rawError = activeTargetRpm - measuredRpm;
            error = Math.Abs(rawError) <= deadbandRpm ? 0.0 : rawError;
        }

        double pTerm = kp * error;
        double dTerm = 0.0;
        if (measuredRpm >= 0
            && error != 0.0
            && !targetRamping
            && !wasEcAuto
            && state.TicksSinceAutoExit >= 2
            && dtSec > 0.0
            && !double.IsNaN(state.FilteredMeasuredRpm)
            && !double.IsNaN(state.PrevFilteredMeasuredRpm))
        {
            // Derivative-on-measurement cushions fan momentum as it approaches target RPM (zero derivative kick).
            double dMeasuredPerSec = (state.FilteredMeasuredRpm - state.PrevFilteredMeasuredRpm) / dtSec;
            dTerm = Math.Clamp(-kd * dMeasuredPerSec, -3.0, 3.0);
        }

        bool holdCloserGear = false;
        bool plateauFreezeIntegral = false;

        if (measuredRpm >= 0 && error != 0.0 && !targetRamping)
        {
            if (IsHoldingCalibratedGearPlateau(fanCal, activeTargetRpm, measuredRpm)
                && Math.Abs(activeTargetRpm - measuredRpm) <= 350)
            {
                holdCloserGear = true;
                plateauFreezeIntegral = true;
            }
            else if (!freezeIntegral)
            {
                int errDir = error > 0.0 ? 1 : -1;
                int previewDuty = Math.Clamp(
                    (int)Math.Round(feedforwardDuty + Math.Clamp(pTerm + state.Integral + dTerm, -maxTrim, maxTrim), MidpointRounding.AwayFromZero),
                    minManualDuty,
                    100);

                if (state.PlateauHoldDir != errDir || state.PlateauStartRpm < 0 || Math.Abs(measuredRpm - state.PlateauStartRpm) >= 40)
                {
                    state.PlateauHoldDir = errDir;
                    state.PlateauHoldStartMs = nowMs;
                    state.PlateauStartDuty = state.PrevManualDuty > 0 ? state.PrevManualDuty : previewDuty;
                    state.PlateauStartRpm = measuredRpm;
                }
                else if (Math.Abs(previewDuty - state.PlateauStartDuty) >= 5 && (nowMs - state.PlateauHoldStartMs) >= 6000L)
                {
                    plateauFreezeIntegral = true;
                }
            }
            else
            {
                state.PlateauHoldDir = 0;
            }
        }
        else
        {
            state.PlateauHoldDir = 0;
        }

        if (!freezeIntegral && !plateauFreezeIntegral && dtSec > 0.0 && error != 0.0)
        {
            double candidateIntegral = Math.Clamp(state.Integral + ki * error * dtSec, -maxTrim, maxTrim);
            double candidateTrim = pTerm + candidateIntegral + dTerm;
            double candidateTotal = feedforwardDuty + candidateTrim;
            bool saturatedHigh = (candidateTrim > maxTrim || candidateTotal > 100.0) && error > 0.0;
            bool saturatedLow = (candidateTrim < -maxTrim || candidateTotal < minManualDuty) && error < 0.0;
            if (!saturatedHigh && !saturatedLow)
                state.Integral = candidateIntegral;
        }

        piTrimDuty = holdCloserGear
            ? Math.Clamp(state.Integral, -maxTrim, maxTrim)
            : Math.Clamp(pTerm + state.Integral + dTerm, -maxTrim, maxTrim);

        double trimFloorDuty = activeTargetRpm > effectiveMinRpm + 200
            ? Math.Max(minManualDuty, feedforwardDuty * 0.5)
            : minManualDuty;
        double totalDuty = Math.Clamp(feedforwardDuty + piTrimDuty, trimFloorDuty, 100.0);
        int finalDuty = Math.Clamp((int)Math.Round(totalDuty, MidpointRounding.AwayFromZero), minManualDuty, 100);

        // Steady-state & ramp duty slew-rate limiting:
        // Once target RPM settles, cap PI-driven duty adjustments to +-3%/s for silent acoustic polish.
        // During active ramps or EC Auto -> Manual handoff, seed reference duty from physical RPM and
        // cap single-write duty jumps so uncalibrated EC gears never slam 0% -> 80% in one tick.
        bool steadyStatePiTrim = !targetRamping && (nowMs - state.LastTargetChangeMs) >= 2000L;
        if (steadyStatePiTrim && !wasEcAuto && state.PrevManualDuty > 0 && dtSec > 0.0)
        {
            double clampedDt = Math.Clamp(dtSec, 0.25, 2.5);
            int maxTrimStep = Math.Max(2, (int)Math.Round(3.0 * clampedDt, MidpointRounding.AwayFromZero));
            finalDuty = Math.Clamp(
                finalDuty,
                Math.Max(minManualDuty, state.PrevManualDuty - maxTrimStep),
                Math.Min(100, state.PrevManualDuty + maxTrimStep));
        }
        else if ((rampUpSeconds > 0 || rampDownSeconds > 0) && dtSec > 0.0)
        {
            int referencePrevDuty = state.PrevManualDuty;
            if ((wasEcAuto || referencePrevDuty == 0) && measuredRpm >= 0)
            {
                double seedDuty = fanCal is { IsCalibrated: true }
                    ? fanCal.RpmToDutyDouble(measuredRpm, maxRpm)
                    : PhysicalRpmToDutyDouble(measuredRpm, maxRpm);
                referencePrevDuty = Math.Clamp((int)Math.Round(seedDuty, MidpointRounding.AwayFromZero), minManualDuty, 100);
            }

            if (referencePrevDuty > 0)
            {
                double clampedDt = Math.Clamp(dtSec, 0.25, 2.5);
                double upDutyPerSec = rampUpSeconds > 0
                    ? Math.Clamp(45.0 / rampUpSeconds, 4.0, 10.0)
                    : 10.0;
                int maxUpDutyStep = hardOverride
                    ? Math.Max(8, (int)Math.Round(12.0 * clampedDt, MidpointRounding.AwayFromZero))
                    : Math.Max(3, (int)Math.Round(upDutyPerSec * clampedDt, MidpointRounding.AwayFromZero));
                double downDutyPerSec = rampDownSeconds > 4
                    ? Math.Clamp(40.0 / rampDownSeconds, 4.0, 9.0)
                    : 10.0;
                int maxDownDutyStep = Math.Max(3, (int)Math.Round(downDutyPerSec * clampedDt, MidpointRounding.AwayFromZero));
                finalDuty = Math.Clamp(
                    finalDuty,
                    Math.Max(minManualDuty, referencePrevDuty - maxDownDutyStep),
                    Math.Min(100, referencePrevDuty + maxUpDutyStep));
            }
        }

        // Uncalibrated EC Auto -> Custom kick-zone guard (e.g., Acer Nitro AN515-58 low-duty spin-up spike).
        if (wasEcAuto && fanCal is not { IsCalibrated: true } && measuredRpm > 0 && finalDuty is >= 1 and <= 14)
        {
            state.AutoExitKickWatchActive = true;
            state.AutoExitBaselineRpm = measuredRpm;
            state.AutoExitBaselineDuty = finalDuty;
            state.AutoExitKickStreak = 0;
        }
        else if (state.AutoExitKickWatchActive)
        {
            if (state.TicksSinceAutoExit > 6 || finalDuty > 18)
            {
                state.AutoExitKickWatchActive = false;
                state.AutoExitKickStreak = 0;
            }
            else if (measuredRpm >= 0 && finalDuty <= 15)
            {
                int expectedUpper = Math.Max(state.AutoExitBaselineRpm, (int)Math.Round(activeTargetRpm));
                bool hugeSingleTickKick = measuredRpm >= expectedUpper + 1200 && finalDuty <= 12;
                bool sustainedKick = measuredRpm >= expectedUpper + 700 && ++state.AutoExitKickStreak >= 2;
                if (hugeSingleTickKick || sustainedKick)
                {
                    int escapedFloor = Math.Clamp(
                        Math.Max(state.RuntimeMinDuty, Math.Max(finalDuty, state.AutoExitBaselineDuty) + 4),
                        12,
                        22);
                    state.RuntimeMinDuty = escapedFloor;
                    state.Integral = 0.0;
                    state.AutoExitKickWatchActive = false;
                    state.AutoExitKickStreak = 0;
                    state.SlopeInversionTriggered = true;
                    piTrimDuty = 0.0;
                    feedforwardDuty = Math.Clamp(feedforwardDuty, state.RuntimeMinDuty, 100.0);
                    finalDuty = Math.Clamp(
                        (int)Math.Round(feedforwardDuty, MidpointRounding.AwayFromZero),
                        state.RuntimeMinDuty,
                        100);
                    AppLogger.Log(
                        $"[FanControl] Auto-exit kick-zone spike detected on {fanLabel} (baseline {state.AutoExitBaselineRpm}, target {activeTargetRpm:F0}, measured {measuredRpm}); locking runtime min duty at {state.RuntimeMinDuty}%.");
                }
                else if (measuredRpm < expectedUpper + 400)
                {
                    state.AutoExitKickStreak = 0;
                }
            }
        }

        int maxDropDestinationDuty = fanCal is { BlackoutMaxDuty: > 0 }
            ? Math.Clamp(fanCal.BlackoutMaxDuty + 1, 1, 15)
            : 9;
        int maxSlopeGuardDuty = fanCal is { BlackoutMaxDuty: > 0 }
            ? Math.Clamp(fanCal.BlackoutMaxDuty + 1, 1, 15)
            : 10;

        if (state.DropWindowActive)
        {
            if (nowMs < state.DropWindowStartMs
                || nowMs > state.DropWindowEndMs
                || state.PreDropSafeDuty > maxSlopeGuardDuty
                || finalDuty >= state.PreDropSafeDuty
                || finalDuty > maxDropDestinationDuty)
            {
                state.DropWindowActive = false;
                state.DropRiseStreak = 0;
            }
            else if (measuredRpm >= 0 && state.PreDropBaselineRpm >= 0)
            {
                if (measuredRpm >= state.PreDropBaselineRpm + 150)
                {
                    if (++state.DropRiseStreak >= 3)
                    {
                        int safeFloor = Math.Clamp(state.PreDropSafeDuty, 1, maxSlopeGuardDuty);
                        state.RuntimeMinDuty = Math.Max(state.RuntimeMinDuty, safeFloor);
                        state.Integral = 0.0;
                        state.DropWindowActive = false;
                        state.DropRiseStreak = 0;
                        state.SlopeInversionTriggered = true;
                        state.PlateauHoldDir = 0;
                        piTrimDuty = 0.0;
                        feedforwardDuty = Math.Clamp(feedforwardDuty, state.RuntimeMinDuty, 100.0);
                        finalDuty = Math.Clamp(
                            (int)Math.Round(feedforwardDuty, MidpointRounding.AwayFromZero),
                            state.RuntimeMinDuty,
                            100);
                        AppLogger.Log(
                            $"[FanControl] Slope inversion detected on {fanLabel}: duty drop from {safeFloor}% sustained RPM {state.PreDropBaselineRpm} -> {measuredRpm} for 3 samples; locking runtime min duty at {state.RuntimeMinDuty}%.");
                    }
                }
                else
                {
                    state.DropRiseStreak = 0;
                    if (measuredRpm <= state.PreDropBaselineRpm - 30
                        && state.PrevManualDuty >= 1
                        && state.PrevManualDuty <= maxSlopeGuardDuty)
                    {
                        state.PreDropSafeDuty = state.PrevManualDuty;
                        state.PreDropBaselineRpm = measuredRpm;
                    }
                }
            }
        }

        if (!state.DropWindowActive
            && !wasEcAuto
            && state.TicksSinceAutoExit >= 3
            && state.PrevMeasuredRpm >= 0
            && state.PrevPrevMeasuredRpm >= 0
            && Math.Abs(state.PrevMeasuredRpm - state.PrevPrevMeasuredRpm) <= 120
            && state.PrevManualDuty >= 1
            && state.PrevManualDuty <= maxSlopeGuardDuty
            && finalDuty <= maxDropDestinationDuty
            && finalDuty < state.PrevManualDuty)
        {
            int baseline = measuredRpm >= 0 ? measuredRpm : state.PrevMeasuredRpm;
            if (baseline >= 0)
            {
                state.DropWindowActive = true;
                state.DropRiseStreak = 0;
                state.PreDropSafeDuty = state.PrevManualDuty;
                state.PreDropBaselineRpm = baseline;
                state.DropWindowStartMs = nowMs;
                state.DropWindowEndMs = nowMs + 5000L;
            }
        }

        state.PrevManualDuty = finalDuty;
        state.PrevPrevMeasuredRpm = state.PrevMeasuredRpm;
        state.PrevMeasuredRpm = measuredRpm;
        return finalDuty;
    }

    public void Reset()
    {
        _stage = null;
        _pendingStage = null;
        _pendingSince = 0;
        _cpuStage = null;
        _gpuStage = null;
        _pendingCpuStage = null;
        _pendingGpuStage = null;
        _pendingCpuSince = 0;
        _pendingGpuSince = 0;
        _smoothedCpuTemp = double.NaN;
        _smoothedGpuTemp = double.NaN;
        _currentSmoothCpuDuty = double.NaN;
        _currentSmoothGpuDuty = double.NaN;
        _lastSmoothMs = 0;

        _hasClosedLoopSample = false;
        _lastClosedLoopMs = 0;
        _cpuTempFilter.Reset();
        _gpuTempFilter.Reset();
        _heldCpuTemp = double.NaN;
        _heldGpuTemp = double.NaN;
        _cpuCoolingActive = false;
        _gpuCoolingActive = false;
        _gpuSharedHeatsinkHot = false;
        _cpuLoop.Reset(resetRuntimeMin: true);
        _gpuLoop.Reset(resetRuntimeMin: true);
        _lastCalibrationSignature = null;

        LastTargetCpuRpm = 0.0;
        LastTargetGpuRpm = 0.0;
        LastFeedforwardCpuDuty = 0.0;
        LastFeedforwardGpuDuty = 0.0;
        LastPiTrimCpuDuty = 0.0;
        LastPiTrimGpuDuty = 0.0;
        _emergencyTriggerStreak = 0;
        EmergencyActive = false;
        LastCpuEcAuto = false;
        LastGpuEcAuto = false;
        LastOverrideReason = FanOverrideReason.Curve;
    }

    /// <summary>
    /// Asymmetric acoustic cross-cooling for shared-heatpipe laptops:
    /// raises the slower fan toward ~78% of the hotter fan's RPM to assist cooling across shared heatpipes,
    /// gently trims the hotter fan (capped at 350 RPM) only when the hot die is safely below its thermal ceiling,
    /// and preserves at least a 200 RPM beat-frequency offset to prevent dual-fan acoustic beating.
    /// </summary>
    public static (double CpuRpm, double GpuRpm) ApplyAcousticFanBalancing(
        double rawCpuRpm,
        double rawGpuRpm,
        int cpuTemp,
        int gpuTemp,
        int minCpuRpm,
        int maxCpuRpm,
        int minGpuRpm,
        int maxGpuRpm)
    {
        const double CrossCoolRatio = 0.78;
        const double MinImbalanceRpm = 500.0;
        const double WakeIdleStartRpm = 2500.0;
        const double WakeIdleFullRpm = 2900.0;
        const double BeatOffsetRpm = 200.0;
        const double MaxHotTrimRpm = 350.0;
        const double TrimPerBoostGain = 0.30;
        const double CpuTrimFadeStartC = 85.0;
        const double CpuTrimSafetyCeilingC = 88.0;
        const double GpuTrimFadeStartC = 79.0;
        const double GpuTrimSafetyCeilingC = 82.0;

        bool cpuHotter = rawCpuRpm >= rawGpuRpm;
        double hotRpm = cpuHotter ? rawCpuRpm : rawGpuRpm;
        double coolRpm = cpuHotter ? rawGpuRpm : rawCpuRpm;
        int minHotRpm = cpuHotter ? minCpuRpm : minGpuRpm;
        int minCoolRpm = cpuHotter ? minGpuRpm : minCpuRpm;
        int maxCoolRpm = cpuHotter ? maxGpuRpm : maxCpuRpm;

        if (hotRpm < minHotRpm || hotRpm - coolRpm < MinImbalanceRpm)
            return (rawCpuRpm, rawGpuRpm);

        double fullCoolTarget = Math.Min(hotRpm * CrossCoolRatio, hotRpm - BeatOffsetRpm);
        fullCoolTarget = Math.Clamp(fullCoolTarget, minCoolRpm, maxCoolRpm);

        double boostedCoolTarget = fullCoolTarget;
        // Keep the cooler fan silent during light/moderate loads when it is at 0 RPM,
        // then smoothly blend it in across WakeIdleStartRpm..WakeIdleFullRpm instead of stepping abruptly.
        if (coolRpm < minCoolRpm)
        {
            if (hotRpm <= WakeIdleStartRpm)
                return (rawCpuRpm, rawGpuRpm);

            double wakeBlend = Math.Clamp(
                (hotRpm - WakeIdleStartRpm) / (WakeIdleFullRpm - WakeIdleStartRpm),
                0.0,
                1.0);
            boostedCoolTarget = minCoolRpm + wakeBlend * Math.Max(0.0, fullCoolTarget - minCoolRpm);
        }

        double newCoolRpm = Math.Max(coolRpm, boostedCoolTarget);
        double boostGain = newCoolRpm - coolRpm;

        double newHotRpm = hotRpm;
        double trimFactor = cpuHotter
            ? (cpuTemp <= CpuTrimFadeStartC
                ? 1.0
                : cpuTemp >= CpuTrimSafetyCeilingC
                    ? 0.0
                    : (CpuTrimSafetyCeilingC - cpuTemp) / (CpuTrimSafetyCeilingC - CpuTrimFadeStartC))
            : (gpuTemp <= 0 || gpuTemp <= GpuTrimFadeStartC
                ? 1.0
                : gpuTemp >= GpuTrimSafetyCeilingC
                    ? 0.0
                    : (GpuTrimSafetyCeilingC - gpuTemp) / (GpuTrimSafetyCeilingC - GpuTrimFadeStartC));

        if (trimFactor > 0.0 && boostGain > 0.0)
        {
            double trim = Math.Min(MaxHotTrimRpm, boostGain * TrimPerBoostGain) * trimFactor;
            double hotFloor = Math.Max(minHotRpm, newCoolRpm + BeatOffsetRpm);
            newHotRpm = Math.Max(hotFloor, hotRpm - trim);
        }

        return cpuHotter ? (newHotRpm, newCoolRpm) : (newCoolRpm, newHotRpm);
    }
}
