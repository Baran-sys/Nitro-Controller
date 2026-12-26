using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class FanSafetyAndProfilesTests
{
    private sealed class RecordingSafetyHardware : IHardwareService
    {
        public List<string> Calls { get; } = new();
        public int AutoModeResets { get; private set; }
        public int InvalidateCount { get; private set; }
        public ThermalLimits Limits { get; set; } = new(95, 87);
        public byte CurrentPowerMode { get; set; } = 0x01;

        public event EventHandler<byte>? PowerModeChanged { add { } remove { } }

        public ThermalLimits GetThermalLimits() => Limits;
        public bool IsDustDefenderSupported() => false;
        public bool IsDustDefenderRunning() => false;

        public void InvalidateFanTargets()
        {
            InvalidateCount++;
            Calls.Add("invalidate");
        }

        public bool SetFanMode(byte cpuMode, byte gpuMode)
        {
            if (cpuMode == 0 && gpuMode == 0)
                AutoModeResets++;
            Calls.Add($"mode:{cpuMode}/{gpuMode}");
            return true;
        }

        public bool SetFanSpeeds(byte cpuPercentage, byte gpuPercentage)
        {
            Calls.Add($"speed:{cpuPercentage}/{gpuPercentage}");
            return true;
        }

        public bool SetQuietIdleBase(bool enable, byte userPowerMode, byte quietBaseMode = 0x01) => true;
        public bool SetPowerMode(byte mode) { CurrentPowerMode = mode; return true; }
        public bool TryGetPowerMode(out byte mode) { mode = CurrentPowerMode; return true; }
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

    private static MainViewModel CreateCustomFanVm(
        RecordingSafetyHardware hw,
        Func<DateTime> utcNow,
        Func<long> tickMs)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        SetField(vm, "_hw", hw);
        SetField(vm, "_fanControlGate", new object());
        SetField(vm, "_fanFollower", new FanCurveFollower());
        SetField(vm, "_ecAutoBridge", new EcAutoBridgePlanner());
        SetField(vm, "_resumeReapplyGate", new object());
        SetField(vm, "_activePowerMode", (byte)0x01);
        vm.FanWriteBackoffMs = [0, 0, 0];
        vm.FanRetryWait = _ => { };
        vm.FanUtcNow = utcNow;
        vm.FanTickMs = tickMs;
        typeof(MainViewModel).GetMethod("ResetFanFollower", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, null);

        SetField(vm, "_runningFanProfileMode", (byte)0x01);
        SetField(vm, "_runningFanProfile", new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            HysteresisCelsius = 2,
            MinRpmFloor = 1800,
            CpuPoints = [new(40, 0), new(60, 2800), new(80, 4800), new(90, 6000)],
            GpuPoints = [new(40, 0), new(60, 2800), new(78, 4800), new(88, 6000)]
        });
        return vm;
    }

    private static void SetField(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private static void ProcessSample(MainViewModel vm, int cpuTemp, int gpuTemp, int cpuRpm, int gpuRpm)
    {
        var telemetry = new HardwareTelemetry(cpuTemp, gpuTemp, cpuRpm, gpuRpm, 6000, 6000, 100f, true, 0);
        typeof(MainViewModel)
            .GetMethod("ProcessFanCurves", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [telemetry]);
    }

    [TestMethod]
    public void HighTempZeroRpmStall_CpuAt82C_TriggersEcAutoResetAndInvalidationAfter3SecondsWith10sCooldown()
    {
        var nowUtc = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);
        long nowMs = 1000;
        var hw = new RecordingSafetyHardware();
        var vm = CreateCustomFanVm(hw, () => nowUtc, () => nowMs);

        // t=0s, 1s, 2s: CPU 83°C with 0 RPM (< 3s continuous) -> fail-safe must not trigger yet.
        for (int s = 0; s < 3; s++)
        {
            ProcessSample(vm, cpuTemp: 83, gpuTemp: 60, cpuRpm: 0, gpuRpm: 3200);
            Assert.AreEqual(0, hw.AutoModeResets, $"Should not trigger EC Auto reset at t={s}s.");
            nowUtc = nowUtc.AddSeconds(1);
            nowMs += 1000;
        }

        // t=3s: >= 3s continuous high-temp 0 RPM stall -> triggers SetFanMode(0, 0) + InvalidateFanTargets().
        int invalidatesBefore = hw.InvalidateCount;
        ProcessSample(vm, cpuTemp: 83, gpuTemp: 60, cpuRpm: 0, gpuRpm: 3200);
        Assert.AreEqual(1, hw.AutoModeResets, "Expected EC Auto reset after >= 3s of CPU >= 82°C at 0 RPM.");
        Assert.IsGreaterThan(invalidatesBefore, hw.InvalidateCount, "Expected InvalidateFanTargets() on stall recovery.");

        // Cooldown (10s): keep stalled at t=4s..t=12s -> must NOT spam SetFanMode(0, 0).
        for (int s = 1; s <= 9; s++)
        {
            nowUtc = nowUtc.AddSeconds(1);
            nowMs += 1000;
            ProcessSample(vm, cpuTemp: 83, gpuTemp: 60, cpuRpm: 0, gpuRpm: 3200);
            Assert.AreEqual(1, hw.AutoModeResets, $"Cooldown should prevent WMI spam at +{s}s.");
        }

        // After 10s cooldown expires (+10s) and stall persists >= 3s -> allowed to fire again.
        nowUtc = nowUtc.AddSeconds(1);
        nowMs += 1000;
        ProcessSample(vm, cpuTemp: 83, gpuTemp: 60, cpuRpm: 0, gpuRpm: 3200);
        Assert.AreEqual(2, hw.AutoModeResets, "Expected fail-safe to re-arm after 10s cooldown if stall persists.");
    }

    [TestMethod]
    public void HighTempZeroRpmStall_GpuAt78C_TriggersEcAutoResetAndInvalidationAfter3Seconds()
    {
        var nowUtc = new DateTime(2026, 12, 23, 18, 5, 0, DateTimeKind.Utc);
        long nowMs = 1000;
        var hw = new RecordingSafetyHardware();
        var vm = CreateCustomFanVm(hw, () => nowUtc, () => nowMs);

        for (int s = 0; s < 3; s++)
        {
            ProcessSample(vm, cpuTemp: 65, gpuTemp: 78, cpuRpm: 3000, gpuRpm: 0);
            Assert.AreEqual(0, hw.AutoModeResets);
            nowUtc = nowUtc.AddSeconds(1);
            nowMs += 1000;
        }

        int invalidatesBefore = hw.InvalidateCount;
        ProcessSample(vm, cpuTemp: 65, gpuTemp: 78, cpuRpm: 3000, gpuRpm: 0);
        Assert.AreEqual(1, hw.AutoModeResets, "Expected EC Auto reset after >= 3s of GPU >= 78°C at 0 RPM.");
        Assert.IsGreaterThan(invalidatesBefore, hw.InvalidateCount, "Expected InvalidateFanTargets() on GPU stall recovery.");
    }

    [TestMethod]
    public void CoolTempZeroRpmIdle_NeverTriggersStallFailSafe()
    {
        var nowUtc = new DateTime(2026, 12, 23, 18, 10, 0, DateTimeKind.Utc);
        long nowMs = 1000;
        var hw = new RecordingSafetyHardware();
        var vm = CreateCustomFanVm(hw, () => nowUtc, () => nowMs);

        // 15 seconds of cool-temp 0 RPM idle (< 70°C) must never trigger EC Auto reset.
        for (int s = 0; s < 15; s++)
        {
            ProcessSample(vm, cpuTemp: 65, gpuTemp: 60, cpuRpm: 0, gpuRpm: 0);
            nowUtc = nowUtc.AddSeconds(1);
            nowMs += 1000;
        }

        Assert.AreEqual(0, hw.AutoModeResets, "Cool-temp zero-RPM idle (< 70°C) must never trigger stall fail-safe.");
    }

    [TestMethod]
    public void HighTempZeroRpmStall_BriefBlipUnder3Seconds_DoesNotTrigger()
    {
        var nowUtc = new DateTime(2026, 12, 23, 18, 15, 0, DateTimeKind.Utc);
        long nowMs = 1000;
        var hw = new RecordingSafetyHardware();
        var vm = CreateCustomFanVm(hw, () => nowUtc, () => nowMs);

        // 2s at 0 RPM, then fan spins up to 3500 RPM -> timer resets.
        ProcessSample(vm, cpuTemp: 84, gpuTemp: 65, cpuRpm: 0, gpuRpm: 3200);
        nowUtc = nowUtc.AddSeconds(2);
        nowMs += 2000;
        ProcessSample(vm, cpuTemp: 84, gpuTemp: 65, cpuRpm: 0, gpuRpm: 3200);
        nowUtc = nowUtc.AddSeconds(1);
        nowMs += 1000;
        ProcessSample(vm, cpuTemp: 84, gpuTemp: 65, cpuRpm: 3500, gpuRpm: 3200);
        Assert.AreEqual(0, hw.AutoModeResets);
    }

    [TestMethod]
    [DataRow("Nitro AN515-57", "AN515-57")]
    [DataRow("Nitro AN515-58", "AN515-58")]
    [DataRow("Nitro AN515-58-75NM", "AN515-58")]
    [DataRow("Nitro AN16-41", "AN16-41")]
    [DataRow("Nitro AN16-42", "AN16-42")]
    [DataRow("Nitro AN16-51", "AN16-51")]
    [DataRow("Nitro AN16-71", "AN16-71")]
    [DataRow("Predator PH315-55", "PH315-55")]
    [DataRow("Predator PH16-71", "PH16-71")]
    [DataRow("Predator PH16-72", "PH16-72")]
    [DataRow("Predator PH18-71", "PH18-71")]
    [DataRow("Predator PH18-72", "PH18-72")]
    public void AcerFirmwareProfile_MatchesExpandedNitroAndPredatorModels(string productName, string expectedModelCode)
    {
        var profile = AcerFirmwareProfile.For(productName);
        Assert.AreEqual(expectedModelCode, profile.ModelCode);
        Assert.IsFalse(profile.FixedFanSpeeds);
        Assert.AreEqual(0, profile.MinimumFixedFanSpeed);
        Assert.IsFalse(profile.RequiresBalancedModeReset);
        Assert.IsTrue(profile.FanBoostReadbackReliable);
        Assert.IsTrue(profile.WmiOperatingModesSupported);
    }
}
