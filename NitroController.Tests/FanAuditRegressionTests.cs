using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class FanAuditRegressionTests
{
    [TestMethod]
    public void RampDown_FromAHighSpeed_DoesNotTakeSeveralTimesTheChosenSeconds()
    {
        static double SecondsUntilQuiet(double rpm)
        {
            double seconds = 0;
            for (; rpm > 1500 && seconds < 120; seconds++) rpm = FanCurveFollower.StepTransitionRpm(rpm, 0, 1.0, 6, 9);
            return seconds;
        }
        Assert.IsLessThan(14.0, SecondsUntilQuiet(5068)); // It was 23.
        // At a low speed the slow, quiet fall stays as it was.
        Assert.AreEqual(1300 - 1400.0 / 9, FanCurveFollower.StepTransitionRpm(1300, 0, 1.0, 6, 9), 0.01);
        // Shorter settings keep their own rate.
        Assert.AreEqual(5000 - 450, FanCurveFollower.StepTransitionRpm(5000, 0, 1.0, 2, 4), 0.01);
    }

    private sealed class FakeBridgeHardware : IHardwareService
    {
        public List<string> Calls { get; } = new();
        public ThermalLimits Limits { get; set; } = new(92, 87);
        public byte CurrentPowerMode { get; set; } = 0x04;
        public bool FailSetFanMode { get; set; }
        public bool DirectEcSupported { get; set; }
        public int FailDirectEcWriteCount { get; set; }
        public bool DirectEcThermalGuardRejected { get; set; }

        public bool IsDirectEcFanControlSupported => DirectEcSupported;
        public bool LastDirectEcRejectedByThermalGuard => DirectEcThermalGuardRejected;

        public bool TrySetDirectEcFanLevels(byte? cpuLevel, byte? gpuLevel)
        {
            if (FailDirectEcWriteCount > 0)
            {
                FailDirectEcWriteCount--;
                Calls.Add($"directEc-fail:{cpuLevel}/{gpuLevel}");
                return false;
            }
            Calls.Add($"directEc:{cpuLevel}/{gpuLevel}");
            return true;
        }

        public bool RestoreDirectEcFansToAuto()
        {
            Calls.Add("directEc:auto");
            return true;
        }

        public bool FailSafeModeSwitch { get; set; }

        public bool TrySetAntiCheatSafeMode(bool enabled)
        {
            Calls.Add($"safeMode:{enabled}");
            if (FailSafeModeSwitch) return false;
            DirectEcSupported = !enabled;
            return true;
        }

        public event EventHandler<byte>? PowerModeChanged { add { } remove { } }

        public ThermalLimits GetThermalLimits() => Limits;
        public bool IsDustDefenderSupported() => false;
        public bool IsDustDefenderRunning() => false;
        public void InvalidateFanTargets() => Calls.Add("invalidate");

        public bool SetFanMode(byte cpuMode, byte gpuMode)
        {
            if (FailSetFanMode)
            {
                Calls.Add($"mode-fail:{cpuMode}");
                return false;
            }
            Calls.Add($"mode:{cpuMode}");
            return true;
        }

        public bool SetFanSpeedsWithManualZero(byte cpuPercentage, byte gpuPercentage, bool cpuManualZero, bool gpuManualZero)
        {
            Calls.Add($"zero:{cpuManualZero}/{gpuManualZero}");
            return true;
        }

        public bool SetFanSpeeds(byte cpuPercentage, byte gpuPercentage)
        {
            Calls.Add($"speed:{cpuPercentage}/{gpuPercentage}");
            return true;
        }

        public bool SetQuietIdleBase(bool enable, byte userPowerMode, byte quietBaseMode = 0x01)
        {
            Calls.Add(enable
                ? $"quietIdle:true/{userPowerMode}/{quietBaseMode}"
                : $"quietIdle:false/{userPowerMode}");
            return true;
        }

        public bool SetPowerMode(byte mode)
        {
            CurrentPowerMode = mode;
            return true;
        }

        public bool TryGetPowerMode(out byte mode)
        {
            mode = CurrentPowerMode;
            return true;
        }

        public PowerSourceKind GetPowerSource() => PowerSourceKind.Ac;
        public int GetBatteryChargeLimit() => 1;
        public bool SetBatteryChargeLimit(int limitMode) => true;
        public int? GetGpuMuxMode() => 1;
        public bool SetGpuMuxMode(int muxMode) => true;
        public bool IsBiosDiscreteGpuActive => false;
        public bool IsDdsAvailable => false;
        public bool IsDdsSupported() => false;
        public DdsStatus? GetDdsStatus() => null;
        public bool HasDdsBlockers() => false;
        public (bool Success, string Message) SetDdsMode(DdsDisplayMode mode) => (false, "");
        public (bool Success, string Message) RestartDiscreteGpu() => (false, "");
        public void SetRgbStatic(byte zone, Color color) { }
        public void SetRgbAllZones(Color z1, Color z2, Color z3, Color z4) { }
        public void SetRgbAllZones(Color z1, Color z2, Color z3, Color z4, byte brightness) { }
        public void SetRgbHardwareEffect(int mode, byte r, byte g, byte b, byte brightness, byte speed, byte direction) { }
        public void SetRgbBrightness(byte brightness) { }
        public int? GetKeyboardBrightness() => 100;
        public void SetCoverLogoLighting(int mode, Color color, byte brightness, byte speed, bool enabled = true) { }
        public bool GetLcdOverdrive() => false;
        public bool SetLcdOverdrive(bool enable) => true;
        public bool GetBootSound() => false;
        public void SetBootSound(bool enable) { }
        public bool GetKbdBacklightTimeout() => false;
        public void SetKbdBacklightTimeout(bool enable) { }
        public void SetKbdBacklightTimeoutSeconds(int seconds) { }
        public int GetUsbChargingLevel() => 0;
        public void SetUsbChargingLevel(int percent) { }
        public bool GetBlueLightShield() => false;
        public int GetBlueLightShieldMode() => 0;
        public void SetBlueLightShield(bool enable) { }
        public void SetBlueLightShield(int mode) { }
        public int GetDisplayRefreshRate() => 165;
        public bool SetDisplayRefreshRate(int hz) => true;
        public List<int> GetSupportedRefreshRates() => [60, 165];
        public List<GpuProcessInfo> GetActiveGpuProcesses() => [];
        public bool KillProcess(uint pid) => false;
    }

    private static FanCalibrationData CreateAn51558Calibration()
    {
        var cal = new FanCalibrationData
        {
            RecommendedIdleEcMode = 0x00,
            QuietAutoCpuRpm = 2593,
            QuietAutoGpuRpm = 2857,
            BalancedAutoCpuRpm = 2727,
            BalancedAutoGpuRpm = 3191,
            Cpu = new SingleFanCalibration
            {
                MinQuietDuty = 1,
                MinQuietRpm = 4500,
                MinStableDuty = 1,
                MinStableRpm = 4500,
                MaxRpm = 7500,
                Points =
                [
                    new(0, 0),
                    new(1, 4500),
                    new(10, 4812),
                    new(20, 5143),
                    new(50, 5882),
                    new(55, 5882),
                    new(60, 6250),
                    new(65, 6250),
                    new(100, 7500)
                ]
            },
            Gpu = new SingleFanCalibration
            {
                MinQuietDuty = 1,
                MinQuietRpm = 4945,
                MinStableDuty = 1,
                MinStableRpm = 4945,
                MaxRpm = 7317,
                Points =
                [
                    new(0, 0),
                    new(1, 4945),
                    new(20, 5454),
                    new(50, 6000),
                    new(100, 7317)
                ]
            }
        };
        cal.Normalize();
        return cal;
    }

    private static MainViewModel CreateVm(
        FakeBridgeHardware hw,
        FanCalibrationData? cal,
        Func<long> tickProvider,
        Func<DateTime> utcProvider)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        SetField(vm, "_hw", hw);
        SetField(vm, "_fanControlGate", new object());
        SetField(vm, "_fanFollower", new FanCurveFollower());
        SetField(vm, "_ecAutoBridge", new EcAutoBridgePlanner());
        SetField(vm, "_resumeReapplyGate", new object());
        SetField(vm, "_activePowerMode", (byte)0x04);
        vm.FanWriteBackoffMs = [0, 0, 0];
        vm.FanRetryWait = _ => { };
        vm.FanTickMs = tickProvider;
        vm.FanUtcNow = utcProvider;
        vm.FanCalibrationProvider = () => cal;
        Invoke(vm, "ResetFanFollower");
        return vm;
    }

    private static void SetField(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private static T GetField<T>(object target, string field) =>
        (T)target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    private static bool GetRequiresFanTemperatures(MainViewModel vm) =>
        (bool)typeof(MainViewModel)
            .GetProperty("RequiresFanTemperatures", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(vm)!;

    private static object? Invoke(MainViewModel vm, string method, params object?[] args) =>
        typeof(MainViewModel).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, args);

    private static HardwareTelemetry MakeTelemetry(int cpuTemp, int gpuTemp, int cpuRpm, int gpuRpm) =>
        new(cpuTemp, gpuTemp, cpuRpm, gpuRpm, 7500, 7317, 100f, true, 0);

    // 1. Finding #1: Mode-switch deadlock
    [TestMethod]
    public async Task FanSettings_ThatCannotBeWritten_AreNotReportedAsSaved()
    {
        var vm = CreateVm(new FakeBridgeHardware { CurrentPowerMode = 0x04 }, CreateAn51558Calibration(), () => 1000, () => DateTime.UtcNow);
        byte mode = (byte)vm.ActivePowerMode;
        var original = FanCurveStorage.Load(mode);
        Assert.IsTrue(FanCurveStorage.Save(mode, original));
        try
        {
            var changed = original.Copy();
            changed.RampUpSeconds = original.RampUpSeconds == 7 ? 6 : 7;
            using (new System.IO.FileStream(NitroController.Core.Configuration.ConfigurationService.Instance.ConfigPath,
                System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
            {
                vm.SaveFanProfile(mode, changed);
                StringAssert.Contains(vm.DiagnosticMessage, "could not be saved");
                Assert.IsFalse(await vm.ApplyQuickFanModeAsync(original.ControlMode == FanControlMode.Max ? "Auto" : "Max"));
            }
            Assert.AreEqual(original.RampUpSeconds, FanCurveStorage.Load(mode).RampUpSeconds);
        }
        finally { Assert.IsTrue(FanCurveStorage.Save(mode, original), "Later tests need the old fan settings back."); }
    }

    [TestMethod]
    public void RestoreFanMode_MaxWithRampUp_AndCustomToAutoWithRampDown_KeepTelemetryActiveAndApplyMode()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var original = FanCurveStorage.Load(0x04);
        try
        {
            // Part A: Switching to Max with RampUpSeconds > 0 keeps RequiresFanTemperatures == true and applies mode:1.
            var maxProfile = FanCurveProfile.CreateDefault(0x04);
            maxProfile.ControlMode = FanControlMode.Max;
            maxProfile.RampUpSeconds = 4;
            FanCurveStorage.Save(0x04, maxProfile);

            SetField(vm, "_lastKnownCpuRpm", 2600);
            SetField(vm, "_lastKnownGpuRpm", 2850);
            SetField(vm, "_sentMaxFanMode", false);

            Invoke(vm, "RestoreFanMode");
            Assert.IsTrue(GetRequiresFanTemperatures(vm), "Pending Max mode with RampUpSeconds > 0 must keep fan temperatures active.");

            for (int i = 0; i < 10 && !hw.Calls.Contains("mode:1"); i++)
            {
                tickMs += 1000;
                utc = utc.AddSeconds(1);
                Invoke(vm, "ProcessFanCurves", MakeTelemetry(60, 50, 2600 + i * 500, 2850 + i * 500));
            }
            CollectionAssert.Contains(hw.Calls, "mode:1");
            Assert.IsTrue(GetField<bool>(vm, "_sentMaxFanMode"));

            // Part B: Switching from Custom to Auto with RampDownSeconds > 0 and SmartBoost null keeps RequiresFanTemperatures == true and applies mode:0.
            hw.Calls.Clear();
            var autoProfile = FanCurveProfile.CreateDefault(0x04);
            autoProfile.ControlMode = FanControlMode.Auto;
            autoProfile.RampDownSeconds = 4;
            FanCurveStorage.Save(0x04, autoProfile);

            SetField(vm, "_runningFanProfileMode", (byte)0x04);
            SetField(vm, "_fanOverrideActive", true);
            SetField(vm, "_autoFanModeApplied", false);
            SetField(vm, "_sentMaxFanMode", false);
            SetField(vm, "_smartBoost", null);
            SetField(vm, "_lastKnownCpuRpm", 4500);
            SetField(vm, "_lastKnownGpuRpm", 4945);

            Invoke(vm, "RestoreFanMode");
            Assert.IsTrue(GetRequiresFanTemperatures(vm), "Pending Auto mode with RampDownSeconds > 0 must keep fan temperatures active.");

            for (int i = 0; i < 10 && !hw.Calls.Contains("mode:0"); i++)
            {
                tickMs += 1000;
                utc = utc.AddSeconds(1);
                Invoke(vm, "ProcessFanCurves", MakeTelemetry(55, 50, 4500, 4945));
            }
            CollectionAssert.Contains(hw.Calls, "mode:0");
            Assert.IsTrue(GetField<bool>(vm, "_autoFanModeApplied"));
        }
        finally
        {
            Assert.IsTrue(FanCurveStorage.Save(0x04, original), "Later tests need the old fan settings back.");
        }
    }

    // 2. Finding #2: Emergency during backoff & SensorLoss retry
    [TestMethod]
    public void EmergencyBypassesBackoff_AndSensorLossFailsafeFailureEntersRetryWithoutLatching()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 4,
            RampDownSeconds = 4,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = true,
            CpuPoints = [new(72, 0), new(75, 4500), new(90, 7500)],
            GpuPoints = [new(72, 0), new(75, 4945), new(85, 7317)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", profile);

        // Critical CPU 100C during active backoff must bypass backoff and immediately apply 100/100.
        SetField(vm, "_nextFanRetryUtc", (DateTime?)utc.AddSeconds(10));
        SetField(vm, "_fanWriteInBackoff", true);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(100, 50, 3000, 3000));
        CollectionAssert.Contains(hw.Calls, "speed:100/100");

        // Critical GPU 91C during active backoff must also bypass backoff and immediately apply 100/100.
        hw.Calls.Clear();
        Invoke(vm, "ResetFanFollower");
        // The reset also drops the profile; without this the test would use whatever is in the shared settings file.
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", profile);
        SetField(vm, "_sentCpuFan", null);
        SetField(vm, "_sentGpuFan", null);
        SetField(vm, "_nextFanRetryUtc", (DateTime?)utc.AddSeconds(10));
        SetField(vm, "_fanWriteInBackoff", true);
        tickMs += 1000;
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(60, 91, 3000, 3000));
        CollectionAssert.Contains(hw.Calls, "speed:100/100");

        // EngageSensorLossFailsafe when SetFanMode(0, 0) fails must NOT latch _sensorLossFailsafeActive and must enter backoff.
        hw.Calls.Clear();
        hw.FailSetFanMode = true;
        SetField(vm, "_nextFanRetryUtc", null);
        SetField(vm, "_fanWriteInBackoff", false);
        Invoke(vm, "EngageSensorLossFailsafe", (byte)0x04, utc);

        Assert.IsFalse(vm.IsSensorLossFailsafeActive);
        Assert.IsTrue(GetField<bool>(vm, "_fanWriteInBackoff"));
        Assert.IsNotNull(GetField<DateTime?>(vm, "_nextFanRetryUtc"));
    }

    // 3. Finding #3: Custom-mode 1s spike immunity
    [TestMethod]
    public void CustomMode_Sustained84C_WithSingle1s86CSpike_DoesNotRampToward5600Rpm()
    {
        var cal = CreateAn51558Calibration();
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 6,
            RampDownSeconds = 6,
            CooldownDwellSeconds = 4,
            HysteresisCelsius = 4,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = true,
            CpuPoints = [new(72, 0), new(75, 4500), new(84, 4500), new(86, 5600), new(92, 7500)],
            GpuPoints = [new(72, 0), new(75, 4945), new(86, 6400)]
        };

        long nowMs = 1000;
        for (int i = 0; i < 6; i++)
        {
            follower.EvaluateClosedLoop(84, 60, 4500, 4945, profile, cal, nowMs: nowMs);
            nowMs += 1000;
        }
        Assert.AreEqual(4500.0, follower.LastTargetCpuRpm, 25.0);

        // Single 1s 86C spike then back to 84C
        follower.EvaluateClosedLoop(86, 60, 4500, 4945, profile, cal, nowMs: nowMs);
        nowMs += 1000;
        follower.EvaluateClosedLoop(84, 60, 4500, 4945, profile, cal, nowMs: nowMs);

        Assert.IsLessThan(4600.0, follower.LastTargetCpuRpm,
            $"Single 1s 86C spike must not ramp target toward 5600 RPM (got {follower.LastTargetCpuRpm:F0}).");
    }

    // 4. Finding #4: EC Auto 73-74C hold & 75C exit
    [TestMethod]
    public void EcAutoBelowMin_Holds73And74C_AndExitsTo4500RpmAtSustained75C()
    {
        var cal = CreateAn51558Calibration();
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 6,
            RampDownSeconds = 6,
            CooldownDwellSeconds = 4,
            HysteresisCelsius = 2,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = true,
            CpuPoints = [new(72, 0), new(75, 4500), new(85, 6000)],
            GpuPoints = [new(72, 0), new(75, 4945), new(85, 6400)]
        };

        long nowMs = 1000;
        var (d0, _, _) = follower.EvaluateClosedLoop(70, 55, 2593, 2857, profile, cal, nowMs: nowMs);
        Assert.AreEqual(0, d0);

        for (int i = 0; i < 5; i++)
        {
            nowMs += 1000;
            var (d73, _, _) = follower.EvaluateClosedLoop(73, 55, 2593, 2857, profile, cal, nowMs: nowMs);
            Assert.AreEqual(0, d73, "73C must remain in EC Auto (0%).");
        }

        for (int i = 0; i < 5; i++)
        {
            nowMs += 1000;
            var (d74, _, _) = follower.EvaluateClosedLoop(74, 55, 2593, 2857, profile, cal, nowMs: nowMs);
            Assert.AreEqual(0, d74, "74C must remain in EC Auto (0%).");
        }

        int d75 = 0;
        for (int i = 0; i < 8; i++)
        {
            nowMs += 1000;
            (d75, _, _) = follower.EvaluateClosedLoop(75, 55, 2593, 2857, profile, cal, nowMs: nowMs);
            if (d75 > 0)
                break;
        }
        Assert.IsGreaterThan(0, d75, "Sustained 75C must exit EC Auto.");
        Assert.AreEqual(4500.0, follower.LastTargetCpuRpm, 25.0);
    }

    // 5. Finding #6: Auto Anti-Throttle hold band
    [TestMethod]
    public void AutoAntiThrottle_EngagesAt82C_HoldsAt79C_AndReleasesAt77C()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04, Limits = new ThermalLimits(92, 87) };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var sb = new SmartBoostController(_ => { }, () => tickMs) { IsEnabled = true };
        SetField(vm, "_smartBoost", sb);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Auto,
            RampUpSeconds = 2,
            RampDownSeconds = 2,
            CooldownDwellSeconds = 2,
            MinRpmFloor = 4500
        });

        // Engage at 82C (CpuLimitC = 92 => window 80..86C)
        for (int i = 0; i < 4; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(82, 55, 4500, 4945));
        }
        Assert.IsTrue(GetField<bool>(vm, "_autoAntiThrottleActive"));
        Assert.IsFalse(GetField<bool>(vm, "_autoFanModeApplied"));

        // Hover at 79C (78-80C hold band for CpuLimitC = 92) -> must keep manual floor active, not drop to mode:0
        hw.Calls.Clear();
        for (int i = 0; i < 8; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(79, 55, 4500, 4945));
        }
        Assert.IsTrue(GetField<bool>(vm, "_autoAntiThrottleActive"), "79C is inside 78-80C hold band and must keep manual floor active.");
        CollectionAssert.DoesNotContain(hw.Calls, "mode:0");

        // Drop to <= 77C -> must release back to mode:0 after dwell/ramp
        for (int i = 0; i < 12 && !hw.Calls.Contains("mode:0"); i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(76, 55, 4500, 4945));
        }
        Assert.IsFalse(GetField<bool>(vm, "_autoAntiThrottleActive"));
        CollectionAssert.Contains(hw.Calls, "mode:0");
    }

    [TestMethod]
    public void AutoAntiThrottle_WithDirectEc_KeepsControlBetweenSamples_AndReleasesOnce()
    {
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04, Limits = new ThermalLimits(92, 87), DirectEcSupported = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, CreateAn51558Calibration(), () => tickMs, () => utc);
        SetField(vm, "_smartBoost", new SmartBoostController(_ => { }, () => tickMs) { IsEnabled = true });
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Auto,
            UseDirectEcFanControl = true,
            RampUpSeconds = 2,
            RampDownSeconds = 2,
            CooldownDwellSeconds = 2
        });
        void Pass(int cpuTemp, int gpuTemp)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(cpuTemp, gpuTemp, 4500, 4945));
        }

        for (int i = 0; i < 10; i++) Pass(84, 55);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:auto", string.Join(", ", hw.Calls));
        Assert.IsFalse(hw.Calls.Exists(c => c.StartsWith("directEc:") && (c.EndsWith("/0") || c.Contains(":0/"))),
            "Level 0 stops a fan; it is not Auto: " + string.Join(", ", hw.Calls));

        // The EC refuses the level because it is too hot: the fans must not stay at the old level.
        hw.DirectEcThermalGuardRejected = true;
        hw.FailDirectEcWriteCount = 1;
        SetField(vm, "_sentDirectEcCpuLevel", (byte?)1);
        Pass(84, 55);
        Assert.IsFalse(GetField<bool>(vm, "_directEcOverrideActive"));
        hw.DirectEcThermalGuardRejected = false;
        Pass(84, 55);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));

        // An emergency goes through WMI, which only works once Direct-EC is released.
        hw.Calls.Clear();
        Pass(100, 55);
        int released = hw.Calls.IndexOf("directEc:auto");
        Assert.IsGreaterThanOrEqualTo(0, released);
        Assert.IsGreaterThan(released, hw.Calls.IndexOf("speed:100/100"));

        for (int i = 0; i < 4; i++) Pass(84, 55);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));
        hw.Calls.Clear();
        for (int i = 0; i < 25; i++) Pass(60, 45);
        Assert.IsFalse(GetField<bool>(vm, "_directEcOverrideActive"));
        Assert.HasCount(1, hw.Calls.FindAll(c => c == "directEc:auto"));
        Assert.IsTrue(GetField<bool>(vm, "_autoFanModeApplied"));
    }

    [TestMethod]
    public void HotStalledFan_InMaxMode_GetsMaxAgain()
    {
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, CreateAn51558Calibration(), () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile { ControlMode = FanControlMode.Max, RampUpSeconds = 0 });
        void Pass(int cpuRpm)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(75, 55, cpuRpm, 7000));
        }

        Pass(7000);
        CollectionAssert.Contains(hw.Calls, "mode:1");
        hw.Calls.Clear();
        for (int i = 0; i < 5; i++) Pass(0);
        CollectionAssert.Contains(hw.Calls, "mode:0");
        Assert.IsGreaterThan(hw.Calls.IndexOf("mode:0"), hw.Calls.LastIndexOf("mode:1"), string.Join(", ", hw.Calls));
    }

    [TestMethod]
    public void HotStalledFan_InAutoMode_KeepsTheKickForAFewSeconds()
    {
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, CreateAn51558Calibration(), () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile { ControlMode = FanControlMode.Auto, RampDownSeconds = 0 });
        void Pass(int cpuRpm)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(86, 55, cpuRpm, 3000));
        }

        Pass(3000);
        for (int i = 0; i < 3; i++) Pass(0);
        Assert.AreEqual("speed:90/90", hw.Calls[^1], string.Join(", ", hw.Calls));
        Assert.IsTrue(GetRequiresFanTemperatures(vm), "The kick has to be taken back later.");
        for (int i = 0; i < 6; i++) Pass(6000);
        Assert.AreEqual("mode:0", hw.Calls[^1]);
        Assert.IsTrue(GetField<bool>(vm, "_autoFanModeApplied"));
        Assert.IsFalse(GetField<bool>(vm, "_fanOverrideActive"));
    }

    // 6. Finding #7: Sleeping dGPU (gpuTemp <= 0) at 84C CPU
    [TestMethod]
    public void SleepingDgpu_At84CCpu_DoesNotTripGpuHardOverrideOrJumpTo6200Rpm()
    {
        var cal = CreateAn51558Calibration();
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CooldownDwellSeconds = 0,
            HysteresisCelsius = 0,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = true,
            CpuPoints = [new(72, 0), new(75, 4500), new(85, 5200), new(92, 7500)],
            GpuPoints = [new(72, 0), new(75, 4945), new(84, 6200), new(87, 7317)]
        };

        follower.EvaluateClosedLoop(84, 0, 4500, 4945, profile, cal, nowMs: 1000);
        Assert.IsLessThan(5800.0, follower.LastTargetGpuRpm,
            $"Sleeping dGPU (gpuTemp=0) at 84C CPU must not trip GPU HardOverride or jump to 6200 RPM (got {follower.LastTargetGpuRpm:F0}).");
    }

    // 7. Finding #8: Soft-release no 6s stall on AN515-58
    [TestMethod]
    public void CustomToAuto_An51558_From4500Rpm_HandsOffToMode0ImmediatelyWithout6sOf1PercentWrites()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        SetField(vm, "_fanOverrideActive", true);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Auto,
            RampDownSeconds = 6
        });
        SetField(vm, "_autoFanModeApplied", false);

        Invoke(vm, "ProcessFanCurves", MakeTelemetry(55, 50, 4500, 4945));

        CollectionAssert.Contains(hw.Calls, "mode:0");
        CollectionAssert.DoesNotContain(hw.Calls, "speed:1/1");
        Assert.IsTrue(GetField<bool>(vm, "_autoFanModeApplied"));
    }

    // 8. Finding #9: Calibration plateau >30% duty
    [TestMethod]
    public void CalibratedGearPlateau_Above30Percent_HoldsDutyWithoutPiHunting()
    {
        var cal = CreateAn51558Calibration();
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CooldownDwellSeconds = 0,
            HysteresisCelsius = 0,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = false,
            CpuPoints = [new(40, 4500), new(80, 5882), new(95, 7500)],
            GpuPoints = [new(40, 4945), new(80, 6000), new(95, 7317)]
        };

        var duties = new List<int>();
        long nowMs = 1000;
        for (int i = 0; i < 6; i++)
        {
            var (cpuDuty, _, _) = follower.EvaluateClosedLoop(80, 60, 5882, 6000, profile, cal, nowMs: nowMs);
            duties.Add(cpuDuty);
            nowMs += 1000;
        }

        Assert.IsTrue(duties[0] is >= 50 and <= 55, $"Expected duty on 50-55% plateau, got {duties[0]}%.");
        for (int i = 1; i < duties.Count; i++)
            Assert.AreEqual(duties[0], duties[i], "Calibrated gear plateau must hold steady without PI hunting.");
    }

    // 9. Finding #11: _ecLatchReliefActive when 0x01 already engaged
    [TestMethod]
    public void EvaluateOverSpeedLatchRelief_WhenQuietIdle0x01AlreadyEngaged_SetsEcLatchReliefActiveAndKeeps0x01OnMidLoad()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CooldownDwellSeconds = 0,
            HysteresisCelsius = 0,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = true,
            SafeQuietIdleBase = true,
            CpuPoints = [new(72, 0), new(75, 4500), new(90, 7500)],
            GpuPoints = [new(72, 0), new(75, 4945), new(88, 7317)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", profile);
        SetField(vm, "_quietIdleBaseEngaged", true);
        SetField(vm, "_quietIdleBaseMode", (byte)0x01);
        SetField(vm, "_ecLatchReliefActive", false);

        var follower = GetField<FanCurveFollower>(vm, "_fanFollower");
        follower.EvaluateClosedLoop(76, 52, 4500, 4945, profile, cal, nowMs: tickMs);

        var latchedTelemetry = MakeTelemetry(76, 52, 6200, 4945);
        Invoke(vm, "EvaluateOverSpeedLatchRelief", utc, (byte)0x04, 10, 10, false, latchedTelemetry, 52, cal, hw.Limits);
        bool triggered = (bool)Invoke(vm, "EvaluateOverSpeedLatchRelief", utc.AddSeconds(6), (byte)0x04, 10, 10, false, latchedTelemetry, 52, cal, hw.Limits)!;

        Assert.IsTrue(triggered);
        Assert.IsTrue(GetField<bool>(vm, "_ecLatchReliefActive"), "_ecLatchReliefActive must become true even when 0x01 was already engaged.");

        // Subsequent mid-load ticks must NOT disengage 0x01.
        hw.Calls.Clear();
        for (int i = 0; i < 4; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(7 + i);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(68, 55, 4500, 4945));
        }

        Assert.IsTrue(GetField<bool>(vm, "_quietIdleBaseEngaged"));
        CollectionAssert.DoesNotContain(hw.Calls, "quietIdle:false/4");
    }

    [TestMethod]
    public void DirectEc_AllowZeroHysteresis_IgnoresSingleSpike_AndUsesGentleFloorInsteadOfEcAuto()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01, DirectEcSupported = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            AllowZeroRpmSilentIdle = true,
            UseEcAutoBelowMin = true,
            SafeQuietIdleBase = true,
            RampUpSeconds = 6,
            RampDownSeconds = 6,
            CooldownDwellSeconds = 4,
            HysteresisCelsius = 4,
            MinRpmFloor = 1250,
            CpuPoints = [new(64, 0), new(68, 1800), new(90, 6200)],
            GpuPoints = [new(59, 0), new(64, 1800), new(85, 6200)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", profile);

        // 1. Cool idle -> enters Direct-EC 0/0 without touching SafeQuietIdleBase.
        for (int i = 0; i < 3; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(55, 45, 0, 0));
        }
        CollectionAssert.Contains(hw.Calls, "directEc:0/0");
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:auto");
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));

        // 2. Single-tick 66C CPU spike -> median stays 55C, so 0/0 is preserved with no EC Auto drop.
        hw.Calls.Clear();
        tickMs += 1000;
        utc = utc.AddSeconds(1);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(66, 45, 0, 0));
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:auto");
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:15/15");
        Assert.IsTrue(GetField<bool>(vm, "_directEcZeroRpmAllowed"));

        // 3. 65C CPU (still below 68C curve knee so follower outputs 0/0): a few seconds change nothing...
        hw.Calls.Clear();
        void Warm(int cpu, int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                tickMs += 1000;
                utc = utc.AddSeconds(1);
                Invoke(vm, "ProcessFanCurves", MakeTelemetry(cpu, 45, 0, 0));
            }
        }
        Warm(65, 8);
        Assert.IsTrue(GetField<bool>(vm, "_directEcZeroRpmAllowed"));
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:15/15");
        Warm(55, 3); // ...and the time starts anew after a cool moment.
        Warm(65, 8);
        Assert.IsTrue(GetField<bool>(vm, "_directEcZeroRpmAllowed"));

        // Lasting CPU warmth commands the gentle floor for the CPU fan only, NOT directEc:auto.
        Warm(65, 5);
        Assert.IsFalse(GetField<bool>(vm, "_directEcZeroRpmAllowed"));
        CollectionAssert.Contains(hw.Calls, "directEc:15/0");
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:15/15");
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:auto");
        Assert.AreEqual(FanOverrideReason.WarmIdle, vm.ActiveFanOverrideReason, "The window must say why the fans turn.");

        // 4. Drops to 63C -> inside 61..65C hysteresis band, stays at gentle floor (does not oscillate to 0/0).
        hw.Calls.Clear();
        for (int i = 0; i < 3; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(63, 45, 1400, 1400));
        }
        Assert.IsFalse(GetField<bool>(vm, "_directEcZeroRpmAllowed"));
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:0/0");

        // 5. Drops to 61C (GPU <= 54C) -> re-allows 0 RPM and writes 0/0.
        hw.Calls.Clear();
        for (int i = 0; i < 3; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(61, 45, 1400, 1400));
        }
        Assert.IsTrue(GetField<bool>(vm, "_directEcZeroRpmAllowed"));
        CollectionAssert.Contains(hw.Calls, "directEc:0/0");
        Assert.AreEqual(FanOverrideReason.Curve, vm.ActiveFanOverrideReason);

        // 6. A really hot reading does not wait.
        Warm(86, 1);
        Assert.IsFalse(GetField<bool>(vm, "_directEcZeroRpmAllowed"));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void GpuFan_StaysOffWhileOnlyTheCpuIsWarm(bool directEc)
    {
        var cal = CreateAn51558Calibration();
        cal.ManualZeroStopsFans = true;
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04, DirectEcSupported = directEc };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = directEc,
            AllowZeroRpmSilentIdle = true,
            UseEcAutoBelowMin = true,
            RampUpSeconds = 1,
            RampDownSeconds = 1,
            CpuPoints = [new(40, 5000), new(90, 6200)],
            GpuPoints = [new(75, 0), new(80, 3000), new(87, 6200)]
        };
        SetField(vm, "_runningFanProfile", profile);

        bool GpuOff(int cpu, int gpu)
        {
            for (int i = 0; i < 15; i++)
            {
                tickMs += 1000;
                utc = utc.AddSeconds(1);
                Invoke(vm, "ProcessFanCurves", MakeTelemetry(cpu, gpu, 2500, 0));
            }
            return directEc
                ? GetField<byte?>(vm, "_sentDirectEcGpuLevel") == 0 && GetField<byte?>(vm, "_sentDirectEcCpuLevel") > 0
                : GetField<bool>(vm, "_sentGpuManualZero");
        }

        Assert.IsTrue(GpuOff(50, 40), "Cool.");
        Assert.IsTrue(GpuOff(74, 45), "Only the CPU is warm.");
        Assert.IsTrue(GpuOff(74, 0), "The GPU sleeps.");
        Assert.IsFalse(GpuOff(80, 45), "A hot CPU needs both fans.");
        Assert.IsFalse(GpuOff(75, 45), "Not yet cool enough to stop again.");
        Assert.IsTrue(GpuOff(70, 45), "Cool enough again.");
        Assert.IsFalse(GpuOff(60, 60), "A warm GPU needs its fan.");
        Assert.IsFalse(GpuOff(60, 0), "It fell asleep warm, so it is not cool yet.");
        Assert.IsTrue(GpuOff(60, 0), "It has slept long enough to cool down.");
        Assert.IsFalse(GpuOff(60, 60), "Warm again.");
        Assert.IsTrue(GpuOff(60, 50), "The GPU has cooled down.");
        profile.AllowZeroRpmSilentIdle = false;
        Assert.IsFalse(GpuOff(60, 45), "0 RPM was not chosen.");
    }

    [TestMethod]
    public void AntiCheatSafeMode_ReleasesDirectEcBeforeSwitching_AndRefusesWhileFansAreLatchedOrCalibrating()
    {
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01, DirectEcSupported = true, FailSafeModeSwitch = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, CreateAn51558Calibration(), () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            MinRpmFloor = 1250,
            CpuPoints = [new(40, 1800), new(68, 3000), new(90, 6200)],
            GpuPoints = [new(40, 1800), new(64, 3000), new(85, 6200)]
        });

        void Tick()
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(60, 50, 2500, 2500));
        }

        for (int i = 0; i < 3; i++) Tick();
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));

        // Fans could not be released: mode must stay off and Direct-EC stays owned so it is rewritten.
        Assert.IsFalse((bool)Invoke(vm, "TrySwitchAntiCheatSafeMode", true)!);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));
        hw.Calls.Clear();
        Tick();
        Assert.IsTrue(hw.Calls.Any(c => c.StartsWith("directEc:", StringComparison.Ordinal)));

        // Calibration owns the driver: hardware must not even be asked.
        hw.FailSafeModeSwitch = false;
        SetField(vm, "_calibratingFans", true);
        hw.Calls.Clear();
        Assert.IsFalse((bool)Invoke(vm, "TrySwitchAntiCheatSafeMode", true)!);
        Assert.IsEmpty(hw.Calls);
        SetField(vm, "_calibratingFans", false);

        // Successful switch: ownership is dropped and the curve continues through WMI, not Direct-EC.
        Assert.IsTrue((bool)Invoke(vm, "TrySwitchAntiCheatSafeMode", true)!);
        Assert.IsFalse(GetField<bool>(vm, "_directEcOverrideActive"));
        hw.Calls.Clear();
        for (int i = 0; i < 3; i++) Tick();
        Assert.IsFalse(hw.Calls.Any(c => c.StartsWith("directEc", StringComparison.Ordinal)));
        Assert.IsTrue(hw.Calls.Any(c => c.StartsWith("speed:", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ImportedSafeMode_IsAppliedAtOnce_AndTheFileKeepsTheRealStateWhenItCannotBe()
    {
        var config = NitroController.Core.Configuration.ConfigurationService.Instance;
        bool Saved() => config.GetCurrent().General.AntiCheatSafeMode;
        var hw = new FakeBridgeHardware { FailSafeModeSwitch = true };
        var vm = CreateVm(hw, CreateAn51558Calibration(), () => 1000, () => DateTime.UtcNow);

        config.Update(cfg => cfg.General.AntiCheatSafeMode = true);
        Assert.IsFalse(vm.ApplyImportedSafeMode());
        Assert.IsFalse(vm.IsAntiCheatSafeModeEnabled);
        Assert.IsFalse(Saved());

        hw.FailSafeModeSwitch = false;
        config.Update(cfg => cfg.General.AntiCheatSafeMode = true);
        Assert.IsTrue(vm.ApplyImportedSafeMode());
        Assert.IsTrue(vm.IsAntiCheatSafeModeEnabled);
        Assert.IsTrue(Saved());
        CollectionAssert.Contains(hw.Calls, "safeMode:True");
        config.Update(cfg => cfg.General.AntiCheatSafeMode = false);
    }

    [TestMethod]
    public void DirectEcProfile_RunningThroughWmi_UsesWmiRpmFloor_AndDoesNotThrashWatchdog()
    {
        // Direct-EC verification stores its linear table as the shared calibration, so Safe Mode sees it too.
        var cal = NitroController.Core.Hardware.CompalDirectEcFanController.CreateLinearCalibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01, DirectEcSupported = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            UseEcAutoBelowMin = false,
            MinRpmFloor = 1228,
            CpuPoints = [new(60, 0), new(62, 1500), new(94, 6500)],
            GpuPoints = [new(54, 0), new(56, 1500), new(86, 6200)]
        });

        void Tick(int cpuRpm, int gpuRpm)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(47, 43, cpuRpm, gpuRpm));
        }

        for (int i = 0; i < 40; i++) Tick(1228, 1228);
        var follower = GetField<FanCurveFollower>(vm, "_fanFollower");
        Assert.AreEqual(1228.0, follower.LastTargetCpuRpm, 1.0, "Direct-EC keeps its lower floor.");

        Assert.IsTrue((bool)Invoke(vm, "TrySwitchAntiCheatSafeMode", true)!);

        // RPMs measured on an AN515-58 in Safe Mode while WMI was commanded to the minimum.
        for (int i = 0; i < 30; i++) Tick(1851, 1796);
        Assert.AreEqual(FanCurveFollower.SafetyMinRpmFloor, follower.LastTargetCpuRpm, 1.0);
        Assert.AreEqual(FanCurveFollower.SafetyMinRpmFloor, follower.LastTargetGpuRpm, 1.0);

        hw.Calls.Clear();
        for (int i = 0; i < 60; i++) Tick(1851, 1796);
        CollectionAssert.DoesNotContain(hw.Calls, "invalidate");
        CollectionAssert.DoesNotContain(hw.Calls, "mode:0");

        // The EC may hold the fans well above the target; rewriting the lowest duty cannot slow them down.
        for (int i = 0; i < 30; i++) Tick(2586, 2459);
        hw.Calls.Clear();
        for (int i = 0; i < 60; i++) Tick(2857, 2777);
        CollectionAssert.DoesNotContain(hw.Calls, "invalidate");
        CollectionAssert.DoesNotContain(hw.Calls, "mode:0");

        // A stopped fan and a severe over-speed latch must still be recovered at the lowest duty.
        for (int i = 0; i < 20; i++) Tick(0, 1796);
        CollectionAssert.Contains(hw.Calls, "invalidate");
        for (int i = 0; i < 20; i++) Tick(1851, 1796);
        hw.Calls.Clear();
        for (int i = 0; i < 20; i++) Tick(6200, 1796);
        CollectionAssert.Contains(hw.Calls, "mode:0");

        // Leaving Safe Mode hands the same profile back to Direct-EC and its floor.
        Assert.IsTrue((bool)Invoke(vm, "TrySwitchAntiCheatSafeMode", false)!);
        for (int i = 0; i < 40; i++) Tick(1228, 1228);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));
        Assert.AreEqual(1228.0, follower.LastTargetCpuRpm, 1.0);
    }

    [TestMethod]
    public void OverSpeedJustAboveLowestDuty_IsNotRewrittenAgainWhenTheFirstRewriteDidNotHelp()
    {
        // Seen on an AN515-58 in Safe Mode: 17-18% commanded, 16% is the lowest duty, the EC holds about 2450 RPM.
        var cal = NitroController.Core.Hardware.CompalDirectEcFanController.CreateLinearCalibration();
        cal.Cpu.MinQuietDuty = cal.Cpu.MinStableDuty = 1;
        cal.Gpu.MinQuietDuty = cal.Gpu.MinStableDuty = 1;
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 26, 15, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);
        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseEcAutoBelowMin = false,
            MinRpmFloor = 1600,
            CpuPoints = [new(60, 0), new(62, 1600), new(94, 6500)],
            GpuPoints = [new(54, 0), new(56, 1600), new(86, 6200)]
        });

        int Count(string call, int seconds, int cpuRpm, int gpuRpm)
        {
            hw.Calls.Clear();
            for (int i = 0; i < seconds; i++)
            {
                tickMs += 1000;
                utc = utc.AddSeconds(1);
                Invoke(vm, "ProcessFanCurves", MakeTelemetry(47, 43, cpuRpm, gpuRpm));
            }
            return hw.Calls.Count(c => c == call);
        }

        Count("invalidate", 60, 1600, 1600);
        int duty = GetField<int?>(vm, "_sentCpuFan") ?? 0;
        Assert.IsGreaterThan(cal.Cpu.MinQuietDuty, duty, "The case under test is a duty above the lowest one.");

        // The first rewrite is allowed; the same one is not repeated until the retry time.
        Assert.AreEqual(1, Count("invalidate", 240, 2450, 2420));
        Assert.AreEqual(1, Count("invalidate", 240, 2470, 2400));

        // Slightly faster fans also get one Auto reset, not one every few seconds.
        Count("mode:0", 60, 1600, 1600);
        Assert.AreEqual(1, Count("mode:0", 240, 2564, 2521));

        // A clearly faster fan is handled again without waiting.
        Assert.AreEqual(1, Count("mode:0", 25, 3300, 2521));

        // Once the fans settle, the next over-speed is a new one.
        Count("invalidate", 30, 1600, 1600);
        Assert.IsGreaterThanOrEqualTo(1, Count("invalidate", 30, 2450, 2420));

        // Stopped fans and severe over-speed keep their fast, repeated recovery.
        Assert.IsGreaterThanOrEqualTo(2, Count("invalidate", 60, 0, 2420));
        Assert.IsGreaterThanOrEqualTo(2, Count("mode:0", 60, 6200, 2420));
    }

    [TestMethod]
    public void DirectEc_TransientWriteFailure_RetriesOnceBeforeBackoff_AndCachesLinearCalibration()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01, DirectEcSupported = true, FailDirectEcWriteCount = 1 };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            AllowZeroRpmSilentIdle = true,
            UseEcAutoBelowMin = true,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CpuPoints = [new(64, 0), new(70, 2200)],
            GpuPoints = [new(59, 0), new(70, 2200)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", profile);

        // Single transient write failure recovers on immediate retry without entering backoff or dropping to EC Auto.
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(50, 45, 0, 0));
        CollectionAssert.AreEqual(new[] { "directEc-fail:0/0", "directEc:0/0" }, hw.Calls);
        Assert.IsTrue(GetField<bool>(vm, "_directEcOverrideActive"));
        Assert.IsFalse(GetField<bool>(vm, "_fanWriteInBackoff"));

        var cached1 = GetField<FanCalibrationData>(vm, "_cachedDirectEcLinearCal");
        tickMs += 1000;
        utc = utc.AddSeconds(1);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(51, 45, 0, 0));
        var cached2 = GetField<FanCalibrationData>(vm, "_cachedDirectEcLinearCal");
        Assert.AreSame(cached1, cached2, "Direct-EC linear calibration must be cached across ticks.");

        // Two consecutive write failures fall back to EC Auto and enter 10s backoff.
        hw.Calls.Clear();
        hw.FailDirectEcWriteCount = 2;
        tickMs += 1000;
        utc = utc.AddSeconds(1);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(72, 45, 0, 0));
        CollectionAssert.Contains(hw.Calls, "directEc:auto");
        Assert.IsTrue(GetField<bool>(vm, "_fanWriteInBackoff"));
    }

    [TestMethod]
    public void DirectEc_SkipsSafeQuietIdleBase_AndDisengagesIfPreviouslyEngaged()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x05, DirectEcSupported = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            AllowZeroRpmSilentIdle = true,
            UseEcAutoBelowMin = true,
            SafeQuietIdleBase = true,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CpuPoints = [new(64, 0), new(70, 2200)],
            GpuPoints = [new(59, 0), new(70, 2200)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x05);
        SetField(vm, "_runningFanProfile", profile);
        SetField(vm, "_quietIdleBaseEngaged", true);
        SetField(vm, "_quietIdleBaseMode", (byte)0x01);

        Invoke(vm, "ProcessFanCurves", MakeTelemetry(48, 42, 0, 0));
        Assert.IsFalse(GetField<bool>(vm, "_quietIdleBaseEngaged"));
        CollectionAssert.Contains(hw.Calls, "quietIdle:false/5");
        Assert.IsFalse(hw.Calls.Exists(c => c.StartsWith("quietIdle:true", StringComparison.Ordinal)),
            "Direct-EC must never engage SafeQuietIdleBase WMI power-mode switching.");
    }

    [TestMethod]
    public void DirectEc_Watchdog_ZeroRpmLatchUnlatchesAfter5s_AndNonZeroRewritesSoftFirst()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x01, DirectEcSupported = true };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseDirectEcFanControl = true,
            AllowZeroRpmSilentIdle = true,
            UseEcAutoBelowMin = true,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            HysteresisCelsius = 0,
            MinRpmFloor = 1250,
            CpuPoints = [new(64, 0), new(70, 3000), new(90, 6200)],
            GpuPoints = [new(59, 0), new(70, 3000), new(90, 6200)]
        };

        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", profile);

        // Part A: Zero-RPM latch (commanded 0/0 while CPU spins >= 2800 RPM for 5s) must trigger unlatch.
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(50, 45, 0, 0));
        hw.Calls.Clear();

        for (int s = 1; s <= 6; s++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(50, 45, 3200, 0));
        }
        CollectionAssert.Contains(hw.Calls, "directEc:auto");
        CollectionAssert.Contains(hw.Calls, "mode:0");
        CollectionAssert.Contains(hw.Calls, "directEc:0/0");

        // Part B: Active non-zero Direct-EC divergence rewrites Direct-EC directly on 1st hit (no EC Auto drop),
        // and only drops to EC Auto + mode:0 on a 2nd consecutive divergence.
        tickMs += 20000;
        utc = utc.AddSeconds(20);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(70, 70, 3000, 3000));
        hw.Calls.Clear();

        // 1st sustained divergence (16s at 4200 RPM vs 3000 RPM target) -> soft Direct-EC rewrite without directEc:auto / mode:0.
        for (int s = 1; s <= 17; s++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(70, 70, 4200, 3000));
        }
        Assert.AreEqual(1, GetField<int>(vm, "_directEcConsecutiveWatchdogHits"),
            "1st Direct-EC watchdog hit should perform soft rewrite and increment consecutive hit counter.");
        Assert.IsTrue(hw.Calls.Exists(c => c.StartsWith("directEc:", StringComparison.Ordinal) && c != "directEc:auto"),
            "1st Direct-EC watchdog hit should rewrite Direct-EC levels directly.");
        CollectionAssert.DoesNotContain(hw.Calls, "directEc:auto");
        CollectionAssert.DoesNotContain(hw.Calls, "mode:0");

        // 2nd consecutive sustained divergence -> escalates to full WMI Auto unlatch.
        hw.Calls.Clear();
        for (int s = 1; s <= 17; s++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(70, 70, 4200, 3000));
        }
        Assert.AreEqual(0, GetField<int>(vm, "_directEcConsecutiveWatchdogHits"));
        CollectionAssert.Contains(hw.Calls, "directEc:auto");
        CollectionAssert.Contains(hw.Calls, "mode:0");
    }

    [TestMethod]
    public void CustomMode_SmartBoostAntiThrottle_IgnoresSingle89CSpikeBelow100C()
    {
        var cal = CreateAn51558Calibration();
        var hw = new FakeBridgeHardware { CurrentPowerMode = 0x04, Limits = new ThermalLimits(92, 87) };
        long tickMs = 1000;
        DateTime utc = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var vm = CreateVm(hw, cal, () => tickMs, () => utc);

        var sb = new SmartBoostController(_ => { }, () => tickMs) { IsEnabled = true };
        SetField(vm, "_smartBoost", sb);
        SetField(vm, "_runningFanProfileMode", (byte)0x04);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 6,
            RampDownSeconds = 6,
            CooldownDwellSeconds = 4,
            HysteresisCelsius = 4,
            MinRpmFloor = 4500,
            UseEcAutoBelowMin = false,
            CpuPoints = [new(40, 4500), new(80, 4500), new(92, 7500)],
            GpuPoints = [new(40, 4945), new(80, 4945), new(90, 7317)]
        });

        for (int i = 0; i < 4; i++)
        {
            tickMs += 1000;
            utc = utc.AddSeconds(1);
            Invoke(vm, "ProcessFanCurves", MakeTelemetry(70, 55, 4500, 4945));
        }

        // Single-tick 89C spike (>= 87C hardOverride, < 100C critical emergency) must stay median-filtered (70C).
        tickMs += 1000;
        utc = utc.AddSeconds(1);
        Invoke(vm, "ProcessFanCurves", MakeTelemetry(89, 55, 4500, 4945));

        var follower = GetField<FanCurveFollower>(vm, "_fanFollower");
        Assert.IsLessThan(4700.0, follower.LastTargetCpuRpm,
            $"Single 89C spike below 100C critical emergency must not inject anti-throttle RPM floor (got {follower.LastTargetCpuRpm:F0}).");
    }

    [TestMethod]
    public void FirmwareReset_ForgetsEverythingSentToTheFans()
    {
        var hw = new FakeBridgeHardware();
        var vm = CreateVm(hw, null, () => 0, () => DateTime.UnixEpoch);
        string[] flags = ["_sentManualZero", "_sentCpuManualZero", "_sentGpuManualZero", "_sentMaxFanMode", "_autoFanModeApplied", "_directEcOverrideActive"];
        foreach (string flag in flags) SetField(vm, flag, true);
        foreach (string fan in new[] { "_sentCpuFan", "_sentGpuFan" }) SetField(vm, fan, 40);
        foreach (string level in new[] { "_sentDirectEcCpuLevel", "_sentDirectEcGpuLevel" }) SetField(vm, level, (byte)90);

        vm.ForgetFanStateAfterFirmwareReset();

        foreach (string flag in flags) Assert.IsFalse(GetField<bool>(vm, flag), flag);
        Assert.IsNull(GetField<int?>(vm, "_sentCpuFan"));
        Assert.IsNull(GetField<int?>(vm, "_sentGpuFan"));
        Assert.IsNull(GetField<byte?>(vm, "_sentDirectEcCpuLevel"));
        Assert.IsNull(GetField<byte?>(vm, "_sentDirectEcGpuLevel"));
    }
}
