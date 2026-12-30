using System;
using System.Threading;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    private static readonly int[] DefaultFanWriteBackoffMs = [200, 500, 1000];

    public string[] FanCurveModeNames => GetSupportedProfileNamesArray();

    /// <summary>
    /// Releases Compal Direct-EC override and only clears <see cref="_directEcOverrideActive"/> when hardware
    /// readback confirms INIT=1 and override bits are cleared — guaranteeing transient mailbox busy failures
    /// are retried on the next tick rather than abandoning a stuck 0-RPM lock.
    /// </summary>
    private bool RestoreDirectEcToAutoLocked()
    {
        bool ok = false;
        try { ok = _hw.RestoreDirectEcFansToAuto(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        _sentDirectEcCpuLevel = null;
        _sentDirectEcGpuLevel = null;
        if (ok)
            _directEcOverrideActive = false;
        return ok;
    }

    private readonly object _fanControlGate = new();
    private readonly FanCurveFollower _fanFollower = new();
    private EcAutoBridgePlanner? _ecAutoBridge = new();
    private FanCurveProfile? _runningFanProfile;
    private byte _runningFanProfileMode = 0xFF;
    // A saved curve is picked up on the next sample, so sampling must go on although no curve is loaded.
    private bool _fanProfileReloadPending;
    private int? _sentCpuFan, _sentGpuFan;
    private bool _sentMaxFanMode, _fanOverrideActive, _autoFanModeApplied, _fanWriteInBackoff, _calibratingFans;
    private bool _fanSnapshotsSubscribed;
    private const int PowerModeReadMissesBeforeRelease = 3;
    private int _powerModeReadMisses;
    // Set from suspend until resume: the firmware owns the fans and nothing here may write them.
    private bool _fansSuspended;
    // Set once at exit and never cleared.
    private bool _fanControlStopped;
    private bool? _fansReleasedForExit;
    private bool FanWritesBlocked => _fansSuspended || _fanControlStopped;
    private CancellationTokenSource? _fanCalibrationCts;
    private bool _quietIdleBaseEngaged;
    private byte _quietIdleBaseMode = 0x01;
    private const long DirectEcZeroWarmGraceMs = 10_000;
    private bool _reapplyFanAfterQuietIdleExit;
    private bool _sentManualZero;
    private bool _sentCpuManualZero;
    private bool _sentGpuManualZero;
    private bool _directEcOverrideActive;
    private byte? _sentDirectEcCpuLevel;
    private byte? _sentDirectEcGpuLevel;
    private bool _directEcZeroRpmAllowed = true;
    private bool _gpuFanStopAllowed = true;
    private const long GpuSleepCooldownMs = 30_000;
    private long? _gpuLastWarmMs;
    private long? _directEcZeroWarmSinceMs;
    private FanCalibrationData? _cachedDirectEcSourceCal;
    private DateTime? _cachedDirectEcSourceCalAtUtc;
    private bool? _cachedDirectEcZeroRpmCapable;
    private FanCalibrationData? _cachedDirectEcLinearCal;
    // Tracks latched Acer WMI fan overrides (Max 0x820009 or Manual 0xC30009) across ResetFanFollower()
    // so switching from Max or WMI thermal fallback back to Direct-EC/Auto always disengages WMI first.
    private bool _wmiFanOverrideLatched;
    private bool _wmiMaxFanLatched;

    public bool IsDirectEcFanControlSupported => _hw.IsDirectEcFanControlSupported;
    public bool IsDirectEcCandidateHardware => _hw.IsDirectEcCandidateHardware;
    public NitroController.Core.Hardware.CompalDirectEcProfile? ActiveDirectEcProfile => _hw.ActiveDirectEcProfile;

    internal int[]? FanWriteBackoffMs { get; set; }
    internal Action<int>? FanRetryWait { get; set; }
    internal Func<DateTime>? FanUtcNow { get; set; }
    internal Func<long>? FanTickMs { get; set; }
    internal Func<FanCalibrationData?>? FanCalibrationProvider { get; set; }
    private DateTime? _nextFanRetryUtc;

    private DateTime? _watchdogCpuDivergeStartUtc;
    private DateTime? _watchdogGpuDivergeStartUtc;
    private DateTime? _lastWatchdogRewriteUtc;
    private double _watchdogCpuRefTargetRpm = double.NaN;
    private double _watchdogGpuRefTargetRpm = double.NaN;
    private OverSpeedAttempt? _lastOverSpeedRewrite;
    private OverSpeedAttempt? _lastOverSpeedReset;
    private DateTime? _directEcZeroCpuLatchStartUtc;
    private DateTime? _directEcZeroGpuLatchStartUtc;
    private DateTime? _hotZeroRpmLockStartUtc;
    private DateTime? _lastHotZeroRpmRecoveryUtc;
    private const double HotZeroRpmKickSeconds = 5.0;
    private DateTime? _hotZeroRpmKickUntilUtc;
    private DateTime? _highTempZeroRpmStallStartUtc;
    private DateTime? _lastHighTempZeroRpmStallUtc;
    private int _directEcConsecutiveWatchdogHits;

    private const int SensorLossFailsafeMisses = 3;
    private int _consecutiveCpuTempMisses;
    private bool _sensorLossFailsafeActive;
    private bool _autoAntiThrottleActive;
    private bool? _dustDefenderSupported;
    private bool _dustDefenderActive;
    private DateTime? _dustDefenderSinceUtc;
    private DateTime _nextDustDefenderCheckUtc;

    private int _lastKnownCpuRpm;
    private int _lastKnownGpuRpm;

    private bool _autoSoftReleaseActive;
    private DateTime _autoSoftReleaseStartUtc;
    private double _autoSoftReleaseCpuRpm;
    private double _autoSoftReleaseGpuRpm;
    private long _autoSoftReleaseLastMs;

    private bool _maxSoftRampActive;
    private DateTime _maxSoftRampStartUtc;
    private double _maxSoftRampCpuRpm;
    private double _maxSoftRampGpuRpm;
    private long _maxSoftRampLastMs;

    private TempSpikeFilter? _autoAtCpuFilter;
    private TempSpikeFilter? _autoAtGpuFilter;
    private double _autoAtCpuRpm = double.NaN;
    private double _autoAtGpuRpm = double.NaN;
    private long _autoAtLastMs;
    private long? _autoAtCpuDescentSinceMs;
    private long? _autoAtGpuDescentSinceMs;

    private DateTime? _overSpeedLatchStartUtc;
    private DateTime? _lastOverSpeedUnlatchUtc;
    private DateTime? _lastHighThermalDemandUtc;
    private bool _ecLatchReliefActive;
    private DateTime? _ecLatchReliefCoolSinceUtc;
    private int _atCpuHist0, _atCpuHist1, _atCpuHist2, _atCpuHistCount;
    private int _atGpuHist0, _atGpuHist1, _atGpuHist2, _atGpuHistCount;

    private int _recentSafePeakCpuTemp;
    private int _recentSafePeakGpuTemp;
    private DateTime _recentSafePeakUtc;
    private DateTime _lastEcContentionNoticeUtc;
    // Bound to the fan window. Volatile, because taking the gate would freeze the window while a fan write is retried.
    private volatile FanOverrideReason _activeFanOverrideReason = FanOverrideReason.Curve;
    private volatile bool _isEcContentionWarningVisible;
    private volatile string _ecContentionWarningText = string.Empty;

    public FanOverrideReason ActiveFanOverrideReason => _activeFanOverrideReason;

    public string ActiveFanOverrideReasonText =>
        NitroController.Frontend.Services.LocalizationService.Translate(FormatOverrideReason(ActiveFanOverrideReason));

    public bool IsEcContentionWarningVisible => _isEcContentionWarningVisible;

    public string EcContentionWarningText =>
        NitroController.Frontend.Services.LocalizationService.Translate(_ecContentionWarningText);

    private void SetActiveFanOverrideReasonLocked(FanOverrideReason reason)
    {
        if (_activeFanOverrideReason == reason) return;
        _activeFanOverrideReason = reason;
        _dispatcher?.BeginInvoke(() =>
        {
            if (_disposed) return;
            OnPropertyChanged(nameof(ActiveFanOverrideReason));
            OnPropertyChanged(nameof(ActiveFanOverrideReasonText));
        });
    }

    private void SetEcContentionWarningLocked(bool visible, string message)
    {
        if (_isEcContentionWarningVisible == visible && string.Equals(_ecContentionWarningText, message, StringComparison.Ordinal))
            return;
        _isEcContentionWarningVisible = visible;
        _ecContentionWarningText = message;
        _dispatcher?.BeginInvoke(() =>
        {
            if (_disposed) return;
            OnPropertyChanged(nameof(IsEcContentionWarningVisible));
            OnPropertyChanged(nameof(EcContentionWarningText));
        });
    }

    public static string FormatOverrideReason(FanOverrideReason reason) => reason switch
    {
        FanOverrideReason.Curve => "Curve",
        FanOverrideReason.AntiThrottle => "Anti-Throttle",
        FanOverrideReason.HardOverride => "Hard Override",
        FanOverrideReason.SharedHeatsink => "Shared Heatsink",
        FanOverrideReason.Emergency => "Thermal Emergency",
        FanOverrideReason.SensorFailsafe => "Sensor Failsafe",
        FanOverrideReason.EcStaleSafe => "EC Contention Safe",
        FanOverrideReason.WarmIdle => "Too Warm for 0 RPM",
        FanOverrideReason.Auto => "Auto",
        FanOverrideReason.Max => "Max",
        _ => reason.ToString()
    };

    public bool IsSensorLossFailsafeActive
    {
        get { lock (_fanControlGate) return _sensorLossFailsafeActive; }
    }

    public bool IsDustDefenderActive
    {
        get { lock (_fanControlGate) return _dustDefenderActive; }
    }

    public event EventHandler<string>? FanNoticeRaised;
    private System.Collections.Generic.List<string>? _deferredFanNotices;

    private void RaiseFanNoticeDeferred(string notice, bool showToast = false)
    {
        if (showToast)
        {
            _dispatcher?.InvokeAsync(() =>
            {
                DiagnosticMessage = notice;
                Views.ModeToastWindow.ShowNotice(notice);
            });
        }

        if (Monitor.IsEntered(_fanControlGate))
        {
            (_deferredFanNotices ??= new()).Add(notice);
            return;
        }

        FanNoticeRaised?.Invoke(this, notice);
    }

    private void FlushDeferredFanNoticesOutsideLock()
    {
        System.Collections.Generic.List<string>? toEmit;
        lock (_fanControlGate)
        {
            if (_deferredFanNotices is null || _deferredFanNotices.Count == 0)
                return;
            toEmit = _deferredFanNotices;
            _deferredFanNotices = null;
        }

        var handler = FanNoticeRaised;
        if (handler is null) return;
        foreach (string notice in toEmit)
        {
            try { handler.Invoke(this, notice); }
            catch (Exception ex) { AppLogger.Error($"[FanControl] FanNoticeRaised handler failed: {ex.Message}"); }
        }
    }

    private bool RequiresFanTemperatures
    {
        get
        {
            lock (_fanControlGate)
            {
                return !_calibratingFans &&
                    (_fanProfileReloadPending
                     || _runningFanProfile?.ControlMode == FanControlMode.Custom
                     || _autoSoftReleaseActive
                     || _maxSoftRampActive
                     || (_runningFanProfile?.ControlMode == FanControlMode.Auto
                         && ((!_autoFanModeApplied && (_fanOverrideActive || _runningFanProfile.RampDownSeconds > 0))
                             || _smartBoost is { IsEnabled: true }
                             || _autoAntiThrottleActive))
                     || (_runningFanProfile?.ControlMode == FanControlMode.Max
                         && !_sentMaxFanMode
                         && _runningFanProfile.RampUpSeconds > 0)
                     || IsFanDiagnosticsLogEnabled
                     || _fanWriteInBackoff
                     || _fanFollower.EmergencyActive);
            }
        }
    }

    private bool _fanGuardDemandActive;
    internal Action<bool>? FanGuardDemandHandler { get; set; }

    internal bool RequiresFanGuard
    {
        get
        {
            lock (_fanControlGate)
            {
                return RequiresFanGuardLocked();
            }
        }
    }

    private bool RequiresFanGuardLocked() =>
        // Fans that could not be released still need the guard, also after Dispose.
        FansHeldLocked()
        || (!_disposed &&
            (_runningFanProfile?.ControlMode == FanControlMode.Custom
             || _runningFanProfile?.ControlMode == FanControlMode.Max
             || _autoAntiThrottleActive
             || _autoSoftReleaseActive
             || _maxSoftRampActive
             || _fanFollower.EmergencyActive));

    private bool FansHeldLocked() =>
        _fanOverrideActive || _wmiFanOverrideLatched || _wmiMaxFanLatched || _directEcOverrideActive;

    private void UpdateFanDemand()
    {
        bool? fanGuardChanged = null;
        lock (_fanControlGate)
        {
            bool required = !_disposed && RequiresFanTemperatures;
            if (required != _fanSnapshotsSubscribed)
            {
                if (required) TelemetryCoordinator.SnapshotAvailable += OnFanSnapshot;
                else TelemetryCoordinator.SnapshotAvailable -= OnFanSnapshot;
                _fanSnapshotsSubscribed = required;
            }
            TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, required);

            bool guardRequired = RequiresFanGuardLocked();
            if (guardRequired != _fanGuardDemandActive)
            {
                _fanGuardDemandActive = guardRequired;
                fanGuardChanged = guardRequired;
            }
        }

        if (fanGuardChanged.HasValue)
            FanGuardDemandHandler?.Invoke(fanGuardChanged.Value);
    }

    private void OnFanSnapshot(TelemetrySnapshot snapshot)
    {
        if (_disposed || !_fanSnapshotsSubscribed)
            return;
        // FanGuard may have returned the fans to Auto during the stall, so nothing sent before it counts any more.
        if (_fanLoopMonitor?.TakeStalled() == true)
        {
            AppLogger.Log("[FanControl] The fan loop runs again after a stall; writing the fans anew.");
            ForgetFanStateAfterFirmwareReset();
        }
        try { ProcessFanCurves(snapshot.ToHardwareTelemetry()); }
        finally { _fanLoopMonitor?.ReportPass(); }
    }

    private readonly FanLoopProgressMonitor? _fanLoopMonitor = new();

    /// <summary>For the FanGuard heartbeat. Takes no lock: a hung hardware call may be holding the fan gate.</summary>
    internal bool IsFanLoopProgressing() => _fanLoopMonitor is null || _fanLoopMonitor.IsProgressing(
        Volatile.Read(ref _fanSnapshotsSubscribed)
            && !Volatile.Read(ref _calibratingFans)
            && !Volatile.Read(ref _fansSuspended)
            && !_disposed,
        Environment.TickCount64);

    private void DisposeFanTelemetry()
    {
        bool stopGuard = false;
        lock (_fanControlGate)
        {
            TelemetryCoordinator.SnapshotAvailable -= OnFanSnapshot;
            _fanSnapshotsSubscribed = false;
            TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, false);
            // While the fans are still held, the release that follows decides about the guard.
            if (_fanGuardDemandActive && !RequiresFanGuardLocked())
            {
                _fanGuardDemandActive = false;
                stopGuard = true;
            }
        }

        if (stopGuard)
            FanGuardDemandHandler?.Invoke(false);
    }

    public int? AppliedCpuFanPercent
    {
        get { lock (_fanControlGate) return !_fanOverrideActive ? null : _sentMaxFanMode ? 100 : _sentCpuFan; }
    }
    public int? AppliedGpuFanPercent
    {
        get { lock (_fanControlGate) return !_fanOverrideActive ? null : _sentMaxFanMode ? 100 : _sentGpuFan; }
    }
    public FanCurveProfile LoadFanProfile(byte mode) => FanCurveStorage.Load(mode);
    public void SaveFanProfile(byte mode, FanCurveProfile profile)
    {
        bool saved = FanCurveStorage.Save(mode, profile);
        lock (_fanControlGate)
        {
            if (_runningFanProfileMode == mode)
            {
                DisengageQuietIdleBaseIfEngaged(mode);
                ResetFanFollower();
                _fanProfileReloadPending = true;
            }
        }
        UpdateFanDemand();
        SyncCoolBoost();
        DiagnosticMessage = saved
            ? $"{ProfileManager.ModeToProfileName(mode)} fan settings saved."
            : $"{ProfileManager.ModeToProfileName(mode)} fan settings could not be saved. The settings file cannot be written.";
    }
    private void ResetAutoAntiThrottleState()
    {
        _autoAntiThrottleActive = false;
        _autoAtCpuFilter?.Reset();
        _autoAtGpuFilter?.Reset();
        _autoAtCpuRpm = double.NaN;
        _autoAtGpuRpm = double.NaN;
        _autoAtLastMs = 0;
        _autoAtCpuDescentSinceMs = null;
        _autoAtGpuDescentSinceMs = null;
    }

    private void ResetAutoSoftReleaseState()
    {
        _autoSoftReleaseActive = false;
        _autoSoftReleaseStartUtc = default;
        _autoSoftReleaseCpuRpm = 0.0;
        _autoSoftReleaseGpuRpm = 0.0;
        _autoSoftReleaseLastMs = 0;
    }

    private void ResetMaxSoftRampState()
    {
        _maxSoftRampActive = false;
        _maxSoftRampStartUtc = default;
        _maxSoftRampCpuRpm = 0.0;
        _maxSoftRampGpuRpm = 0.0;
        _maxSoftRampLastMs = 0;
    }

    private void ResetFanFollower()
    {
        if (_sentManualZero || _sentCpuManualZero || _sentGpuManualZero)
            _hw?.InvalidateFanTargets();
        _fanFollower.Reset();
        _runningFanProfile = null;
        _runningFanProfileMode = 0xFF;
        _fanProfileReloadPending = false;
        _sentCpuFan = _sentGpuFan = null;
        _sentManualZero = false;
        _sentCpuManualZero = false;
        _sentGpuManualZero = false;
        _sentMaxFanMode = false;
        _fanWriteInBackoff = false;
        _nextFanRetryUtc = null;
        _autoFanModeApplied = false;
        ResetAutoAntiThrottleState();
        ResetAutoSoftReleaseState();
        ResetMaxSoftRampState();
        _ecAutoBridge?.Reset();
        _overSpeedLatchStartUtc = null;
        _lastOverSpeedUnlatchUtc = null;
        _lastHighThermalDemandUtc = null;
        _ecLatchReliefActive = false;
        _ecLatchReliefCoolSinceUtc = null;
        _atCpuHist0 = _atCpuHist1 = _atCpuHist2 = _atCpuHistCount = 0;
        _atGpuHist0 = _atGpuHist1 = _atGpuHist2 = _atGpuHistCount = 0;
        _consecutiveCpuTempMisses = 0;
        _sensorLossFailsafeActive = false;
        _directEcZeroRpmAllowed = true;
        _gpuFanStopAllowed = true;
        _gpuLastWarmMs = null;
        _directEcZeroWarmSinceMs = null;
        _cachedDirectEcSourceCal = null;
        _cachedDirectEcSourceCalAtUtc = null;
        _cachedDirectEcZeroRpmCapable = null;
        _cachedDirectEcLinearCal = null;
        ResetWatchdogState();
        // Keep override ownership & _lastKnown*Rpm until hardware successfully returns to Auto.
    }

    private void ResetWatchdogState()
    {
        _watchdogCpuDivergeStartUtc = null;
        _watchdogGpuDivergeStartUtc = null;
        _lastWatchdogRewriteUtc = null;
        _watchdogCpuRefTargetRpm = double.NaN;
        _watchdogGpuRefTargetRpm = double.NaN;
        _lastOverSpeedRewrite = null;
        _lastOverSpeedReset = null;
        _directEcZeroCpuLatchStartUtc = null;
        _directEcZeroGpuLatchStartUtc = null;
        _hotZeroRpmLockStartUtc = null;
        _highTempZeroRpmStallStartUtc = null;
        _directEcConsecutiveWatchdogHits = 0;
    }

    private FanCalibrationData GetOrCreateDirectEcLinearCalibration(FanCalibrationData? cal)
    {
        DateTime? calAtUtc = cal?.CalibratedAtUtc;
        bool zeroRpmCapable = cal?.ManualZeroStopsFans ?? true;
        if (_cachedDirectEcLinearCal != null
            && ReferenceEquals(_cachedDirectEcSourceCal, cal)
            && _cachedDirectEcSourceCalAtUtc == calAtUtc
            && _cachedDirectEcZeroRpmCapable == zeroRpmCapable)
        {
            return _cachedDirectEcLinearCal;
        }

        var linearCal = NitroController.Core.Hardware.CompalDirectEcFanController.CreateLinearCalibration(
            cal,
            zeroRpmCapable: zeroRpmCapable);
        _cachedDirectEcSourceCal = cal;
        _cachedDirectEcSourceCalAtUtc = calAtUtc;
        _cachedDirectEcZeroRpmCapable = zeroRpmCapable;
        _cachedDirectEcLinearCal = linearCal;
        return linearCal;
    }

    private bool ExecuteFanWriteWithRetry(Func<bool> writeAction)
    {
        if (writeAction())
            return true;

        int[] backoffs = FanWriteBackoffMs ?? DefaultFanWriteBackoffMs;
        Action<int> wait = FanRetryWait ?? Thread.Sleep;
        for (int i = 0; i < backoffs.Length; i++)
        {
            int delayMs = backoffs[i];
            if (delayMs > 0)
                wait(delayMs);
            if (_disposed)
                return false;
            _hw.InvalidateFanTargets();
            if (writeAction())
                return true;
        }
        return false;
    }

    private FanCalibrationData? ResolveFanCalibration()
    {
        if (FanCalibrationProvider != null)
            return FanCalibrationProvider();
        try
        {
            return ConfigurationService.Instance.GetCurrent().Fans.Calibration;
        }
        catch
        {
            return null;
        }
    }

    private void DisengageQuietIdleBaseIfEngaged(byte mode)
    {
        if (!_quietIdleBaseEngaged)
            return;

        byte restoreMode = mode is 0x00 or 0x01 or 0x04 or 0x05 or 0x06 ? mode : _runningFanProfileMode;
        if (restoreMode is not (0x00 or 0x01 or 0x04 or 0x05 or 0x06))
            restoreMode = 0x01;

        if (_hw.SetQuietIdleBase(false, restoreMode))
        {
            _quietIdleBaseEngaged = false;
            _quietIdleBaseMode = 0x01;
            _ecLatchReliefActive = false;
            _ecLatchReliefCoolSinceUtc = null;
        }
        else
            AppLogger.Log($"[SafeQuietIdle] Failed to restore native power mode 0x{restoreMode:X2}; will retry.");
    }

    private void ProcessFanCurves(HardwareTelemetry telemetry)
    {
        if (_disposed) return;
        try
        {
            ProcessFanCurvesCore(telemetry);
        }
        finally
        {
            FlushDeferredFanNoticesOutsideLock();
        }
    }

    private void ProcessFanCurvesCore(HardwareTelemetry telemetry)
    {
        if (_disposed) return;
        lock (_fanControlGate)
        {
            if (_disposed || _calibratingFans || FanWritesBlocked) return;
            DateTime nowUtc = (FanUtcNow ?? (() => DateTime.UtcNow))();
            long nowMs = (FanTickMs ?? (() => Environment.TickCount64))();

            if (telemetry.CpuRpm > 0)
                _lastKnownCpuRpm = telemetry.CpuRpm;
            if (telemetry.GpuRpm > 0)
                _lastKnownGpuRpm = telemetry.GpuRpm;

            // Mode changes already invalidate this profile through the mode event/apply paths.
            // Avoid another ACPI query on every telemetry sample.
            byte mode = _runningFanProfileMode;
            if (_runningFanProfile == null && !_hw.TryGetPowerMode(out mode))
            {
                // Without the mode there is no curve, and none of the guards below run for the level still in effect.
                if (++_powerModeReadMisses >= PowerModeReadMissesBeforeRelease && FansHeldLocked())
                {
                    if (_powerModeReadMisses == PowerModeReadMissesBeforeRelease)
                        AppLogger.Log("[FanControl] The power mode cannot be read; returning the fans to Auto until it can.");
                    ReleaseCustomFans();
                }
                return;
            }
            _powerModeReadMisses = 0;
            if (_runningFanProfileMode != mode || _runningFanProfile == null)
            {
                byte prevMode = _runningFanProfileMode;
                if (_quietIdleBaseEngaged)
                {
                    if (prevMode != 0xFF && prevMode != mode)
                    {
                        if (_hw.SetQuietIdleBase(false, mode))
                        {
                            _quietIdleBaseEngaged = false;
                            _quietIdleBaseMode = 0x01;
                        }
                    }
                    else
                    {
                        DisengageQuietIdleBaseIfEngaged(mode);
                    }
                }
                ResetFanFollower();
                _runningFanProfile = FanCurveStorage.Load(mode);
                _runningFanProfileMode = mode;
                _hw.InvalidateFanTargets();
            }

            FanCalibrationData? cal = ResolveFanCalibration();

            int gpuTemp = telemetry.GpuTemp is > 0 and <= 125 ? telemetry.GpuTemp : 0;
            bool hasValidTemp = FanCurveProfile.ValidTemperatures(telemetry.CpuTemp, telemetry.GpuTemp);
            bool emergencyBypass = _fanFollower.EmergencyActive
                || (hasValidTemp && (telemetry.CpuTemp >= FanCurveFollower.CriticalEmergencyCpuTempC
                    || (gpuTemp > 0 && gpuTemp >= FanCurveFollower.CriticalEmergencyGpuTempC)));

            if (_nextFanRetryUtc.HasValue)
            {
                if (!emergencyBypass && nowUtc < _nextFanRetryUtc.Value)
                {
                    LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                    return;
                }
                _nextFanRetryUtc = null;
                _hw.InvalidateFanTargets();
            }

            if (!emergencyBypass && UpdateDustDefenderLock(nowUtc))
            {
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }

            if (hasValidTemp)
            {
                _consecutiveCpuTempMisses = 0;
                if (_sensorLossFailsafeActive)
                {
                    _sensorLossFailsafeActive = false;
                    _hw.InvalidateFanTargets();
                    _fanFollower.Reset();
                    _autoFanModeApplied = false;
                    _autoAntiThrottleActive = false;
                    AppLogger.Log("[FanControl] CPU temperature sensor recovered; resuming software fan control.");
                }
            }
            else if (_runningFanProfile.ControlMode == FanControlMode.Custom || _autoAntiThrottleActive)
            {
                if (++_consecutiveCpuTempMisses >= SensorLossFailsafeMisses && !_sensorLossFailsafeActive)
                {
                    EngageSensorLossFailsafe(mode, nowUtc);
                    LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                    return;
                }
            }

            if (_sensorLossFailsafeActive)
            {
                SetActiveFanOverrideReasonLocked(FanOverrideReason.SensorFailsafe);
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }

            // Track recent peak temperatures over a 12s sliding window so EC contention/stalls
            // never leave fans stuck at an outdated low temperature.
            if (hasValidTemp)
            {
                if (_recentSafePeakUtc == default || (nowUtc - _recentSafePeakUtc).TotalSeconds >= 12.0)
                {
                    _recentSafePeakCpuTemp = telemetry.CpuTemp;
                    _recentSafePeakGpuTemp = gpuTemp;
                    _recentSafePeakUtc = nowUtc;
                }
                else
                {
                    if (telemetry.CpuTemp >= _recentSafePeakCpuTemp)
                    {
                        _recentSafePeakCpuTemp = telemetry.CpuTemp;
                        _recentSafePeakUtc = nowUtc;
                    }
                    if (gpuTemp >= _recentSafePeakGpuTemp)
                        _recentSafePeakGpuTemp = gpuTemp;
                }
            }

            double ecLatencyMs = _hw.LastEcSensorLatencyMs;
            bool ecContention = _hw.IsEcContentionActive || ecLatencyMs >= NitroController.Helpers.WmiController.SlowEcContentionThresholdMs;
            int effectiveCpuInputTemp = telemetry.CpuTemp;
            int effectiveGpuInputTemp = gpuTemp;
            if (ecContention)
            {
                var runningTools = NitroController.Core.Diagnostics.ExternalMonitorDetector.GetRunningTools();
                string toolList = runningTools.Count > 0 ? string.Join(", ", runningTools) : "HWiNFO64 / EC poll";
                string warning = $"External EC sensor conflict detected ({toolList}, {ecLatencyMs:F0} ms).";
                SetEcContentionWarningLocked(true, warning);
                if (_lastEcContentionNoticeUtc == default || (nowUtc - _lastEcContentionNoticeUtc).TotalSeconds >= 60.0)
                {
                    _lastEcContentionNoticeUtc = nowUtc;
                    AppLogger.Error($"[FanControl] {warning}");
                    RaiseFanNoticeDeferred(warning);
                }

                if (_recentSafePeakUtc != default && (nowUtc - _recentSafePeakUtc).TotalSeconds <= 15.0)
                {
                    if (_recentSafePeakCpuTemp > effectiveCpuInputTemp)
                        effectiveCpuInputTemp = _recentSafePeakCpuTemp;
                    if (_recentSafePeakGpuTemp > effectiveGpuInputTemp)
                        effectiveGpuInputTemp = _recentSafePeakGpuTemp;
                }
            }
            else if (ecLatencyMs < 500.0)
            {
                SetEcContentionWarningLocked(false, string.Empty);
            }

            if (hasValidTemp)
            {
                // Unconditional hot zero-RPM safety guard: regardless of Auto/Custom/Direct-EC state
                // or whether _directEcOverrideActive is tracked (e.g. orphaned INIT=0 from a prior crash/restart),
                // never allow fans to remain stalled at 0 RPM under high load (CPU >= 72C or GPU >= 68C).
                bool cpuHotZero = telemetry.CpuTemp >= 72 && telemetry.CpuRpm == 0;
                bool gpuHotZero = gpuTemp >= 68 && telemetry.GpuRpm == 0;
                bool handledByCustomHighTempStallWatchdog = _runningFanProfile.ControlMode == FanControlMode.Custom
                    && ((telemetry.CpuTemp >= 82 && telemetry.CpuRpm == 0)
                        || (gpuTemp >= 78 && telemetry.GpuRpm == 0));
                if (!handledByCustomHighTempStallWatchdog && (cpuHotZero || gpuHotZero))
                {
                    _hotZeroRpmLockStartUtc ??= nowUtc;
                    bool urgent = telemetry.CpuTemp >= 85 || gpuTemp >= 80;
                    double elapsedSec = (nowUtc - _hotZeroRpmLockStartUtc.Value).TotalSeconds;
                    // Allow >= 2.0s (urgent) / >= 4.0s (moderate) so a fan that was legitimately in 0-RPM idle
                    // and just commanded to spin up on this sample has time to report non-zero tachometer RPM.
                    double requiredStallSec = urgent ? 2.0 : 4.0;
                    bool customWatchdogCooldownActive = _runningFanProfile.ControlMode == FanControlMode.Custom
                        && _lastHighTempZeroRpmStallUtc.HasValue
                        && (nowUtc - _lastHighTempZeroRpmStallUtc.Value).TotalSeconds is >= 0.0 and < 10.0;
                    bool cooldownReady = !customWatchdogCooldownActive
                        && (!_lastHotZeroRpmRecoveryUtc.HasValue
                            || (nowUtc - _lastHotZeroRpmRecoveryUtc.Value).TotalSeconds >= 4.0);
                    if (elapsedSec >= requiredStallSec && cooldownReady)
                    {
                        _lastHotZeroRpmRecoveryUtc = nowUtc;
                        AppLogger.Error(
                            $"[FanSafety] Hot 0-RPM stall detected (CPU={telemetry.CpuTemp}°C/{telemetry.CpuRpm} RPM, GPU={gpuTemp}°C/{telemetry.GpuRpm} RPM); forcing Direct-EC unlock + active cooling.");
                        RestoreDirectEcToAutoLocked();
                        _hw.InvalidateFanTargets();
                        _sentCpuFan = null;
                        _sentGpuFan = null;
                        _sentManualZero = false;
                        _sentCpuManualZero = false;
                        _sentGpuManualZero = false;
                        _autoFanModeApplied = false;
                        _sentMaxFanMode = false; // Max is given up below, so it has to be sent again.
                        _nextFanRetryUtc = null;

                        if (urgent)
                        {
                            // Immediately command high cooling via WMI after releasing any Direct-EC lock.
                            try { _hw.SetFanMode(0, 0); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                            try { _hw.SetFanSpeeds(90, 90); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                            _sentCpuFan = 90;
                            _sentGpuFan = 90;
                            _wmiFanOverrideLatched = true;
                            _fanOverrideActive = true;
                            _hotZeroRpmKickUntilUtc = nowUtc.AddSeconds(HotZeroRpmKickSeconds);
                            UpdateFanDemand();
                        }
                        else
                        {
                            try { _hw.SetFanMode(0, 0); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                        }
                    }
                }
                else
                {
                    _hotZeroRpmLockStartUtc = null;
                }
            }

            ThermalLimits limits = _hw.GetThermalLimits();

            if (_runningFanProfile.ControlMode == FanControlMode.Auto)
            {
                _highTempZeroRpmStallStartUtc = null;
                DisengageQuietIdleBaseIfEngaged(mode);
                ResetMaxSoftRampState();

                if (hasValidTemp)
                {
                    bool wasEmergency = _fanFollower.EmergencyActive;
                    _fanFollower.UpdateEmergencyState(telemetry.CpuTemp, gpuTemp);
                    if (wasEmergency != _fanFollower.EmergencyActive)
                        UpdateFanDemand();
                }

                // Smart Boost holds Direct-EC levels over many samples; anything else here needs EC Auto.
                bool smartBoostHoldsDirectEc = hasValidTemp
                    && _autoAntiThrottleActive
                    && !_fanFollower.EmergencyActive
                    && _smartBoost is { IsEnabled: true };
                if (_directEcOverrideActive && !smartBoostHoldsDirectEc)
                    RestoreDirectEcToAutoLocked();

                if (_fanFollower.EmergencyActive)
                {
                    ResetAutoAntiThrottleState();
                    ResetAutoSoftReleaseState();
                    if (_sentCpuFan != 100 || _sentGpuFan != 100)
                    {
                        if (_sentManualZero || _sentCpuManualZero || _sentGpuManualZero)
                            _hw.InvalidateFanTargets();
                        _fanOverrideActive = true;
                        if (ExecuteFanWriteWithRetry(() => _hw.SetFanSpeeds(100, 100)))
                        {
                            if (_fanWriteInBackoff)
                                AppLogger.Log("[FanControl] Recovered Emergency fan override after backoff.");
                            _fanWriteInBackoff = false;
                            _sentCpuFan = 100;
                            _sentGpuFan = 100;
                            _sentManualZero = false;
                            _sentCpuManualZero = false;
                            _sentGpuManualZero = false;
                            _fanOverrideActive = true;
                            _wmiFanOverrideLatched = true;
                            _wmiMaxFanLatched = false;
                            _autoFanModeApplied = _sentMaxFanMode = false;
                            UpdateFanDemand();
                        }
                        else
                        {
                            FanWriteFailed(nowUtc);
                        }
                    }
                    LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                    return;
                }

                if (hasValidTemp && _smartBoost is { IsEnabled: true })
                {
                    if (TryStepSmoothAutoAntiThrottle(telemetry, gpuTemp, limits, cal, nowUtc, nowMs, mode))
                    {
                        LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                        return;
                    }
                    if (_directEcOverrideActive)
                        RestoreDirectEcToAutoLocked();
                }
                else
                {
                    ResetAutoAntiThrottleState();
                }

                // Auto would take back the speed that gets a stalled fan turning again.
                if (_hotZeroRpmKickUntilUtc is DateTime kickUntil)
                {
                    if (nowUtc < kickUntil)
                    {
                        LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                        return;
                    }
                    _hotZeroRpmKickUntilUtc = null;
                }

                if (!_autoFanModeApplied)
                {
                    bool alreadyResetToAuto = false;
                    if (_wmiMaxFanLatched)
                    {
                        // Disengage sticky Acer EC Max latch (0x820009) before soft-release or Auto transition.
                        _hw.InvalidateFanTargets();
                        if (_hw.SetFanMode(0, 0))
                        {
                            _wmiMaxFanLatched = false;
                            _wmiFanOverrideLatched = false;
                            alreadyResetToAuto = true;
                            if (_fanOverrideActive && _runningFanProfile.RampDownSeconds > 0)
                                (FanRetryWait ?? Thread.Sleep)(150);
                        }
                    }

                    if (TryStepAutoSoftRelease(telemetry, cal, nowUtc, nowMs))
                    {
                        LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                        return;
                    }

                    if (!alreadyResetToAuto)
                    {
                        if (_sentManualZero || _sentCpuManualZero || _sentGpuManualZero)
                            _hw.InvalidateFanTargets();
                        if (!ExecuteFanWriteWithRetry(() => _hw.SetFanMode(0, 0)))
                        {
                            FanWriteFailed(nowUtc);
                            LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                            return;
                        }
                    }
                    if (_fanWriteInBackoff)
                        AppLogger.Log("[FanControl] Recovered Auto fan mode after backoff.");
                    _fanWriteInBackoff = false;
                    _fanOverrideActive = false;
                    _wmiFanOverrideLatched = false;
                    _wmiMaxFanLatched = false;
                    _autoFanModeApplied = true;
                    _sentCpuFan = _sentGpuFan = null;
                    _sentManualZero = false;
                    _sentCpuManualZero = false;
                    _sentGpuManualZero = false;
                    ResetAutoSoftReleaseState();
                    UpdateFanDemand();
                }
                else if (_fanWriteInBackoff)
                {
                    _fanWriteInBackoff = false;
                    UpdateFanDemand();
                }
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }
            if (_runningFanProfile.ControlMode == FanControlMode.Max)
            {
                _highTempZeroRpmStallStartUtc = null;
                DisengageQuietIdleBaseIfEngaged(mode);
                ResetAutoAntiThrottleState();
                ResetAutoSoftReleaseState();
                if (_directEcOverrideActive)
                {
                    RestoreDirectEcToAutoLocked();
                }

                if (hasValidTemp)
                    _fanFollower.UpdateEmergencyState(telemetry.CpuTemp, gpuTemp);

                if (!_sentMaxFanMode)
                {
                    if (!_fanFollower.EmergencyActive && TryStepMaxSoftRamp(telemetry, cal, nowUtc, nowMs))
                    {
                        LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                        return;
                    }

                    ResetMaxSoftRampState();
                    if (_sentManualZero || _sentCpuManualZero || _sentGpuManualZero)
                        _hw.InvalidateFanTargets();
                    _fanOverrideActive = true;
                    if (ExecuteFanWriteWithRetry(() => _hw.SetFanMode(1, 1)))
                    {
                        if (_fanWriteInBackoff)
                            AppLogger.Log("[FanControl] Recovered Max fan mode after backoff.");
                        _fanWriteInBackoff = false;
                        _sentMaxFanMode = _fanOverrideActive = true;
                        _wmiFanOverrideLatched = true;
                        _wmiMaxFanLatched = true;
                        _directEcOverrideActive = false;
                        _sentDirectEcCpuLevel = null;
                        _sentDirectEcGpuLevel = null;
                        _autoFanModeApplied = false;
                        _sentCpuFan = _sentGpuFan = null;
                        _sentManualZero = false;
                        _sentCpuManualZero = false;
                        _sentGpuManualZero = false;
                        UpdateFanDemand();
                    }
                    else
                    {
                        FanWriteFailed(nowUtc);
                    }
                }
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }
            ResetAutoSoftReleaseState();
            ResetMaxSoftRampState();

            if (!hasValidTemp) return;

            if (EvaluateHighTempZeroRpmStall(nowUtc, telemetry.CpuTemp, gpuTemp, telemetry.CpuRpm, telemetry.GpuRpm))
            {
                AppLogger.Error(
                    $"[FanWatchdog] High-temp 0 RPM stall detected (CPU={telemetry.CpuTemp}°C/{telemetry.CpuRpm} RPM, GPU={gpuTemp}°C/{telemetry.GpuRpm} RPM); resetting EC to Auto and invalidating fan targets.");
                if (_directEcOverrideActive)
                    RestoreDirectEcToAutoLocked();
                try { _hw.SetFanMode(0, 0); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                _hw.InvalidateFanTargets();
                try
                {
                    string fanModeOverride = ConfigurationService.Instance.GetCurrent().Fans.FirmwareFanModeOverride;
                    if (NitroController.Core.Hardware.AcerFirmwareProfile.ParseOverride(fanModeOverride) == NitroController.Core.Hardware.FirmwareFanControlStyle.Auto)
                        _hw.EnableRuntimeFixedFanSpeeds($"high-temp 0 RPM stall at CPU={telemetry.CpuTemp}°C/GPU={gpuTemp}°C");
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
                _sentCpuFan = null;
                _sentGpuFan = null;
                _sentManualZero = false;
                _sentCpuManualZero = false;
                _sentGpuManualZero = false;
                _wmiFanOverrideLatched = false;
                _wmiMaxFanLatched = false;
                _autoFanModeApplied = false;
                _nextFanRetryUtc = null;
                _lastHighTempZeroRpmStallUtc = nowUtc;
                _highTempZeroRpmStallStartUtc = null;
                _hotZeroRpmLockStartUtc = null;
                _lastHotZeroRpmRecoveryUtc = nowUtc;
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }

            bool useCustomSpikeFilter = _runningFanProfile.RampUpSeconds > 0;
            int atMedianCpu = useCustomSpikeFilter
                ? FanCurveFollower.PushMedian3(effectiveCpuInputTemp, ref _atCpuHist0, ref _atCpuHist1, ref _atCpuHist2, ref _atCpuHistCount)
                : effectiveCpuInputTemp;
            int atMedianGpu;
            if (effectiveGpuInputTemp > 0)
            {
                atMedianGpu = useCustomSpikeFilter
                    ? FanCurveFollower.PushMedian3(effectiveGpuInputTemp, ref _atGpuHist0, ref _atGpuHist1, ref _atGpuHist2, ref _atGpuHistCount)
                    : effectiveGpuInputTemp;
            }
            else
            {
                _atGpuHistCount = 0;
                atMedianGpu = 0;
            }

            int antiThrottleCpuTemp = effectiveCpuInputTemp >= FanCurveFollower.CriticalEmergencyCpuTempC
                ? effectiveCpuInputTemp
                : atMedianCpu;
            int antiThrottleGpuTemp = effectiveGpuInputTemp > 0 && effectiveGpuInputTemp >= FanCurveFollower.CriticalEmergencyGpuTempC
                ? effectiveGpuInputTemp
                : atMedianGpu;

            bool useDirectEc = _runningFanProfile.UseDirectEcFanControl && _hw.IsDirectEcFanControlSupported;
            var followerCal = useDirectEc
                ? GetOrCreateDirectEcLinearCalibration(cal)
                : cal;

            int smartBoostCpuFloor = 0;
            int smartBoostGpuFloor = 0;
            if (_smartBoost is { IsEnabled: true })
            {
                int minCpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, followerCal?.Cpu, useDirectEc);
                int maxCpuRpm = FanCurveProfile.GetMaxRpm(gpu: false, followerCal);
                int minGpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, followerCal?.Gpu, useDirectEc);
                int maxGpuRpm = FanCurveProfile.GetMaxRpm(gpu: true, followerCal);
                int tierFloorThresholdC = Math.Clamp(limits.CpuLimitC - (limits.CpuLimitC < 90 ? 4 : 8), 65, 92);
                double tierFloorScale = mode switch
                {
                    0x00 or 0x06 => 0.55, // Quiet / Eco: gentle ceiling
                    0x01 => 0.70,         // Balanced
                    _ => 0.80             // Performance / Turbo
                };
                int dynamicTierFloorRpm = Math.Max(minCpuRpm, (int)Math.Round(maxCpuRpm * tierFloorScale, MidpointRounding.AwayFromZero));
                int tierFloor = _smartBoost.CurrentTier >= 2 && antiThrottleCpuTemp >= tierFloorThresholdC
                    ? Math.Min(dynamicTierFloorRpm, maxCpuRpm)
                    : 0;
                bool applyProchotOffset = false;
                try { applyProchotOffset = ConfigurationService.Instance.GetCurrent().Tuning.ApplyProchotOffset; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                smartBoostCpuFloor = Math.Max(tierFloor, AntiThrottlePolicy.ComputeCustomCpuTargetRpmFloor(
                    antiThrottleCpuTemp, limits.CpuLimitC, minCpuRpm, maxCpuRpm, applyProchotOffset: applyProchotOffset));
                smartBoostGpuFloor = AntiThrottlePolicy.ComputeGpuTargetRpmFloor(antiThrottleGpuTemp, limits.GpuLimitC, minGpuRpm, maxGpuRpm);
            }

            var (cpu, gpu, _) = _fanFollower.EvaluateClosedLoop(
                effectiveCpuInputTemp,
                effectiveGpuInputTemp,
                telemetry.CpuRpm,
                telemetry.GpuRpm,
                _runningFanProfile,
                followerCal,
                nowMs,
                minCpuRpmFloorOverride: smartBoostCpuFloor,
                minGpuRpmFloorOverride: smartBoostGpuFloor,
                thermalLimits: limits,
                useDirectEc: useDirectEc);

            SetActiveFanOverrideReasonLocked(ecContention && _fanFollower.LastOverrideReason == FanOverrideReason.Curve
                ? FanOverrideReason.EcStaleSafe
                : _fanFollower.LastOverrideReason);

            bool bothFansEcAuto = !useDirectEc
                && _runningFanProfile.SafeQuietIdleBase
                && _runningFanProfile.UseEcAutoBelowMin
                && !_fanFollower.EmergencyActive
                && _fanFollower.LastCpuEcAuto
                && _fanFollower.LastGpuEcAuto
                && cpu == 0
                && gpu == 0;

            byte idleEcMode = cal is { IsCalibrated: true, HasIdleProbeData: true }
                ? cal.RecommendedIdleEcMode
                : (byte)0x01;
            if (idleEcMode is not (0x00 or 0x01 or 0x06))
                idleEcMode = 0x01;

            int hardOverrideCpuC = limits.EffectiveHardOverrideCpuTempC;
            int hardOverrideGpuC = limits.EffectiveHardOverrideGpuTempC;
            int effHardCpuTemp = useCustomSpikeFilter && _fanFollower.LastMedianCpuTemp > 0
                ? _fanFollower.LastMedianCpuTemp
                : telemetry.CpuTemp;
            int effHardGpuTemp = useCustomSpikeFilter && gpuTemp > 0 && _fanFollower.LastMedianGpuTemp > 0
                ? _fanFollower.LastMedianGpuTemp
                : gpuTemp;
            bool thermalHardDemand = _fanFollower.EmergencyActive
                || effHardCpuTemp >= hardOverrideCpuC
                || (effHardGpuTemp > 0 && effHardGpuTemp >= hardOverrideGpuC);
            bool highThermalDemand = thermalHardDemand
                || telemetry.CpuTemp >= hardOverrideCpuC
                || (gpuTemp > 0 && gpuTemp >= hardOverrideGpuC)
                || _fanFollower.LastTargetCpuRpm >= 5700.0
                || _fanFollower.LastTargetGpuRpm >= 5700.0;
            if (thermalHardDemand
                || telemetry.CpuTemp >= hardOverrideCpuC
                || (gpuTemp > 0 && gpuTemp >= hardOverrideGpuC))
                _lastHighThermalDemandUtc = nowUtc;

            if (_ecLatchReliefActive)
            {
                if (mode is not (0x04 or 0x05)
                    || !_runningFanProfile.SafeQuietIdleBase
                    || highThermalDemand
                    || gpuTemp >= 60
                    || effHardGpuTemp >= 60)
                {
                    _ecLatchReliefActive = false;
                    _ecLatchReliefCoolSinceUtc = null;
                }
                else if (telemetry.CpuTemp <= 66 && (gpuTemp <= 0 || gpuTemp <= 56))
                {
                    _ecLatchReliefCoolSinceUtc ??= nowUtc;
                    if ((nowUtc - _ecLatchReliefCoolSinceUtc.Value).TotalSeconds >= 10.0)
                    {
                        _ecLatchReliefActive = false;
                        _ecLatchReliefCoolSinceUtc = null;
                    }
                }
                else
                {
                    _ecLatchReliefCoolSinceUtc = null;
                }
            }

            bool quietIdleStateChanged = false;
            if (useDirectEc)
            {
                _ecLatchReliefActive = false;
                _ecLatchReliefCoolSinceUtc = null;
                _ecAutoBridge?.Reset();
                if (_quietIdleBaseEngaged)
                {
                    DisengageQuietIdleBaseIfEngaged(mode);
                    quietIdleStateChanged = !_quietIdleBaseEngaged;
                }
            }
            else if (bothFansEcAuto && mode is 0x01 or 0x04 or 0x05)
            {
                int? cpuKnee = _runningFanProfile.CpuPoints is { Count: > 0 }
                    ? FanCurveFollower.GetFirstNonZeroPointTemp(_runningFanProfile.CpuPoints)
                    : null;
                int? gpuKnee = _runningFanProfile.GpuPoints is { Count: > 0 }
                    ? FanCurveFollower.GetFirstNonZeroPointTemp(_runningFanProfile.GpuPoints)
                    : null;
                if (!cpuKnee.HasValue && !gpuKnee.HasValue && _runningFanProfile.Stages is { Length: > 0 })
                {
                    var (mCpu, mGpu) = FanCurveProfile.MigrateFromLegacyStages(_runningFanProfile.Stages, cal);
                    cpuKnee = FanCurveFollower.GetFirstNonZeroPointTemp(mCpu);
                    gpuKnee = FanCurveFollower.GetFirstNonZeroPointTemp(mGpu);
                }

                int bridgeCpuTemp = useCustomSpikeFilter && _fanFollower.LastMedianCpuTemp > 0
                    ? _fanFollower.LastMedianCpuTemp
                    : telemetry.CpuTemp;
                int bridgeGpuTemp = useCustomSpikeFilter && gpuTemp > 0 && _fanFollower.LastMedianGpuTemp > 0
                    ? _fanFollower.LastMedianGpuTemp
                    : gpuTemp;

                byte? targetIdleBase = (_ecAutoBridge ??= new EcAutoBridgePlanner()).Evaluate(
                    mode,
                    idleEcMode,
                    bridgeCpuTemp,
                    bridgeGpuTemp,
                    cpuKnee,
                    gpuKnee,
                    _runningFanProfile.CooldownDwellSeconds,
                    _runningFanProfile.RampDownSeconds,
                    nowMs,
                    allowNativeBridge: !_ecLatchReliefActive);

                if (targetIdleBase is byte baseMode)
                {
                    if ((!_quietIdleBaseEngaged || _quietIdleBaseMode != baseMode)
                        && _hw.SetQuietIdleBase(true, mode, baseMode))
                    {
                        _quietIdleBaseEngaged = true;
                        _quietIdleBaseMode = baseMode;
                        quietIdleStateChanged = true;
                    }
                }
                else if (_quietIdleBaseEngaged)
                {
                    DisengageQuietIdleBaseIfEngaged(mode);
                    quietIdleStateChanged = !_quietIdleBaseEngaged;
                }
            }
            else
            {
                if (!bothFansEcAuto)
                {
                    if (_ecLatchReliefActive)
                        (_ecAutoBridge ??= new EcAutoBridgePlanner()).SeedFromBalancedLatchRelief();
                    else
                        (_ecAutoBridge ??= new EcAutoBridgePlanner()).SeedFromManualExit(nowMs);
                }
                else
                {
                    _ecAutoBridge?.Reset();
                }

                if (_quietIdleBaseEngaged && !_ecLatchReliefActive)
                {
                    DisengageQuietIdleBaseIfEngaged(mode);
                    quietIdleStateChanged = !_quietIdleBaseEngaged;
                }
            }

            // The GPU fan may stay off while only the CPU is warm. The heatpipes are shared, so a hot CPU still starts it.
            int stopCpuTemp = useCustomSpikeFilter && _fanFollower.LastMedianCpuTemp > 0 ? _fanFollower.LastMedianCpuTemp : telemetry.CpuTemp;
            int stopGpuTemp = useCustomSpikeFilter && gpuTemp > 0 && _fanFollower.LastMedianGpuTemp > 0 ? _fanFollower.LastMedianGpuTemp : gpuTemp;
            // A GPU that falls asleep gives no temperature, but it is still as warm as it just was.
            if (stopGpuTemp > 54) _gpuLastWarmMs = nowMs;
            bool gpuCool = stopGpuTemp > 0
                ? stopGpuTemp <= 54
                : _gpuLastWarmMs is not long warmAt || nowMs - warmAt >= GpuSleepCooldownMs;
            if (stopCpuTemp >= 78 || telemetry.CpuTemp >= 90 || stopGpuTemp >= 58 || gpuTemp >= 70)
                _gpuFanStopAllowed = false;
            else if (stopCpuTemp is > 0 and <= 72 && telemetry.CpuTemp <= 76 && gpuCool)
                _gpuFanStopAllowed = true;
            bool gpuFanMayStop = _runningFanProfile.AllowZeroRpmSilentIdle
                && _runningFanProfile.UseEcAutoBelowMin
                && !_fanFollower.EmergencyActive
                && stopCpuTemp > 0
                && _gpuFanStopAllowed;

            // Opt-in 80-step Direct-EC PWM path (verified Compal AN515-58 EC 2.12 only; thermal/exit/suspend guarded).
            if (useDirectEc)
            {
                bool directEcThermalEmergency = _fanFollower.EmergencyActive
                    || effectiveCpuInputTemp >= NitroController.Core.Hardware.CompalDirectEcFanController.EmergencyCpuTempC
                    || (effectiveGpuInputTemp > 0 && effectiveGpuInputTemp >= limits.EffectiveHardOverrideGpuTempC);

                if (directEcThermalEmergency)
                {
                    // Always release Direct-EC INIT=0 unconditionally on thermal emergency,
                    // even if _directEcOverrideActive was false after a restart or mode glitch.
                    AppLogger.Log($"[DirectEC] Thermal emergency guard (CPU {telemetry.CpuTemp}°C, GPU {gpuTemp}°C); restoring EC Auto unconditionally.");
                    RestoreDirectEcToAutoLocked();
                    _hw.InvalidateFanTargets();
                    // Fall through to standard WMI emergency cooling path below.
                }
                else
                {
                    int directCpuTemp = useCustomSpikeFilter && _fanFollower.LastMedianCpuTemp > 0
                        ? _fanFollower.LastMedianCpuTemp
                        : telemetry.CpuTemp;
                    int directGpuTemp = useCustomSpikeFilter && gpuTemp > 0 && _fanFollower.LastMedianGpuTemp > 0
                        ? _fanFollower.LastMedianGpuTemp
                        : gpuTemp;

                    // Opening a program warms the CPU for a few seconds, which the heatsink takes without a fan.
                    // Only lasting warmth ends 0 RPM; a warm GPU or a really hot CPU still ends it at once.
                    bool cpuWarm = directCpuTemp >= 65 || telemetry.CpuTemp >= 78;
                    if (cpuWarm)
                        _directEcZeroWarmSinceMs ??= nowMs;
                    else
                        _directEcZeroWarmSinceMs = null;

                    if (directCpuTemp >= 78
                        || telemetry.CpuTemp >= 85
                        || (cpuWarm && nowMs - _directEcZeroWarmSinceMs >= DirectEcZeroWarmGraceMs)
                        || (directGpuTemp > 0 && directGpuTemp >= 58)
                        || (gpuTemp > 0 && gpuTemp >= 70))
                        _directEcZeroRpmAllowed = false;
                    else if (directCpuTemp > 0 && directCpuTemp <= 61 && telemetry.CpuTemp <= 63 && gpuCool)
                        _directEcZeroRpmAllowed = true;

                    bool allowZeroHere = _runningFanProfile.AllowZeroRpmSilentIdle
                        && _runningFanProfile.UseEcAutoBelowMin
                        && directCpuTemp > 0
                        && _directEcZeroRpmAllowed;

                    var directProfile = _hw.ActiveDirectEcProfile;
                    byte maxDirectLevel = directProfile?.MaxDirectLevel ?? NitroController.Core.Hardware.CompalDirectEcFanController.MaxDirectLevel;
                    byte gentleQuietLevel = directProfile?.GentleTestLevel ?? 15;

                    if (cpu == 0 && gpu == 0)
                    {
                        if (!_directEcZeroRpmAllowed && _directEcOverrideActive)
                            SetActiveFanOverrideReasonLocked(FanOverrideReason.WarmIdle);
                        if (allowZeroHere)
                        {
                            ApplyDirectEcLevelsLocked(0, 0, mode, telemetry, cal, nowUtc);
                        }
                        else if (_directEcOverrideActive)
                        {
                            ApplyDirectEcLevelsLocked(gentleQuietLevel, gpuFanMayStop ? (byte)0 : gentleQuietLevel, mode, telemetry, cal, nowUtc);
                        }
                        else
                        {
                            if (_wmiFanOverrideLatched || _wmiMaxFanLatched)
                            {
                                _hw.InvalidateFanTargets();
                                if (_hw.SetFanMode(0, 0))
                                {
                                    _wmiFanOverrideLatched = false;
                                    _wmiMaxFanLatched = false;
                                    _sentMaxFanMode = false;
                                    _sentCpuFan = _sentGpuFan = null;
                                }
                            }
                            LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                        }
                        return;
                    }

                    // Active cooling on at least one fan: because INIT=0 pauses EC auto for both fans,
                    // always assign both channels explicitly (0 only when opt-in 0 RPM is cool, else profile gentle floor).
                    byte targetCpuLvl = cpu > 0
                        ? NitroController.Core.Hardware.CompalDirectEcFanController.DutyPercentToLevel(cpu, maxDirectLevel)
                        : (allowZeroHere ? (byte)0 : gentleQuietLevel);
                    byte targetGpuLvl = gpu > 0
                        ? NitroController.Core.Hardware.CompalDirectEcFanController.DutyPercentToLevel(gpu, maxDirectLevel)
                        : (gpuFanMayStop ? (byte)0 : gentleQuietLevel);

                    ApplyDirectEcLevelsLocked(targetCpuLvl, targetGpuLvl, mode, telemetry, cal, nowUtc);
                    return;
                }
            }
            else if (_directEcOverrideActive)
            {
                RestoreDirectEcToAutoLocked();
            }

            bool canUseQuietSpinManualZero = _runningFanProfile.SafeQuietIdleBase
                && _runningFanProfile.UseEcAutoBelowMin
                && !_fanFollower.EmergencyActive
                && cal is { PreferManualZeroIdle: true };
            bool canUseTrueZeroRpm = _runningFanProfile.AllowZeroRpmSilentIdle
                && _runningFanProfile.UseEcAutoBelowMin
                && !_fanFollower.EmergencyActive
                && cal is { ManualZeroStopsFans: true }
                && telemetry.CpuTemp > 0
                && telemetry.CpuTemp < 55
                && (gpuTemp <= 0 || gpuTemp < 48);
            bool canUseManualZero = canUseQuietSpinManualZero || canUseTrueZeroRpm;
            bool wantManualZero = bothFansEcAuto && canUseManualZero;
            bool wantCpuManualZero = !wantManualZero
                && canUseManualZero
                && _fanFollower.LastCpuEcAuto
                && cpu == 0
                && gpu > 0
                && telemetry.CpuTemp < 75;
            bool wantGpuManualZero = !wantManualZero
                && _fanFollower.LastGpuEcAuto
                && gpu == 0
                && cpu > 0
                && ((gpuFanMayStop && cal is { ManualZeroStopsFans: true })
                    || (canUseManualZero && telemetry.CpuTemp < 75 && (gpuTemp <= 0 || gpuTemp < 55)));

            ForgetOverSpeedAttemptsOnceSettled(telemetry);
            bool forceOverSpeedUnlatch = !_fanFollower.EmergencyActive
                && !_sentManualZero
                && !wantManualZero
                && EvaluateOverSpeedLatchRelief(nowUtc, mode, cpu, gpu, bothFansEcAuto, telemetry, gpuTemp, cal, limits);

            bool forceWatchdogRewrite = !forceOverSpeedUnlatch && EvaluateWatchdog(
                nowUtc,
                _fanFollower.EmergencyActive,
                cpu,
                gpu,
                gpuTemp,
                _fanFollower.LastTargetCpuRpm,
                _fanFollower.LastTargetGpuRpm,
                telemetry.CpuRpm,
                telemetry.GpuRpm,
                minCpuDuty: LowestManualDuty(cal?.Cpu),
                minGpuDuty: LowestManualDuty(cal?.Gpu));
            if (forceWatchdogRewrite)
            {
                if (AlreadyTriedForOverSpeed(_lastOverSpeedRewrite, nowUtc, cpu, gpu, telemetry))
                {
                    forceWatchdogRewrite = false;
                    _watchdogCpuDivergeStartUtc = null;
                    _watchdogGpuDivergeStartUtc = null;
                }
                else
                {
                    _lastOverSpeedRewrite = new OverSpeedAttempt(nowUtc, cpu, gpu, telemetry.CpuRpm, telemetry.GpuRpm);
                }
            }

            bool forceQuietIdleExitRewrite = _reapplyFanAfterQuietIdleExit && (cpu > 0 || gpu > 0) && !wantManualZero;
            if (forceQuietIdleExitRewrite)
                _reapplyFanAfterQuietIdleExit = false;

            if (!forceOverSpeedUnlatch
                && !forceWatchdogRewrite
                && !forceQuietIdleExitRewrite
                && !quietIdleStateChanged
                && _sentCpuFan == cpu
                && _sentGpuFan == gpu
                && _sentManualZero == wantManualZero
                && _sentCpuManualZero == wantCpuManualZero
                && _sentGpuManualZero == wantGpuManualZero)
            {
                LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
                return;
            }

            if (forceWatchdogRewrite)
            {
                AppLogger.Log($"[FanWatchdog] Sustained RPM divergence detected (CPU {telemetry.CpuRpm}/{_fanFollower.LastTargetCpuRpm:F0}, GPU {telemetry.GpuRpm}/{_fanFollower.LastTargetGpuRpm:F0}); invalidating and rewriting EC fan speeds ({cpu}/{gpu}%).");
                _hw.InvalidateFanTargets();
                _lastWatchdogRewriteUtc = nowUtc;
                _watchdogCpuDivergeStartUtc = null;
                _watchdogGpuDivergeStartUtc = null;
            }
            else if (forceQuietIdleExitRewrite
                || (_sentManualZero && !wantManualZero)
                || (_sentCpuManualZero && !wantCpuManualZero)
                || (_sentGpuManualZero && !wantGpuManualZero))
            {
                _hw.InvalidateFanTargets();
            }

            if (quietIdleStateChanged && !_quietIdleBaseEngaged && (cpu > 0 || gpu > 0) && !wantManualZero)
            {
                _reapplyFanAfterQuietIdleExit = true;
            }

            _fanOverrideActive = true;
            if (ExecuteFanWriteWithRetry(() => wantManualZero
                ? _hw.TrySetManualZeroFans()
                : (wantCpuManualZero || wantGpuManualZero)
                    ? _hw.SetFanSpeedsWithManualZero((byte)cpu, (byte)gpu, wantCpuManualZero, wantGpuManualZero)
                    : _hw.SetFanSpeeds((byte)cpu, (byte)gpu)))
            {
                if (_fanWriteInBackoff)
                    AppLogger.Log("[FanControl] Recovered Custom fan control after backoff.");
                _fanWriteInBackoff = false;
                _sentCpuFan = cpu;
                _sentGpuFan = gpu;
                _sentManualZero = wantManualZero;
                _sentCpuManualZero = wantCpuManualZero;
                _sentGpuManualZero = wantGpuManualZero;
                _fanOverrideActive = true;
                _wmiFanOverrideLatched = true;
                _wmiMaxFanLatched = false;
                _directEcOverrideActive = false;
                _sentDirectEcCpuLevel = null;
                _sentDirectEcGpuLevel = null;
                _autoFanModeApplied = _sentMaxFanMode = false;
            }
            else
            {
                FanWriteFailed(nowUtc);
            }

            LogDiagnosticSample(mode, _runningFanProfile.ControlMode, telemetry, cal);
        }
    }

    private bool TryStepSmoothAutoAntiThrottle(
        HardwareTelemetry telemetry,
        int gpuTemp,
        ThermalLimits limits,
        FanCalibrationData? cal,
        DateTime nowUtc,
        long nowMs,
        byte mode)
    {
        if (_runningFanProfile == null)
            return false;

        double dtSec = _autoAtLastMs > 0 && nowMs > _autoAtLastMs
            ? Math.Clamp((nowMs - _autoAtLastMs) / 1000.0, 0.05, 5.0)
            : 1.0;
        _autoAtLastMs = nowMs;

        int cpuHardOverrideC = limits.EffectiveHardOverrideCpuTempC;
        int gpuHardOverrideC = limits.EffectiveHardOverrideGpuTempC;

        var autoCpuFilter = _autoAtCpuFilter ??= new TempSpikeFilter();
        var autoGpuFilter = _autoAtGpuFilter ??= new TempSpikeFilter();
        autoCpuFilter.Step(
            telemetry.CpuTemp,
            dtSec,
            useSpikeFilter: false,
            hardOverrideTempC: cpuHardOverrideC,
            criticalTempC: FanCurveFollower.CriticalEmergencyCpuTempC,
            tauTempSec: TempSpikeFilter.DefaultTauSeconds,
            bypassTempC: cpuHardOverrideC,
            bypassDeltaC: 99);

        if (gpuTemp > 0)
        {
            autoGpuFilter.Step(
                gpuTemp,
                dtSec,
                useSpikeFilter: false,
                hardOverrideTempC: gpuHardOverrideC,
                criticalTempC: FanCurveFollower.CriticalEmergencyGpuTempC,
                tauTempSec: TempSpikeFilter.DefaultTauSeconds,
                bypassTempC: gpuHardOverrideC,
                bypassDeltaC: 99);
        }
        else
        {
            autoGpuFilter.ClearInactiveSensor();
        }

        int effCpuTemp = (int)Math.Round(autoCpuFilter.FilteredTemp, MidpointRounding.AwayFromZero);
        int effGpuTemp = gpuTemp > 0 ? (int)Math.Round(autoGpuFilter.FilteredTemp, MidpointRounding.AwayFromZero) : 0;

        double cpuFrac = AntiThrottlePolicy.ComputeCpuBoostFraction(effCpuTemp, limits.CpuLimitC);
        double gpuFrac = AntiThrottlePolicy.ComputeGpuBoostFraction(effGpuTemp, limits.GpuLimitC);
        bool shouldEngage = cpuFrac > 0.0 || gpuFrac > 0.0;
        int cpuHoldMargin = limits.CpuLimitC < 90 ? 8 : 15;
        bool cpuHoldBand = _autoAntiThrottleActive && effCpuTemp > limits.CpuLimitC - cpuHoldMargin;
        bool gpuHoldBand = _autoAntiThrottleActive && effGpuTemp > 0 && effGpuTemp > limits.GpuLimitC - 9;
        bool shouldHoldBand = cpuHoldBand || gpuHoldBand;

        if (!shouldEngage && !shouldHoldBand && !_autoAntiThrottleActive)
            return false;

        bool useDirectEc = _runningFanProfile.UseDirectEcFanControl && _hw.IsDirectEcFanControlSupported;
        var effectiveCal = useDirectEc ? GetOrCreateDirectEcLinearCalibration(cal) : cal;
        int minCpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, effectiveCal?.Cpu, useDirectEc);
        int maxCpuRpm = FanCurveProfile.GetMaxRpm(gpu: false, effectiveCal);
        int minGpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, effectiveCal?.Gpu, useDirectEc);
        int maxGpuRpm = FanCurveProfile.GetMaxRpm(gpu: true, effectiveCal);

        // Scale Auto AntiThrottle ceiling by active power mode so Quiet/Eco stays composed unless critical emergency triggers.
        double autoModeCapScale = mode is 0x00 or 0x06 ? 0.65 : 1.0;
        int cappedMaxCpuRpm = Math.Max(minCpuRpm, (int)Math.Round(maxCpuRpm * autoModeCapScale, MidpointRounding.AwayFromZero));
        int cappedMaxGpuRpm = Math.Max(minGpuRpm, (int)Math.Round(maxGpuRpm * autoModeCapScale, MidpointRounding.AwayFromZero));

        int desiredCpuRpm = (shouldEngage || shouldHoldBand)
            ? AntiThrottlePolicy.ComputeCpuTargetRpmFloor(effCpuTemp, limits.CpuLimitC, minCpuRpm, cappedMaxCpuRpm)
            : 0;
        if (cpuHoldBand)
            desiredCpuRpm = Math.Max(desiredCpuRpm, minCpuRpm);

        int desiredGpuRpm = (shouldEngage || shouldHoldBand)
            ? AntiThrottlePolicy.ComputeGpuTargetRpmFloor(effGpuTemp, limits.GpuLimitC, minGpuRpm, cappedMaxGpuRpm)
            : 0;
        if (gpuHoldBand)
            desiredGpuRpm = Math.Max(desiredGpuRpm, minGpuRpm);

        bool wasActive = _autoAntiThrottleActive;
        _autoAntiThrottleActive = true;

        int rampUp = Math.Max(1, _runningFanProfile.RampUpSeconds);
        int rampDown = Math.Max(1, _runningFanProfile.RampDownSeconds);
        int dwellSec = Math.Clamp(_runningFanProfile.CooldownDwellSeconds, 0, 10);

        if (!wasActive || double.IsNaN(_autoAtCpuRpm))
        {
            int seedCpu = telemetry.CpuRpm > 0 ? telemetry.CpuRpm : (_lastKnownCpuRpm > 0 ? _lastKnownCpuRpm : minCpuRpm);
            _autoAtCpuRpm = Math.Clamp(seedCpu, minCpuRpm, maxCpuRpm);
        }
        if (!wasActive || double.IsNaN(_autoAtGpuRpm))
        {
            int seedGpu = telemetry.GpuRpm > 0 ? telemetry.GpuRpm : (_lastKnownGpuRpm > 0 ? _lastKnownGpuRpm : minGpuRpm);
            _autoAtGpuRpm = Math.Clamp(seedGpu, minGpuRpm, maxGpuRpm);
        }

        double cpuTarget = desiredCpuRpm > 0 ? Math.Clamp(desiredCpuRpm, minCpuRpm, maxCpuRpm) : minCpuRpm;
        double gpuTarget = desiredGpuRpm > 0 ? Math.Clamp(desiredGpuRpm, minGpuRpm, maxGpuRpm) : minGpuRpm;

        bool cpuDone = StepAntiThrottleSingleAxis(ref _autoAtCpuRpm, ref _autoAtCpuDescentSinceMs, desiredCpuRpm, cpuTarget, minCpuRpm, dtSec, rampUp, rampDown, dwellSec, nowMs);
        bool gpuDone = StepAntiThrottleSingleAxis(ref _autoAtGpuRpm, ref _autoAtGpuDescentSinceMs, desiredGpuRpm, gpuTarget, minGpuRpm, dtSec, rampUp, rampDown, dwellSec, nowMs);

        if (!shouldEngage && !shouldHoldBand && cpuDone && gpuDone)
        {
            ResetAutoAntiThrottleState();
            return false;
        }

        int cpuDuty = (desiredCpuRpm > 0 || !cpuDone)
            ? FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_autoAtCpuRpm, MidpointRounding.AwayFromZero), gpu: false, effectiveCal)
            : 0;
        int gpuDuty = (desiredGpuRpm > 0 || !gpuDone)
            ? FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_autoAtGpuRpm, MidpointRounding.AwayFromZero), gpu: true, effectiveCal)
            : 0;

        if (cpuDuty <= 0 && gpuDuty <= 0)
        {
            ResetAutoAntiThrottleState();
            return false;
        }

        if (useDirectEc)
        {
            byte maxDirectLevel = _hw.ActiveDirectEcProfile?.MaxDirectLevel
                ?? NitroController.Core.Hardware.CompalDirectEcFanController.MaxDirectLevel;
            // Level 0 stops a fan here, unlike duty 0 through WMI, which leaves it in Auto.
            byte gentleLevel = _hw.ActiveDirectEcProfile?.GentleTestLevel ?? 15;
            byte cpuLevel = cpuDuty > 0
                ? NitroController.Core.Hardware.CompalDirectEcFanController.DutyPercentToLevel(cpuDuty, maxDirectLevel)
                : gentleLevel;
            byte gpuLevel = gpuDuty > 0
                ? NitroController.Core.Hardware.CompalDirectEcFanController.DutyPercentToLevel(gpuDuty, maxDirectLevel)
                : gentleLevel;

            if (!_directEcOverrideActive || _sentDirectEcCpuLevel != cpuLevel || _sentDirectEcGpuLevel != gpuLevel)
            {
                if (!_directEcOverrideActive && (_wmiFanOverrideLatched || _wmiMaxFanLatched))
                {
                    _hw.InvalidateFanTargets();
                    if (_hw.SetFanMode(0, 0))
                    {
                        _wmiFanOverrideLatched = false;
                        _wmiMaxFanLatched = false;
                        (FanRetryWait ?? Thread.Sleep)(150);
                    }
                }

                _fanOverrideActive = true;
                if (_hw.TrySetDirectEcFanLevels(cpuLevel, gpuLevel))
                {
                    _fanWriteInBackoff = false;
                    _directEcOverrideActive = true;
                    _sentDirectEcCpuLevel = cpuLevel;
                    _sentDirectEcGpuLevel = gpuLevel;
                    _sentCpuFan = null;
                    _sentGpuFan = null;
                    _sentManualZero = false;
                    _sentCpuManualZero = false;
                    _sentGpuManualZero = false;
                    _autoFanModeApplied = false;
                    _sentMaxFanMode = false;
                    UpdateFanDemand();
                }
                else
                {
                    // The fans must not stay at the old level.
                    RestoreDirectEcToAutoLocked();
                    if (!_hw.LastDirectEcRejectedByThermalGuard)
                        FanWriteFailed(nowUtc);
                }
            }
            return true;
        }

        if (_sentCpuFan != cpuDuty || _sentGpuFan != gpuDuty || _autoFanModeApplied)
        {
            _fanOverrideActive = true;
            if (ExecuteFanWriteWithRetry(() => _hw.SetFanSpeeds((byte)cpuDuty, (byte)gpuDuty)))
            {
                _fanWriteInBackoff = false;
                _sentCpuFan = cpuDuty;
                _sentGpuFan = gpuDuty;
                _sentManualZero = false;
                _sentCpuManualZero = false;
                _sentGpuManualZero = false;
                _wmiFanOverrideLatched = true;
                _wmiMaxFanLatched = false;
                _directEcOverrideActive = false;
                _sentDirectEcCpuLevel = null;
                _sentDirectEcGpuLevel = null;
                _autoFanModeApplied = false;
                _sentMaxFanMode = false;
                UpdateFanDemand();
            }
            else
            {
                FanWriteFailed(nowUtc);
            }
        }
        return true;
    }

    private static bool StepAntiThrottleSingleAxis(
        ref double currentRpm,
        ref long? descentSinceMs,
        int desiredFloorRpm,
        double clampedTargetRpm,
        int minRpm,
        double dtSec,
        int rampUp,
        int rampDown,
        int dwellSec,
        long nowMs)
    {
        bool wantsDescent = desiredFloorRpm <= 0 || clampedTargetRpm < currentRpm - 15.0;
        if (wantsDescent && dwellSec > 0)
        {
            descentSinceMs ??= nowMs;
            if (nowMs - descentSinceMs.Value < dwellSec * 1000L)
                return false;
        }
        else if (!wantsDescent)
        {
            descentSinceMs = null;
        }

        currentRpm = FanCurveFollower.StepTransitionRpm(currentRpm, clampedTargetRpm, dtSec, rampUp, rampDown);
        return desiredFloorRpm <= 0 && currentRpm <= minRpm + 100.0;
    }

    private const int SoftReleaseMaxCpuTempC = 75;
    private const int SoftReleaseMaxGpuTempC = 68;

    private bool TryStepAutoSoftRelease(
        HardwareTelemetry telemetry,
        FanCalibrationData? cal,
        DateTime nowUtc,
        long nowMs)
    {
        if (_runningFanProfile == null || !_fanOverrideActive || _runningFanProfile.RampDownSeconds <= 0)
            return false;

        // The quiet way down is for a cool laptop. A hot one goes to the EC's own control at once.
        if (telemetry.CpuTemp >= SoftReleaseMaxCpuTempC || telemetry.GpuTemp >= SoftReleaseMaxGpuTempC)
        {
            ResetAutoSoftReleaseState();
            return false;
        }

        bool useDirectEc = _runningFanProfile.UseDirectEcFanControl && _hw.IsDirectEcFanControlSupported;
        int minCpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, cal?.Cpu, useDirectEc);
        int minGpuRpm = FanCurveFollower.ResolveEffectiveMinRpm(_runningFanProfile.MinRpmFloor, cal?.Gpu, useDirectEc);
        int autoBaseCpu = Math.Max(minCpuRpm, cal?.GetRecommendedIdleAutoRpm(false) is > 0 and int c ? c : 2300);
        int autoBaseGpu = Math.Max(minGpuRpm, cal?.GetRecommendedIdleAutoRpm(true) is > 0 and int g ? g : 2300);

        if (!_autoSoftReleaseActive)
        {
            int curCpu = telemetry.CpuRpm > 0 ? telemetry.CpuRpm : _lastKnownCpuRpm;
            int curGpu = telemetry.GpuRpm > 0 ? telemetry.GpuRpm : _lastKnownGpuRpm;
            if (curCpu <= 0 && curGpu <= 0)
                return false;
            if (curCpu <= autoBaseCpu + 350 && curGpu <= autoBaseGpu + 350)
                return false;

            _autoSoftReleaseActive = true;
            _autoSoftReleaseStartUtc = nowUtc;
            _autoSoftReleaseCpuRpm = curCpu > 0 ? curCpu : autoBaseCpu;
            _autoSoftReleaseGpuRpm = curGpu > 0 ? curGpu : autoBaseGpu;
            _autoSoftReleaseLastMs = nowMs;
            UpdateFanDemand();
        }

        if ((nowUtc - _autoSoftReleaseStartUtc).TotalSeconds >= 6.0)
        {
            ResetAutoSoftReleaseState();
            return false;
        }

        double dtSec = _autoSoftReleaseLastMs > 0 && nowMs > _autoSoftReleaseLastMs
            ? Math.Clamp((nowMs - _autoSoftReleaseLastMs) / 1000.0, 0.05, 5.0)
            : 1.0;
        _autoSoftReleaseLastMs = nowMs;

        int rampDown = Math.Max(1, _runningFanProfile.RampDownSeconds);
        _autoSoftReleaseCpuRpm = FanCurveFollower.StepTransitionRpm(_autoSoftReleaseCpuRpm, autoBaseCpu, dtSec, rampUpSeconds: 1, rampDownSeconds: rampDown);
        _autoSoftReleaseGpuRpm = FanCurveFollower.StepTransitionRpm(_autoSoftReleaseGpuRpm, autoBaseGpu, dtSec, rampUpSeconds: 1, rampDownSeconds: rampDown);

        if (_autoSoftReleaseCpuRpm <= autoBaseCpu + 150.0 && _autoSoftReleaseGpuRpm <= autoBaseGpu + 150.0)
        {
            ResetAutoSoftReleaseState();
            return false;
        }

        int cpuDuty = FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_autoSoftReleaseCpuRpm, MidpointRounding.AwayFromZero), gpu: false, cal);
        int gpuDuty = FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_autoSoftReleaseGpuRpm, MidpointRounding.AwayFromZero), gpu: true, cal);

        if (_sentCpuFan != cpuDuty || _sentGpuFan != gpuDuty)
        {
            _fanOverrideActive = true;
            if (ExecuteFanWriteWithRetry(() => _hw.SetFanSpeeds((byte)cpuDuty, (byte)gpuDuty)))
            {
                _fanWriteInBackoff = false;
                _sentCpuFan = cpuDuty;
                _sentGpuFan = gpuDuty;
                _sentManualZero = false;
                _sentCpuManualZero = false;
                _sentGpuManualZero = false;
                _wmiFanOverrideLatched = true;
                _wmiMaxFanLatched = false;
                _directEcOverrideActive = false;
                _sentDirectEcCpuLevel = null;
                _sentDirectEcGpuLevel = null;
                _sentMaxFanMode = false;
                _autoFanModeApplied = false;
            }
            else
            {
                FanWriteFailed(nowUtc);
            }
        }
        return true;
    }

    private bool TryStepMaxSoftRamp(
        HardwareTelemetry telemetry,
        FanCalibrationData? cal,
        DateTime nowUtc,
        long nowMs)
    {
        if (_runningFanProfile == null || _runningFanProfile.RampUpSeconds <= 0)
            return false;

        int maxCpuRpm = FanCurveProfile.GetMaxRpm(gpu: false, cal);
        int maxGpuRpm = FanCurveProfile.GetMaxRpm(gpu: true, cal);

        if (!_maxSoftRampActive)
        {
            int curCpu = telemetry.CpuRpm > 0 ? telemetry.CpuRpm : _lastKnownCpuRpm;
            int curGpu = telemetry.GpuRpm > 0 ? telemetry.GpuRpm : _lastKnownGpuRpm;
            if (curCpu <= 0 && curGpu <= 0)
                return false;
            if (curCpu >= maxCpuRpm - 400 && curGpu >= maxGpuRpm - 400)
                return false;

            _maxSoftRampActive = true;
            _maxSoftRampStartUtc = nowUtc;
            _maxSoftRampCpuRpm = curCpu > 0 ? curCpu : 2200;
            _maxSoftRampGpuRpm = curGpu > 0 ? curGpu : 2200;
            _maxSoftRampLastMs = nowMs;
            UpdateFanDemand();
        }

        if ((nowUtc - _maxSoftRampStartUtc).TotalSeconds >= 6.0)
        {
            ResetMaxSoftRampState();
            return false;
        }

        double dtSec = _maxSoftRampLastMs > 0 && nowMs > _maxSoftRampLastMs
            ? Math.Clamp((nowMs - _maxSoftRampLastMs) / 1000.0, 0.05, 5.0)
            : 1.0;
        _maxSoftRampLastMs = nowMs;

        int rampUp = Math.Max(1, _runningFanProfile.RampUpSeconds);
        _maxSoftRampCpuRpm = FanCurveFollower.StepTransitionRpm(_maxSoftRampCpuRpm, maxCpuRpm, dtSec, rampUpSeconds: rampUp, rampDownSeconds: 1);
        _maxSoftRampGpuRpm = FanCurveFollower.StepTransitionRpm(_maxSoftRampGpuRpm, maxGpuRpm, dtSec, rampUpSeconds: rampUp, rampDownSeconds: 1);

        int cpuDuty = FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_maxSoftRampCpuRpm, MidpointRounding.AwayFromZero), gpu: false, cal);
        int gpuDuty = FanCurveProfile.ConvertRpmToDuty((int)Math.Round(_maxSoftRampGpuRpm, MidpointRounding.AwayFromZero), gpu: true, cal);

        if ((cpuDuty >= 95 && gpuDuty >= 95)
            || (_maxSoftRampCpuRpm >= maxCpuRpm - 150.0 && _maxSoftRampGpuRpm >= maxGpuRpm - 150.0))
        {
            ResetMaxSoftRampState();
            return false;
        }

        if (_sentCpuFan != cpuDuty || _sentGpuFan != gpuDuty)
        {
            _fanOverrideActive = true;
            if (ExecuteFanWriteWithRetry(() => _hw.SetFanSpeeds((byte)cpuDuty, (byte)gpuDuty)))
            {
                _fanWriteInBackoff = false;
                _sentCpuFan = cpuDuty;
                _sentGpuFan = gpuDuty;
                _sentManualZero = false;
                _sentCpuManualZero = false;
                _sentGpuManualZero = false;
                _wmiFanOverrideLatched = true;
                _wmiMaxFanLatched = false;
                _directEcOverrideActive = false;
                _sentDirectEcCpuLevel = null;
                _sentDirectEcGpuLevel = null;
                _autoFanModeApplied = false;
                _sentMaxFanMode = false;
            }
            else
            {
                FanWriteFailed(nowUtc);
            }
        }
        return true;
    }

    private bool EvaluateOverSpeedLatchRelief(
        DateTime nowUtc,
        byte mode,
        int cpuDuty,
        int gpuDuty,
        bool bothFansEcAuto,
        HardwareTelemetry telemetry,
        int gpuTemp,
        FanCalibrationData? cal,
        ThermalLimits limits)
    {
        _ = bothFansEcAuto;

        int hardOverrideCpuC = limits.EffectiveHardOverrideCpuTempC;
        int hardOverrideGpuC = limits.EffectiveHardOverrideGpuTempC;
        int effCpuTemp = _fanFollower.LastMedianCpuTemp > 0 ? _fanFollower.LastMedianCpuTemp : telemetry.CpuTemp;
        int effGpuTemp = gpuTemp > 0 && _fanFollower.LastMedianGpuTemp > 0 ? _fanFollower.LastMedianGpuTemp : gpuTemp;

        bool recentHighThermalDemand = _lastHighThermalDemandUtc.HasValue
            && (nowUtc - _lastHighThermalDemandUtc.Value).TotalSeconds < 30.0;

        bool thermallySafe = !recentHighThermalDemand
            && telemetry.CpuTemp <= Math.Min(hardOverrideCpuC - 3, 84)
            && (gpuTemp <= 0 || gpuTemp <= Math.Min(hardOverrideGpuC - 2, 68))
            && effCpuTemp <= Math.Min(hardOverrideCpuC - 5, 81)
            && (effGpuTemp <= 0 || effGpuTemp <= Math.Min(hardOverrideGpuC - 4, 66));

        bool cpuManualLatched = cpuDuty > 0
            && cpuDuty <= 55
            && _fanFollower.LastTargetCpuRpm > 0
            && _fanFollower.LastTargetCpuRpm < 5700.0
            && telemetry.CpuRpm > _fanFollower.LastTargetCpuRpm + 900
            && (cpuDuty > LowestManualDuty(cal?.Cpu) || telemetry.CpuRpm >= SevereOverSpeedRpm)
            && telemetry.CpuRpm < 9500;

        bool cpuAutoLatched = cpuDuty == 0
            && mode is 0x04 or 0x05
            && !_quietIdleBaseEngaged
            && telemetry.CpuRpm >= 5800
            && telemetry.CpuRpm < 9500;

        bool gpuManualLatched = gpuDuty > 0
            && gpuDuty <= 55
            && _fanFollower.LastTargetGpuRpm > 0
            && _fanFollower.LastTargetGpuRpm < 5700.0
            && telemetry.GpuRpm > _fanFollower.LastTargetGpuRpm + 900
            && (gpuDuty > LowestManualDuty(cal?.Gpu) || telemetry.GpuRpm >= SevereOverSpeedRpm)
            && telemetry.GpuRpm < 9500;

        bool gpuAutoLatched = gpuDuty == 0
            && mode is 0x04 or 0x05
            && !_quietIdleBaseEngaged
            && (gpuTemp <= 0 || gpuTemp <= 70)
            && telemetry.GpuRpm >= 5900
            && telemetry.GpuRpm < 9500;

        bool latchedHigh = thermallySafe && (cpuManualLatched || cpuAutoLatched || gpuManualLatched || gpuAutoLatched);

        if (!latchedHigh)
        {
            _overSpeedLatchStartUtc = null;
            return false;
        }

        _overSpeedLatchStartUtc ??= nowUtc;
        if ((nowUtc - _overSpeedLatchStartUtc.Value).TotalSeconds < 5.0)
            return false;

        if (_lastOverSpeedUnlatchUtc.HasValue && (nowUtc - _lastOverSpeedUnlatchUtc.Value).TotalSeconds < 15.0)
            return false;

        bool onlyManualLatch = !cpuAutoLatched && !gpuAutoLatched;
        if (onlyManualLatch && AlreadyTriedForOverSpeed(_lastOverSpeedReset, nowUtc, cpuDuty, gpuDuty, telemetry))
        {
            _overSpeedLatchStartUtc = null;
            return false;
        }
        _lastOverSpeedReset = new OverSpeedAttempt(nowUtc, cpuDuty, gpuDuty, telemetry.CpuRpm, telemetry.GpuRpm);

        AppLogger.Log($"[FanControl] EC over-speed latch detected (CPU {telemetry.CpuRpm}/{_fanFollower.LastTargetCpuRpm:F0} RPM @{cpuDuty}%, GPU {telemetry.GpuRpm}/{_fanFollower.LastTargetGpuRpm:F0} RPM @{gpuDuty}%); engaging Balanced EC base + Auto reset.");
        if (mode is 0x04 or 0x05 && _runningFanProfile is { SafeQuietIdleBase: true })
        {
            if (_quietIdleBaseEngaged && _quietIdleBaseMode == 0x01)
            {
                _ecLatchReliefActive = true;
                _ecLatchReliefCoolSinceUtc = null;
            }
            else if (_hw.SetQuietIdleBase(true, mode, 0x01))
            {
                _quietIdleBaseEngaged = true;
                _quietIdleBaseMode = 0x01;
                _ecLatchReliefActive = true;
                _ecLatchReliefCoolSinceUtc = null;
                (_ecAutoBridge ??= new EcAutoBridgePlanner()).SeedFromBalancedLatchRelief();
            }
        }

        if (_hw.SetFanMode(0, 0))
        {
            _wmiFanOverrideLatched = false;
            _wmiMaxFanLatched = false;
        }
        (FanRetryWait ?? Thread.Sleep)(150);
        _hw.InvalidateFanTargets();
        _lastOverSpeedUnlatchUtc = nowUtc;
        _overSpeedLatchStartUtc = null;
        return true;
    }

    private bool EvaluateHighTempZeroRpmStall(
        DateTime nowUtc,
        int cpuTemp,
        int gpuTemp,
        int measuredCpuRpm,
        int measuredGpuRpm)
    {
        bool cpuStalled = cpuTemp >= 82 && measuredCpuRpm == 0;
        bool gpuStalled = gpuTemp >= 78 && measuredGpuRpm == 0;
        if (!cpuStalled && !gpuStalled)
        {
            _highTempZeroRpmStallStartUtc = null;
            return false;
        }

        _highTempZeroRpmStallStartUtc ??= nowUtc;
        if ((nowUtc - _highTempZeroRpmStallStartUtc.Value).TotalSeconds < 3.0)
            return false;

        if (_lastHighTempZeroRpmStallUtc.HasValue)
        {
            double sinceLastSec = (nowUtc - _lastHighTempZeroRpmStallUtc.Value).TotalSeconds;
            if (sinceLastSec is >= 0.0 and < 10.0)
                return false;
        }

        return true;
    }

    /// <summary>At or above this RPM an over-speeding fan counts as latched even at the lowest duty.</summary>
    private const int SevereOverSpeedRpm = 5000;

    /// <summary>
    /// Lowest non-zero duty the follower can command. Below the EC's own fan speed this has no further effect, so
    /// rewriting it cannot slow the fan down.
    /// </summary>
    private static int LowestManualDuty(SingleFanCalibration? fan) =>
        fan is { IsCalibrated: true }
            ? Math.Max(1, fan.MinQuietDuty > 0 ? fan.MinQuietDuty : fan.MinStableDuty)
            : 1;

    /// <summary>Duties and fan speeds at the moment a too-fast fan was last rewritten or reset.</summary>
    private readonly record struct OverSpeedAttempt(DateTime AtUtc, int CpuDuty, int GpuDuty, int CpuRpm, int GpuRpm);

    /// <summary>How long an attempt that did not slow the fans down is held back before it is tried again.</summary>
    private const double OverSpeedRetrySeconds = 300.0;

    /// <summary>
    /// The EC can hold the fans above a low duty. If the same correction was already made at about the same duty and
    /// the fans still run about as fast, repeating it every few seconds changes nothing. A fan that is stopped or too
    /// slow, a severe over-speed, a new duty and a clearly higher speed are never held back.
    /// </summary>
    private bool AlreadyTriedForOverSpeed(
        OverSpeedAttempt? lastAttempt,
        DateTime nowUtc,
        int cpuDuty,
        int gpuDuty,
        HardwareTelemetry telemetry)
    {
        if (lastAttempt is not { } last || (nowUtc - last.AtUtc).TotalSeconds is < 0.0 or >= OverSpeedRetrySeconds)
            return false;

        return FanUnchanged(cpuDuty, last.CpuDuty, telemetry.CpuRpm, last.CpuRpm, _fanFollower.LastTargetCpuRpm)
            && FanUnchanged(gpuDuty, last.GpuDuty, telemetry.GpuRpm, last.GpuRpm, _fanFollower.LastTargetGpuRpm);

        static bool FanUnchanged(int duty, int lastDuty, int rpm, int lastRpm, double targetRpm) =>
            Math.Abs(duty - lastDuty) <= 2
            && rpm < SevereOverSpeedRpm
            && rpm <= lastRpm + 300
            && (duty == 0 || (rpm > 0 && rpm >= targetRpm - 600.0));
    }

    private void ForgetOverSpeedAttemptsOnceSettled(HardwareTelemetry telemetry)
    {
        if (telemetry.CpuRpm <= _fanFollower.LastTargetCpuRpm + 600.0
            && telemetry.GpuRpm <= _fanFollower.LastTargetGpuRpm + 600.0)
        {
            _lastOverSpeedRewrite = null;
            _lastOverSpeedReset = null;
        }
    }

    private bool EvaluateWatchdog(
        DateTime nowUtc,
        bool emergencyActive,
        int cpuDuty,
        int gpuDuty,
        int gpuTemp,
        double targetCpuRpm,
        double targetGpuRpm,
        int measuredCpuRpm,
        int measuredGpuRpm,
        int minCpuDuty = 1,
        int minGpuDuty = 1)
    {
        bool hasActiveManualTargets = (_sentCpuFan.HasValue && _sentGpuFan.HasValue)
            || (_directEcOverrideActive && _sentDirectEcCpuLevel.HasValue && _sentDirectEcGpuLevel.HasValue);
        if (emergencyActive || !hasActiveManualTargets)
        {
            _watchdogCpuDivergeStartUtc = null;
            _watchdogGpuDivergeStartUtc = null;
            return false;
        }

        bool cpuDiverged = UpdateSensorWatchdog(
            nowUtc,
            active: cpuDuty > 0 && measuredCpuRpm >= 0,
            duty: cpuDuty,
            minDuty: minCpuDuty,
            targetRpm: targetCpuRpm,
            measuredRpm: measuredCpuRpm,
            ref _watchdogCpuRefTargetRpm,
            ref _watchdogCpuDivergeStartUtc);

        bool gpuDiverged = UpdateSensorWatchdog(
            nowUtc,
            active: gpuDuty > 0 && measuredGpuRpm >= 0,
            duty: gpuDuty,
            minDuty: minGpuDuty,
            targetRpm: targetGpuRpm,
            measuredRpm: measuredGpuRpm,
            ref _watchdogGpuRefTargetRpm,
            ref _watchdogGpuDivergeStartUtc);

        if (!cpuDiverged && !gpuDiverged)
            return false;

        if (_lastWatchdogRewriteUtc.HasValue && (nowUtc - _lastWatchdogRewriteUtc.Value).TotalSeconds < 15.0)
            return false;

        return true;
    }

    private static bool UpdateSensorWatchdog(
        DateTime nowUtc,
        bool active,
        int duty,
        int minDuty,
        double targetRpm,
        int measuredRpm,
        ref double refTargetRpm,
        ref DateTime? divergeStartUtc)
    {
        if (!active || targetRpm <= 0.0)
        {
            divergeStartUtc = null;
            refTargetRpm = targetRpm;
            return false;
        }

        // Reject transient EC garbage tach readings (>9500 RPM) from triggering false rewrites.
        if (measuredRpm > 9500)
            return false;

        // Severe over-speed latch (e.g. EC stuck at Max ~6000-7500 RPM while target is much lower):
        // do not let minor targetRpm drift reset the timer, and recover faster (5s).
        if (measuredRpm >= SevereOverSpeedRpm && measuredRpm > targetRpm + 1500.0)
        {
            refTargetRpm = targetRpm;
            divergeStartUtc ??= nowUtc;
            return (nowUtc - divergeStartUtc.Value).TotalSeconds >= 5.0;
        }

        if (double.IsNaN(refTargetRpm))
        {
            refTargetRpm = targetRpm;
        }
        else if (Math.Abs(targetRpm - refTargetRpm) >= 100.0)
        {
            refTargetRpm = targetRpm;
            divergeStartUtc = null;
            return false;
        }

        // If fan is physically stalled (0 RPM while commanded >= 20% duty), recover faster (5s).
        if (measuredRpm == 0 && duty >= 20)
        {
            divergeStartUtc ??= nowUtc;
            return (nowUtc - divergeStartUtc.Value).TotalSeconds >= 5.0;
        }

        // Do not thrash EC with repeated rewrites when duty is already saturated in the error direction
        // (e.g. physical fan tops out at 5500 RPM at 100% duty while target is 6200 RPM).
        if ((duty >= 100 && measuredRpm < targetRpm && measuredRpm > 0)
            || (duty <= minDuty && measuredRpm > targetRpm))
        {
            divergeStartUtc = null;
            return false;
        }

        if (Math.Abs(measuredRpm - targetRpm) > 600.0)
        {
            divergeStartUtc ??= nowUtc;
            return (nowUtc - divergeStartUtc.Value).TotalSeconds >= 15.0;
        }

        divergeStartUtc = null;
        return false;
    }

    /// <summary>Only a curve sets the rule itself, so without this the window would keep the last one in Auto and Max.</summary>
    private void ShowRuleWithoutCurveLocked(FanControlMode controlMode)
    {
        if (controlMode is not (FanControlMode.Auto or FanControlMode.Max) || _sensorLossFailsafeActive) return;
        SetActiveFanOverrideReasonLocked(
            _fanFollower.EmergencyActive ? FanOverrideReason.Emergency
            : _autoAntiThrottleActive ? FanOverrideReason.AntiThrottle
            : controlMode == FanControlMode.Max ? FanOverrideReason.Max
            : FanOverrideReason.Auto);
    }

    private void LogDiagnosticSample(byte mode, FanControlMode controlMode, HardwareTelemetry telemetry, FanCalibrationData? cal)
    {
        ShowRuleWithoutCurveLocked(controlMode);
        if (!FanDiagnosticLogger.Shared.Enabled || telemetry.CpuTemp <= 0)
            return;

        int cpuTargetRpm = _fanFollower.EmergencyActive || controlMode == FanControlMode.Max
            ? FanCurveProfile.GetMaxRpm(gpu: false, cal)
            : controlMode == FanControlMode.Custom
                ? (int)Math.Round(_fanFollower.LastTargetCpuRpm, MidpointRounding.AwayFromZero)
                : 0;
        int gpuTargetRpm = _fanFollower.EmergencyActive || controlMode == FanControlMode.Max
            ? FanCurveProfile.GetMaxRpm(gpu: true, cal)
            : controlMode == FanControlMode.Custom
                ? (int)Math.Round(_fanFollower.LastTargetGpuRpm, MidpointRounding.AwayFromZero)
                : 0;

        byte maxDirectLevel = _hw.ActiveDirectEcProfile?.MaxDirectLevel
            ?? NitroController.Core.Hardware.CompalDirectEcFanController.MaxDirectLevel;
        int sentCpuEcRaw = _directEcOverrideActive && _sentDirectEcCpuLevel.HasValue ? _sentDirectEcCpuLevel.Value : 0;
        int sentGpuEcRaw = _directEcOverrideActive && _sentDirectEcGpuLevel.HasValue ? _sentDirectEcGpuLevel.Value : 0;

        int directCpuDuty = sentCpuEcRaw > 0
            ? Math.Max(1, (int)Math.Round(sentCpuEcRaw * 100.0 / Math.Max((byte)1, maxDirectLevel)))
            : 0;
        int directGpuDuty = sentGpuEcRaw > 0
            ? Math.Max(1, (int)Math.Round(sentGpuEcRaw * 100.0 / Math.Max((byte)1, maxDirectLevel)))
            : 0;

        int sentCpu = controlMode == FanControlMode.Max ? 100
            : _fanFollower.EmergencyActive ? (_sentCpuFan ?? 100)
            : _directEcOverrideActive ? directCpuDuty
            : controlMode == FanControlMode.Auto ? 0 : (_sentCpuFan ?? 0);
        int sentGpu = controlMode == FanControlMode.Max ? 100
            : _fanFollower.EmergencyActive ? (_sentGpuFan ?? 100)
            : _directEcOverrideActive ? directGpuDuty
            : controlMode == FanControlMode.Auto ? 0 : (_sentGpuFan ?? 0);
        string ecState = controlMode switch
        {
            FanControlMode.Max => "Max",
            FanControlMode.Auto => _fanFollower.EmergencyActive ? "Custom" : (_autoAntiThrottleActive ? "AntiThrottle" : "Auto"),
            _ => _directEcOverrideActive
                ? "DirectEC"
                : (_fanFollower.LastCpuEcAuto || _fanFollower.LastGpuEcAuto) ? "MixedAuto" : "Custom"
        };

        var snap = TelemetryCoordinator.CurrentSnapshot;
        float? cpuPowerW = telemetry.CpuPkgPowerWatts ?? snap.CpuPkgPowerWatts;
        float? battPct = float.IsFinite(telemetry.BatteryPercent)
            ? telemetry.BatteryPercent
            : (float.IsFinite(snap.BatteryPercent) ? snap.BatteryPercent : null);
        string reason = _fanFollower.EmergencyActive
            ? FanOverrideReason.Emergency.ToString()
            : _sensorLossFailsafeActive
                ? FanOverrideReason.SensorFailsafe.ToString()
                : _autoAntiThrottleActive
                    ? FanOverrideReason.AntiThrottle.ToString()
                    : _activeFanOverrideReason.ToString();

        FanDiagnosticLogger.Shared.Log(
            powerMode: ProfileManager.ModeToProfileName(mode),
            controlMode: controlMode.ToString(),
            cpuTempC: telemetry.CpuTemp,
            gpuTempC: telemetry.GpuTemp,
            cpuTargetRpm: cpuTargetRpm,
            gpuTargetRpm: gpuTargetRpm,
            sentCpuDuty: sentCpu,
            sentGpuDuty: sentGpu,
            measuredCpuRpm: telemetry.CpuRpm,
            measuredGpuRpm: telemetry.GpuRpm,
            ecState: ecState,
            emergencyActive: _fanFollower.EmergencyActive,
            overrideReason: reason,
            sentCpuEcRaw: sentCpuEcRaw,
            sentGpuEcRaw: sentGpuEcRaw,
            cpuPowerW: cpuPowerW,
            gpuPowerW: snap.GpuPowerWatts,
            cpuClockMhz: snap.CpuClockMhz ?? snap.CpuActiveFrequencyMhz,
            pl1W: snap.CpuPl1Watts,
            pl2W: snap.CpuPl2Watts,
            // The fan loop's own reading has no battery data; the power source events do.
            onAc: PluggedInForLog,
            batteryPct: battPct,
            ecLatencyMs: _hw.LastEcSensorLatencyMs,
            externalTools: NitroController.Core.Diagnostics.ExternalMonitorDetector.FormatToolsSummary());
    }

    private bool? PluggedInForLog => _currentPowerSource == PowerSourceKind.Unknown ? null : IsAcConnected;

    private bool UpdateDustDefenderLock(DateTime nowUtc)
    {
        if (!_dustDefenderSupported.HasValue)
            _dustDefenderSupported = _hw.IsDustDefenderSupported();

        if (!_dustDefenderSupported.Value)
            return false;

        if (!_dustDefenderActive && nowUtc < _nextDustDefenderCheckUtc)
            return false;

        if (_dustDefenderActive && _dustDefenderSinceUtc.HasValue && (nowUtc - _dustDefenderSinceUtc.Value).TotalMinutes >= 10.0)
        {
            _dustDefenderActive = false;
            _dustDefenderSinceUtc = null;
            _nextDustDefenderCheckUtc = nowUtc.AddSeconds(5);
            _hw.InvalidateFanTargets();
            _sentCpuFan = _sentGpuFan = null;
            _autoFanModeApplied = false;
            _sentMaxFanMode = false;
            AppLogger.Log("[DustDefender] 10-minute safety cap reached; resuming fan control.");
            return false;
        }

        if (nowUtc < _nextDustDefenderCheckUtc)
            return _dustDefenderActive;

        _nextDustDefenderCheckUtc = nowUtc.AddSeconds(5);
        bool running = false;
        try { running = _hw.IsDustDefenderRunning(); }
        catch { running = false; }

        if (running && !_dustDefenderActive)
        {
            _dustDefenderActive = true;
            _dustDefenderSinceUtc = nowUtc;
            AppLogger.Log("[DustDefender] Firmware reverse-spin active; pausing fan writes.");
        }
        else if (!running && _dustDefenderActive)
        {
            _dustDefenderActive = false;
            _dustDefenderSinceUtc = null;
            _hw.InvalidateFanTargets();
            _sentCpuFan = _sentGpuFan = null;
            _autoFanModeApplied = false;
            _sentMaxFanMode = false;
            AppLogger.Log("[DustDefender] Completed; resuming fan control.");
        }

        return _dustDefenderActive;
    }

    private void EngageSensorLossFailsafe(byte mode, DateTime nowUtc)
    {
        _autoAntiThrottleActive = false;
        _ecLatchReliefActive = false;
        _ecLatchReliefCoolSinceUtc = null;
        DisengageQuietIdleBaseIfEngaged(mode);
        if (_directEcOverrideActive)
        {
            RestoreDirectEcToAutoLocked();
        }
        _hw.InvalidateFanTargets();
        if (!ExecuteFanWriteWithRetry(() => _hw.SetFanMode(0, 0)))
        {
            FanWriteFailed(nowUtc);
            return;
        }
        _sensorLossFailsafeActive = true;
        _fanWriteInBackoff = false;
        _fanOverrideActive = false;
        _wmiFanOverrideLatched = false;
        _wmiMaxFanLatched = false;
        _autoFanModeApplied = true;
        _sentMaxFanMode = false;
        _sentCpuFan = _sentGpuFan = null;
        _sentManualZero = false;
        _sentCpuManualZero = false;
        _sentGpuManualZero = false;
        UpdateFanDemand();

        const string notice = "CPU temperature sensor lost; fans returned to firmware Auto.";
        AppLogger.Log("[FanControl] " + notice);
        RaiseFanNoticeDeferred(notice, showToast: true);
    }

    private void FanWriteFailed(DateTime nowUtc)
    {
        // The EC refuses commands for a moment while it changes the power mode or serves another program. That clears
        // on its own, so only a second failed round in a row, or a failure that leaves the CPU at risk, is reported.
        bool report = _fanWriteInBackoff
            || _fanFollower.EmergencyActive
            || _consecutiveCpuTempMisses >= SensorLossFailsafeMisses;
        int retrySeconds = report ? 10 : 2;
        _nextFanRetryUtc = nowUtc.AddSeconds(retrySeconds);
        _fanWriteInBackoff = true;
        ForgetSentFanCommands();
        UpdateFanDemand();
        AppLogger.Log($"[FanControl] Fan write failed after all retries; trying again in {retrySeconds}s.");
        if (!report)
            return;

        const string notice = "Fan control write failed. Retrying in 10s.";
        RaiseFanNoticeDeferred(notice, showToast: true);
    }

    // The next pass sees no earlier command and writes the fans again.
    private void ForgetSentFanCommands()
    {
        _sentCpuFan = null;
        _sentGpuFan = null;
        _sentManualZero = false;
        _sentCpuManualZero = false;
        _sentGpuManualZero = false;
        _sentMaxFanMode = false;
        _autoFanModeApplied = false;
    }

    /// <summary>
    /// The EC takes the fans back on every power mode command and when Direct-EC is released,
    /// so nothing sent before that is in effect any more.
    /// </summary>
    internal void ForgetFanStateAfterFirmwareReset()
    {
        if (_fanControlGate is not { } gate)
            return;

        lock (gate)
        {
            ForgetSentFanCommands();
            _sentDirectEcCpuLevel = null;
            _sentDirectEcGpuLevel = null;
            _directEcOverrideActive = false;
            _hw?.InvalidateFanTargets();
        }
    }

    private void RestoreFanMode()
    {
        RestoreFanModeCore();
        // The mode may use other fans now, and a mode change or sleep may have reset the firmware's setting.
        SyncCoolBoost();
    }

    private void RestoreFanModeCore()
    {
        if (_fanControlGate == null || _fanFollower == null)
            return;

        lock (_fanControlGate)
        {
            // Resume runs this again.
            if (FanWritesBlocked)
                return;
            byte prevMode = _runningFanProfileMode;
            ResetFanFollower();
            if (!_hw.TryGetPowerMode(out byte mode))
            {
                DisengageQuietIdleBaseIfEngaged(prevMode);
                _fanWriteInBackoff = true;
                UpdateFanDemand();
                return;
            }
            if (_quietIdleBaseEngaged)
            {
                if (prevMode != 0xFF && prevMode != mode)
                {
                    if (_hw.SetQuietIdleBase(false, mode))
                    {
                        _quietIdleBaseEngaged = false;
                        _quietIdleBaseMode = 0x01;
                    }
                }
                else
                {
                    DisengageQuietIdleBaseIfEngaged(mode);
                }
            }
            _runningFanProfile = FanCurveStorage.Load(mode);
            _runningFanProfileMode = mode;
            _hw.InvalidateFanTargets();
            if (_runningFanProfile.ControlMode != FanControlMode.Custom)
            {
                bool hasTachHistory = _lastKnownCpuRpm > 0 || _lastKnownGpuRpm > 0;
                bool expectSoftAutoRelease = _runningFanProfile.ControlMode == FanControlMode.Auto
                    && _fanOverrideActive
                    && _runningFanProfile.RampDownSeconds > 0
                    && hasTachHistory;
                bool expectSoftMaxRamp = _runningFanProfile.ControlMode == FanControlMode.Max
                    && _runningFanProfile.RampUpSeconds > 0
                    && hasTachHistory;

                UpdateFanDemand();
                if (!expectSoftAutoRelease && !expectSoftMaxRamp)
                    ProcessFanCurves(default);
                return;
            }
            UpdateFanDemand();
            // Custom fan control waits for the next shared sample.
        }
    }

    /// <summary>
    /// Switches Anti-Cheat Safe Mode while the fan loop is held, so Direct-EC cannot be re-engaged between the
    /// release to EC Auto and the driver unload. Returns false and changes nothing if the fans cannot be released.
    /// </summary>
    private bool TrySwitchAntiCheatSafeMode(bool enabled)
    {
        lock (_fanControlGate)
        {
            if (_calibratingFans)
                return false;

            bool switched = false;
            try { switched = _hw.TrySetAntiCheatSafeMode(enabled); }
            catch (Exception ex) { AppLogger.Error($"[AntiCheatSafeMode] Apply failed: {ex.Message}"); }

            if (_directEcOverrideActive)
            {
                if (switched)
                {
                    // Fans are back in EC Auto; the next tick re-applies the curve through WMI.
                    ForgetFanStateAfterFirmwareReset();
                }
                else
                {
                    // The release may have partly succeeded, so force the next tick to rewrite the levels.
                    _sentDirectEcCpuLevel = null;
                    _sentDirectEcGpuLevel = null;
                }
            }
            return switched;
        }
    }

    /// <summary>Returns the fans to the firmware and keeps every later fan write out until <see cref="AllowFansAfterResume"/>.</summary>
    internal void ReleaseFansForSuspend()
    {
        lock (_fanControlGate)
        {
            _fansSuspended = true;
            // A calibration writes the fans outside the fan loop; cancelling it returns them to Auto.
            try { _fanCalibrationCts?.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
        ReleaseCustomFans();
    }

    /// <summary>
    /// Ends fan control for good and returns the fans to the firmware. Returns false if the release could not be
    /// verified; the watchdog must then not be dismissed. Later calls return the first result, because the driver
    /// may be closed by then and could no longer tell.
    /// </summary>
    internal bool ReleaseFansForExit()
    {
        lock (_fanControlGate)
        {
            if (_fansReleasedForExit is bool known)
                return known;
            _fanControlStopped = true;
            try { _fanCalibrationCts?.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }

            bool released = false;
            int attempt = 0;
            for (; attempt < 3 && !released; attempt++)
            {
                if (attempt > 0)
                    (FanRetryWait ?? Thread.Sleep)(200);
                ReleaseCustomFans();
                if (!_fanOverrideActive && (_wmiFanOverrideLatched || _wmiMaxFanLatched))
                {
                    try
                    {
                        _hw.InvalidateFanTargets();
                        if (_hw.SetFanMode(0, 0))
                            _wmiFanOverrideLatched = _wmiMaxFanLatched = false;
                    }
                    catch (Exception ex) { AppLogger.Log($"Could not return fans to Auto: {ex.Message}"); }
                }
                released = !FansHeldLocked();
            }
            // A calibration that is still ending may write once more.
            released &= !_calibratingFans;
            if (!released)
                AppLogger.Error("[FanControl] The fans could not be verified back in Auto at exit; leaving the recovery to FanGuard.");
            else if (attempt > 1)
                AppLogger.Log($"[FanControl] The fans are verified back in Auto at exit after {attempt} tries.");
            _fansReleasedForExit = released;
            RestoreCoolBoostForExitLocked();
            return released;
        }
    }

    /// <summary>Returns true if fan control was blocked by a suspend until now.</summary>
    internal bool AllowFansAfterResume()
    {
        lock (_fanControlGate)
        {
            bool wasSuspended = _fansSuspended;
            _fansSuspended = false;
            return wasSuspended;
        }
    }

    internal void ReleaseCustomFans()
    {
        bool stopGuard = false;
        lock (_fanControlGate)
        {
            _ecLatchReliefActive = false;
            _ecLatchReliefCoolSinceUtc = null;
            DisengageQuietIdleBaseIfEngaged(_runningFanProfileMode);
            if (_directEcOverrideActive)
            {
                RestoreDirectEcToAutoLocked();
            }
            if (!_fanOverrideActive)
            {
                if (_fanGuardDemandActive && !RequiresFanGuardLocked())
                {
                    _fanGuardDemandActive = false;
                    stopGuard = true;
                }
            }
            else
            {
                try
                {
                    if (_sentManualZero || _sentCpuManualZero || _sentGpuManualZero)
                        _hw.InvalidateFanTargets();
                    _autoFanModeApplied = _hw.SetFanMode(0, 0);
                    if (_autoFanModeApplied)
                    {
                        _fanOverrideActive = _sentMaxFanMode = false;
                        _wmiFanOverrideLatched = false;
                        _wmiMaxFanLatched = false;
                        _sentCpuFan = _sentGpuFan = null;
                        _sentManualZero = false;
                        _sentCpuManualZero = false;
                        _sentGpuManualZero = false;
                    }
                }
                catch (Exception ex) { AppLogger.Log($"Could not return fans to Auto: {ex.Message}"); }

                if (_fanGuardDemandActive && !RequiresFanGuardLocked())
                {
                    _fanGuardDemandActive = false;
                    stopGuard = true;
                }
            }
        }

        if (stopGuard)
            FanGuardDemandHandler?.Invoke(false);
    }

    private void ApplyDirectEcLevelsLocked(
        byte cpuLevel,
        byte gpuLevel,
        byte mode,
        HardwareTelemetry telemetry,
        FanCalibrationData? cal,
        DateTime nowUtc)
    {
        byte maxDirectLevel = _hw.ActiveDirectEcProfile?.MaxDirectLevel
            ?? NitroController.Core.Hardware.CompalDirectEcFanController.MaxDirectLevel;
        int equivCpuDuty = cpuLevel > 0 ? Math.Max(1, (int)Math.Round(cpuLevel * 100.0 / Math.Max((byte)1, maxDirectLevel))) : 0;
        int equivGpuDuty = gpuLevel > 0 ? Math.Max(1, (int)Math.Round(gpuLevel * 100.0 / Math.Max((byte)1, maxDirectLevel))) : 0;

        bool zeroRpmLatchDetected = false;
        if (_directEcOverrideActive)
        {
            bool cpuZeroLatched = cpuLevel == 0 && telemetry.CpuRpm >= 2800 && telemetry.CpuRpm < 9500;
            bool gpuZeroLatched = gpuLevel == 0 && telemetry.GpuRpm >= 2800 && telemetry.GpuRpm < 9500;

            if (cpuZeroLatched)
                _directEcZeroCpuLatchStartUtc ??= nowUtc;
            else
                _directEcZeroCpuLatchStartUtc = null;

            if (gpuZeroLatched)
                _directEcZeroGpuLatchStartUtc ??= nowUtc;
            else
                _directEcZeroGpuLatchStartUtc = null;

            bool cpuTimedOut = cpuZeroLatched && (nowUtc - _directEcZeroCpuLatchStartUtc!.Value).TotalSeconds >= 5.0;
            bool gpuTimedOut = gpuZeroLatched && (nowUtc - _directEcZeroGpuLatchStartUtc!.Value).TotalSeconds >= 5.0;
            bool cooldownReady = !_lastWatchdogRewriteUtc.HasValue || (nowUtc - _lastWatchdogRewriteUtc.Value).TotalSeconds >= 15.0;
            zeroRpmLatchDetected = cooldownReady && (cpuTimedOut || gpuTimedOut);
        }
        else
        {
            _directEcZeroCpuLatchStartUtc = null;
            _directEcZeroGpuLatchStartUtc = null;
        }

        bool directWatchdogDiverged = _directEcOverrideActive
            && EvaluateWatchdog(
                nowUtc,
                emergencyActive: false,
                cpuDuty: equivCpuDuty,
                gpuDuty: equivGpuDuty,
                gpuTemp: telemetry.GpuTemp,
                targetCpuRpm: _fanFollower.LastTargetCpuRpm,
                targetGpuRpm: _fanFollower.LastTargetGpuRpm,
                measuredCpuRpm: telemetry.CpuRpm,
                measuredGpuRpm: telemetry.GpuRpm);

        if (!directWatchdogDiverged
            && !zeroRpmLatchDetected
            && _directEcConsecutiveWatchdogHits > 0
            && _watchdogCpuDivergeStartUtc == null
            && _watchdogGpuDivergeStartUtc == null
            && _lastWatchdogRewriteUtc.HasValue
            && (nowUtc - _lastWatchdogRewriteUtc.Value).TotalSeconds >= 5.0)
        {
            _directEcConsecutiveWatchdogHits = 0;
        }

        if (zeroRpmLatchDetected)
        {
            AppLogger.Log($"[DirectEC] Sustained 0-RPM latch detected (CPU {telemetry.CpuRpm} RPM, GPU {telemetry.GpuRpm} RPM); resetting WMI Auto and re-applying Direct-EC levels ({cpuLevel}/{gpuLevel}).");
            RestoreDirectEcToAutoLocked();
            _wmiFanOverrideLatched = true;
            _lastWatchdogRewriteUtc = nowUtc;
            _watchdogCpuDivergeStartUtc = null;
            _watchdogGpuDivergeStartUtc = null;
            _directEcZeroCpuLatchStartUtc = null;
            _directEcZeroGpuLatchStartUtc = null;
            _directEcConsecutiveWatchdogHits = 0;
        }
        else if (directWatchdogDiverged)
        {
            bool severeOverSpeedLatch =
                (telemetry.CpuRpm >= 5000 && telemetry.CpuRpm < 9500 && _fanFollower.LastTargetCpuRpm > 0 && telemetry.CpuRpm > _fanFollower.LastTargetCpuRpm + 1500.0)
                || (telemetry.GpuRpm >= 5000 && telemetry.GpuRpm < 9500 && _fanFollower.LastTargetGpuRpm > 0 && telemetry.GpuRpm > _fanFollower.LastTargetGpuRpm + 1500.0);

            if (!severeOverSpeedLatch && _directEcConsecutiveWatchdogHits == 0)
            {
                AppLogger.Log($"[DirectEC] Sustained RPM divergence detected (CPU {telemetry.CpuRpm}/{_fanFollower.LastTargetCpuRpm:F0}, GPU {telemetry.GpuRpm}/{_fanFollower.LastTargetGpuRpm:F0}); re-writing Direct-EC levels ({cpuLevel}/{gpuLevel}) without EC Auto drop.");
                _sentDirectEcCpuLevel = null;
                _sentDirectEcGpuLevel = null;
                _lastWatchdogRewriteUtc = nowUtc;
                _watchdogCpuDivergeStartUtc = null;
                _watchdogGpuDivergeStartUtc = null;
                _directEcConsecutiveWatchdogHits = 1;
            }
            else
            {
                AppLogger.Log($"[DirectEC] {(severeOverSpeedLatch ? "Severe over-speed latch" : "Consecutive RPM divergence")} detected (CPU {telemetry.CpuRpm}/{_fanFollower.LastTargetCpuRpm:F0}, GPU {telemetry.GpuRpm}/{_fanFollower.LastTargetGpuRpm:F0}); resetting WMI Auto and re-applying Direct-EC levels ({cpuLevel}/{gpuLevel}).");
                RestoreDirectEcToAutoLocked();
                _wmiFanOverrideLatched = true;
                _lastWatchdogRewriteUtc = nowUtc;
                _watchdogCpuDivergeStartUtc = null;
                _watchdogGpuDivergeStartUtc = null;
                _directEcZeroCpuLatchStartUtc = null;
                _directEcZeroGpuLatchStartUtc = null;
                _directEcConsecutiveWatchdogHits = 0;
            }
        }

        if (_directEcOverrideActive
            && _sentDirectEcCpuLevel == cpuLevel
            && _sentDirectEcGpuLevel == gpuLevel)
        {
            LogDiagnosticSample(mode, _runningFanProfile!.ControlMode, telemetry, cal);
            return;
        }

        if (!_directEcOverrideActive && (_wmiFanOverrideLatched || _wmiMaxFanLatched))
        {
            // Release any latched Acer WMI Manual/Max fan override (0xC30009 / 0x820009) before entering Direct-EC,
            // because Compal ENE 8051 EC firmware prioritizes WMI override over Direct-EC XRAM LUT levels.
            _hw.InvalidateFanTargets();
            if (_hw.SetFanMode(0, 0))
            {
                _wmiFanOverrideLatched = false;
                _wmiMaxFanLatched = false;
                (FanRetryWait ?? Thread.Sleep)(150);
            }
        }

        _fanOverrideActive = true;
        bool directWriteOk = _hw.TrySetDirectEcFanLevels(cpuLevel, gpuLevel);
        if (!directWriteOk && !_hw.LastDirectEcRejectedByThermalGuard && !_disposed)
        {
            (FanRetryWait ?? Thread.Sleep)(100);
            if (!_disposed)
                directWriteOk = _hw.TrySetDirectEcFanLevels(cpuLevel, gpuLevel);
        }

        if (directWriteOk)
        {
            _fanWriteInBackoff = false;
            _directEcOverrideActive = true;
            _sentDirectEcCpuLevel = cpuLevel;
            _sentDirectEcGpuLevel = gpuLevel;
            _sentCpuFan = null;
            _sentGpuFan = null;
            _sentManualZero = false;
            _sentCpuManualZero = false;
            _sentGpuManualZero = false;
            _autoFanModeApplied = _sentMaxFanMode = false;
        }
        else if (_hw.LastDirectEcRejectedByThermalGuard)
        {
            RestoreDirectEcToAutoLocked();
            _fanWriteInBackoff = false;
            AppLogger.Log($"[DirectEC] Live EC thermal guard active (CPU {telemetry.CpuTemp}°C); temporarily deferring to EC Auto without write-error backoff.");
        }
        else
        {
            RestoreDirectEcToAutoLocked();
            FanWriteFailed(nowUtc);
        }

        LogDiagnosticSample(mode, _runningFanProfile!.ControlMode, telemetry, cal);
    }

    public async Task ApplyFanProfileAsync()
    {
        await Task.Run(RestoreFanMode);
        lock (_fanControlGate)
        {
            if (_runningFanProfile == null || _fanWriteInBackoff)
                throw new InvalidOperationException("Fan settings could not be applied.");
        }
        DiagnosticMessage = "Fan settings saved; following the selected mode.";
    }

    public async Task<FanCalibrationResult> RunFanCalibrationAsync(
        IProgress<FanCalibrationProgress>? progress = null,
        System.Threading.CancellationToken cancellationToken = default,
        IProgress<string>? statusProgress = null)
    {
        bool restoredDirectEc = false;
        using var suspendCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellationToken = suspendCts.Token;
        lock (_fanControlGate)
        {
            if (_calibratingFans)
                return new FanCalibrationResult(false, FanCalibrationStatus.Cancelled, null, "Fan calibration is already running.");
            if (FanWritesBlocked)
                return new FanCalibrationResult(false, FanCalibrationStatus.Cancelled, null, "Fan calibration cancelled.");
            _fanCalibrationCts = suspendCts;
            if (_directEcOverrideActive || _hw.IsDirectEcFanControlSupported)
            {
                restoredDirectEc = RestoreDirectEcToAutoLocked();
            }
            DisengageQuietIdleBaseIfEngaged(_runningFanProfileMode);
            _calibratingFans = true;
            UpdateFanDemand();
        }

        // It would raise the Auto speeds that the calibration measures.
        await Task.Run(SyncCoolBoost);

        if (restoredDirectEc)
        {
            // Give EC fans a brief window to settle after leaving Direct-EC (e.g. 0 RPM -> Auto)
            // so Stage 1 WMI↔MMIO RPM cross-check doesn't sample mid-spinup transient deltas.
            try { await Task.Delay(2500, cancellationToken); }
            catch (OperationCanceledException)
            {
                lock (_fanControlGate) { _calibratingFans = false; _fanCalibrationCts = null; }
                UpdateFanDemand();
                await Task.Run(RestoreFanMode);
                return new FanCalibrationResult(false, FanCalibrationStatus.Cancelled, null, "Fan calibration cancelled.");
            }
        }

        byte originalPowerMode = _hw.TryGetPowerMode(out byte currentMode) && ProfileManager.IsSupportedMode(currentMode)
            ? currentMode
            : (ProfileManager.IsSupportedMode(ActivePowerMode) ? ActivePowerMode : (byte)0x01);

        try
        {
            // One-click best-capability verification:
            // On offline-verified Compal ENE 8051 candidates, run safe Stage 1 (WMI↔MMIO parity) +
            // Stage 2 (thermal-guarded micro-test + Auto restore). If verified, automatically enable
            // N-step Direct-EC PWM and save linear calibration so zero extra manual steps are needed.
            if (_hw.IsDirectEcCandidateHardware)
            {
                statusProgress?.Report("Verifying Compal Direct-EC PWM capability...");
                var ecVerify = await _hw.TryVerifyDirectEcAsync(statusProgress, cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                {
                    DiagnosticMessage = "Fan verification cancelled.";
                    return new FanCalibrationResult(false, FanCalibrationStatus.Cancelled, null, "Fan verification cancelled.");
                }

                if (ecVerify is { Passed: true })
                {
                    FanCalibrationData? existingCal = ResolveFanCalibration();
                    var directCal = NitroController.Core.Hardware.CompalDirectEcFanController.CreateLinearCalibration(
                        existingCal,
                        zeroRpmCapable: ecVerify.ZeroRpmVerified);
                    // It carries over the date of the previous calibration, or none at all.
                    directCal.CalibratedAtUtc = DateTime.UtcNow;

                    await Task.Run(() => ConfigurationService.Instance.Update(cfg =>
                    {
                        cfg.Fans.Calibration = directCal;
                        SetDirectEcFlagAcrossModes(cfg.Fans, enabled: true);
                    }));

                    DiagnosticMessage = ecVerify.Summary;
                    return new FanCalibrationResult(true, FanCalibrationStatus.Succeeded, directCal, ecVerify.Summary);
                }

                if (ecVerify is not null)
                {
                    AppLogger.Log($"[DirectEC] Verification fallback to standard WMI calibration: {ecVerify.Summary}");
                    statusProgress?.Report("Direct-EC not verified on this firmware; continuing with standard WMI calibration...");
                }
            }

            var service = new FanCalibrationService(
                _hw,
                ReadCalibrationTemperatures,
                () =>
                {
                    _hw.SetPowerMode(originalPowerMode);
                    _hw.InvalidateFanTargets();
                    _hw.SetFanMode(0, 0);
                });

            var result = await service.RunAsync(progress, cancellationToken);
            if (result.Success && result.Data != null)
            {
                bool directEcSupported = _hw.IsDirectEcFanControlSupported;
                await Task.Run(() => ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.Fans.Calibration = result.Data;
                    if (!directEcSupported)
                        SetDirectEcFlagAcrossModes(cfg.Fans, enabled: false);
                }));
                DiagnosticMessage = "Fan calibration completed and saved.";
            }
            else
            {
                DiagnosticMessage = result.Message;
            }
            return result;
        }
        finally
        {
            lock (_fanControlGate)
            {
                _calibratingFans = false;
                _fanCalibrationCts = null;
            }
            await Task.Run(RestoreFanMode);
        }
    }

    private static void SetDirectEcFlagAcrossModes(FanConfig fans, bool enabled)
    {
        fans.Eco.UseDirectEcFanControl = enabled;
        fans.Quiet.UseDirectEcFanControl = enabled;
        fans.Balanced.UseDirectEcFanControl = enabled;
        fans.Performance.UseDirectEcFanControl = enabled;
        fans.Turbo.UseDirectEcFanControl = enabled;
    }

    private (int CpuTempC, int GpuTempC) ReadCalibrationTemperatures()
    {
        if (_hw is ITelemetrySources sources)
        {
            var snap = TelemetryCollector.Read(TelemetryMetrics.Temperatures, sources, fanOnly: true);
            return (snap.CpuTemp ?? -1, snap.GpuTemp ?? -1);
        }
        if (_hw is MockHardwareService mock)
        {
            var t = mock.GetCurrentTelemetry();
            return (t.CpuTemp, t.GpuTemp);
        }
        return (-1, -1);
    }
}
