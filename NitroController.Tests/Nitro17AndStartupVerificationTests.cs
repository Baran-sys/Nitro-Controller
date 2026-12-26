using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class Nitro17AndStartupVerificationTests
{
    [TestMethod]
    public void TurboKeyWatcher_ModeKeyWithParam0x02_IsNotFalselyFilteredAsBrightness()
    {
        // Category 0x07 + SubEventId 0x05 is explicitly the chassis Mode/Turbo key;
        // firmware may pass mode index 0x02 in param, which must NOT be mistaken for backlight toggle 0x02.
        Assert.IsFalse(TurboKeyWatcher.IsBrightnessEvent(0x07, 0x05, 0x0002));
        Assert.IsTrue(TurboKeyWatcher.IsPhysicalModeKey(0x07, 0x05, 0x0002));
        Assert.IsTrue(TurboKeyWatcher.IsPhysicalModeKey(0x07, 0x05, 0x0011));

        // Actual backlight toggle (SubEventId 0x02) must still be rejected as brightness.
        Assert.IsTrue(TurboKeyWatcher.IsBrightnessEvent(0x07, 0x02, 0x0000));
        Assert.IsFalse(TurboKeyWatcher.IsPhysicalModeKey(0x07, 0x02, 0x0000));
    }

    [TestMethod]
    public void AcerFirmwareProfile_RecognizesNitro17An1741()
    {
        var profile = AcerFirmwareProfile.For("Nitro AN17-41");
        Assert.AreEqual("AN17-41", profile.ModelCode);
        Assert.IsTrue(profile.WmiOperatingModesSupported);
        Assert.IsTrue(profile.FanBoostReadbackReliable);
    }

    [TestMethod]
    public void MainViewModel_ModeKeyAction_ToggleTurbo_TogglesAndRestoresPreviousMode()
    {
        var hw = new MockHardwareService();
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        typeof(MainViewModel).GetField("_hw", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, hw);

        // From Quiet (0x00) -> ToggleTurbo jumps straight to Turbo (0x05)
        Assert.AreEqual((byte)0x05, vm.ResolveNextModeKeyTarget(0x00, "ToggleTurbo"));
        // Pressing again while in Turbo (0x05) restores Quiet (0x00)
        Assert.AreEqual((byte)0x00, vm.ResolveNextModeKeyTarget(0x05, "ToggleTurbo"));

        // From Balanced (0x01) -> ToggleTurbo jumps to Turbo (0x05) and back to Balanced (0x01)
        Assert.AreEqual((byte)0x05, vm.ResolveNextModeKeyTarget(0x01, "ToggleTurbo"));
        Assert.AreEqual((byte)0x01, vm.ResolveNextModeKeyTarget(0x05, "ToggleTurbo"));

        // CycleModes still cycles in canonical order
        Assert.AreEqual((byte)0x01, vm.ResolveNextModeKeyTarget(0x00, "CycleModes"));
    }

    [TestMethod]
    public void DeviceStartupVerifier_DetectsFirstRun_AndVerifiesAllCoreChannels()
    {
        var hw = new MockHardwareService();
        var firstInput = new DeviceStartupCheckInput(
            ModelName: "Nitro AN17-41",
            BaseBoardProduct: "RBQ_RBH",
            BiosVersion: "V1.15",
            EcVersion: "1.12",
            WmiApgeSubscribed: true,
            WmiGenericSubscribed: false,
            HidModeKeyReaders: 0,
            KeyboardHookInstalled: true,
            IsRgbSupported: true,
            HasFanCalibration: true,
            PreviousHardwareFingerprint: null);

        var firstResult = DeviceStartupVerifier.Verify(hw, firstInput);
        Assert.IsTrue(firstResult.IsFirstRunOrHardwareChanged);
        Assert.IsTrue(firstResult.AllCoreChecksPassed);
        Assert.Contains("Nitro AN17-41", firstResult.SummaryLine);
        Assert.Contains("AN17-41", firstResult.FirmwareProfileName);
        Assert.Contains("WMI:APGeEvent", firstResult.DetailedLogReport);
        Assert.Contains("KeyboardHook", firstResult.DetailedLogReport);

        // Subsequent launch with same fingerprint is not flagged as first-run/changed
        var secondResult = DeviceStartupVerifier.Verify(hw, firstInput with
        {
            PreviousHardwareFingerprint = firstResult.HardwareFingerprint
        });
        Assert.IsFalse(secondResult.IsFirstRunOrHardwareChanged);
        Assert.IsTrue(secondResult.AllCoreChecksPassed);

        // Missing all ModeKey listeners surfaces a clear warning
        var degradedResult = DeviceStartupVerifier.Verify(hw, firstInput with
        {
            WmiApgeSubscribed = false,
            WmiGenericSubscribed = false,
            HidModeKeyReaders = 0,
            KeyboardHookInstalled = false
        });
        Assert.IsFalse(degradedResult.AllCoreChecksPassed);
        Assert.Contains("warning", degradedResult.SummaryLine, StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public void QuietIdleBaseExit_ReappliesCustomFanSpeedOnNextTick_ToPreventEcModeSwitchResetLatch()
    {
        var hw = new RecordingQuietIdleExitHardware();
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        SetField(vm, "_hw", hw);
        SetField(vm, "_fanControlGate", new object());
        SetField(vm, "_fanFollower", new FanCurveFollower());
        SetField(vm, "_ecAutoBridge", new EcAutoBridgePlanner());
        SetField(vm, "_resumeReapplyGate", new object());
        SetField(vm, "_activePowerMode", (byte)0x05);
        SetField(vm, "_runningFanProfileMode", (byte)0x05);
        vm.FanWriteBackoffMs = [0, 0, 0];
        vm.FanRetryWait = _ => { };
        long nowMs = 1000;
        DateTime nowUtc = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
        vm.FanTickMs = () => nowMs;
        vm.FanUtcNow = () => nowUtc;

        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            UseEcAutoBelowMin = true,
            SafeQuietIdleBase = true,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CooldownDwellSeconds = 0,
            HysteresisCelsius = 0,
            CpuPoints = [new(30, 0), new(55, 0), new(60, 3000), new(90, 6000)],
            GpuPoints = [new(30, 0), new(55, 0), new(60, 3000), new(90, 6000)]
        };
        SetField(vm, "_runningFanProfile", profile);

        var process = typeof(MainViewModel).GetMethod("ProcessFanCurves", BindingFlags.NonPublic | BindingFlags.Instance)!;

        // Tick 1: Cool idle in Turbo -> engages SafeQuietIdleBase
        process.Invoke(vm, [new HardwareTelemetry(42, 38, 2200, 2200, 6000, 6000, 100f, true, 0)]);
        Assert.IsTrue(hw.QuietIdleEngaged);

        // Tick 2: Load arrives -> disengages SafeQuietIdleBase and writes custom fan speed
        nowMs += 1000;
        nowUtc = nowUtc.AddSeconds(1);
        int speedWritesBeforeExit = hw.SpeedWrites;
        process.Invoke(vm, [new HardwareTelemetry(72, 68, 5000, 5000, 6000, 6000, 100f, true, 0)]);
        Assert.IsFalse(hw.QuietIdleEngaged);
        Assert.AreEqual(speedWritesBeforeExit + 1, hw.SpeedWrites);

        // Tick 3: Same steady temp/target -> follow-up rewrite invalidates and re-asserts custom speed once
        nowMs += 1000;
        nowUtc = nowUtc.AddSeconds(1);
        int invalidatesBeforeFollowup = hw.InvalidateCount;
        int speedWritesBeforeFollowup = hw.SpeedWrites;
        process.Invoke(vm, [new HardwareTelemetry(72, 68, 5000, 5000, 6000, 6000, 100f, true, 0)]);
        Assert.IsGreaterThan(invalidatesBeforeFollowup, hw.InvalidateCount);
        Assert.IsGreaterThan(speedWritesBeforeFollowup, hw.SpeedWrites);
    }

    private static void SetField(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);

    private sealed class RecordingQuietIdleExitHardware : IHardwareService
    {
        private readonly IHardwareService _inner = new MockHardwareService();
        public bool QuietIdleEngaged { get; private set; }
        public int InvalidateCount { get; private set; }
        public int SpeedWrites { get; private set; }

        public event EventHandler<byte>? PowerModeChanged
        {
            add => _inner.PowerModeChanged += value;
            remove => _inner.PowerModeChanged -= value;
        }

        public ThermalLimits GetThermalLimits() => _inner.GetThermalLimits();
        public bool IsDustDefenderSupported() => _inner.IsDustDefenderSupported();
        public bool IsDustDefenderRunning() => _inner.IsDustDefenderRunning();
        public void InvalidateFanTargets() => InvalidateCount++;
        public bool SetFanMode(byte cpuMode, byte gpuMode) => _inner.SetFanMode(cpuMode, gpuMode);
        public bool SetFanSpeeds(byte cpuPercentage, byte gpuPercentage)
        {
            SpeedWrites++;
            return true;
        }
        public bool SetQuietIdleBase(bool enable, byte userPowerMode, byte quietBaseMode = 0x01)
        {
            QuietIdleEngaged = enable;
            return true;
        }
        public bool SetPowerMode(byte mode) => _inner.SetPowerMode(mode);
        public byte CurrentPowerMode => _inner.CurrentPowerMode;
        public bool TryGetPowerMode(out byte mode) => _inner.TryGetPowerMode(out mode);
        public PowerSourceKind GetPowerSource() => _inner.GetPowerSource();
        public int GetBatteryChargeLimit() => _inner.GetBatteryChargeLimit();
        public bool SetBatteryChargeLimit(int limitMode) => _inner.SetBatteryChargeLimit(limitMode);
        public int? GetGpuMuxMode() => _inner.GetGpuMuxMode();
        public bool SetGpuMuxMode(int muxMode) => _inner.SetGpuMuxMode(muxMode);
        public bool IsBiosDiscreteGpuActive => _inner.IsBiosDiscreteGpuActive;
        public bool IsDdsAvailable => _inner.IsDdsAvailable;
        public bool IsDdsSupported() => _inner.IsDdsSupported();
        public NitroController.Gpu.DdsStatus? GetDdsStatus() => _inner.GetDdsStatus();
        public bool HasDdsBlockers() => _inner.HasDdsBlockers();
        public (bool Success, string Message) SetDdsMode(NitroController.Gpu.DdsDisplayMode mode) => _inner.SetDdsMode(mode);
        public (bool Success, string Message) RestartDiscreteGpu() => _inner.RestartDiscreteGpu();
        public void SetRgbStatic(byte zone, System.Drawing.Color color) => _inner.SetRgbStatic(zone, color);
        public void SetRgbAllZones(System.Drawing.Color z1, System.Drawing.Color z2, System.Drawing.Color z3, System.Drawing.Color z4) => _inner.SetRgbAllZones(z1, z2, z3, z4);
        public void SetRgbAllZones(System.Drawing.Color z1, System.Drawing.Color z2, System.Drawing.Color z3, System.Drawing.Color z4, byte brightness) => _inner.SetRgbAllZones(z1, z2, z3, z4, brightness);
        public void SetRgbHardwareEffect(int mode, byte r, byte g, byte b, byte brightness, byte speed, byte direction) => _inner.SetRgbHardwareEffect(mode, r, g, b, brightness, speed, direction);
        public void SetRgbBrightness(byte brightness) => _inner.SetRgbBrightness(brightness);
        public int? GetKeyboardBrightness() => _inner.GetKeyboardBrightness();
        public void SetCoverLogoLighting(int mode, System.Drawing.Color color, byte brightness, byte speed, bool enabled = true) => _inner.SetCoverLogoLighting(mode, color, brightness, speed, enabled);
        public bool GetLcdOverdrive() => _inner.GetLcdOverdrive();
        public bool SetLcdOverdrive(bool enable) => _inner.SetLcdOverdrive(enable);
        public bool GetBootSound() => _inner.GetBootSound();
        public void SetBootSound(bool enable) => _inner.SetBootSound(enable);
        public bool GetKbdBacklightTimeout() => _inner.GetKbdBacklightTimeout();
        public void SetKbdBacklightTimeout(bool enable) => _inner.SetKbdBacklightTimeout(enable);
        public void SetKbdBacklightTimeoutSeconds(int seconds) => _inner.SetKbdBacklightTimeoutSeconds(seconds);
        public int GetUsbChargingLevel() => _inner.GetUsbChargingLevel();
        public void SetUsbChargingLevel(int percent) => _inner.SetUsbChargingLevel(percent);
        public bool GetBlueLightShield() => _inner.GetBlueLightShield();
        public int GetBlueLightShieldMode() => _inner.GetBlueLightShieldMode();
        public void SetBlueLightShield(bool enable) => _inner.SetBlueLightShield(enable);
        public void SetBlueLightShield(int mode) => _inner.SetBlueLightShield(mode);
        public int GetDisplayRefreshRate() => _inner.GetDisplayRefreshRate();
        public bool SetDisplayRefreshRate(int hz) => _inner.SetDisplayRefreshRate(hz);
        public List<int> GetSupportedRefreshRates() => _inner.GetSupportedRefreshRates();
        public List<NitroController.Gpu.GpuProcessInfo> GetActiveGpuProcesses() => _inner.GetActiveGpuProcesses();
        public bool KillProcess(uint pid) => _inner.KillProcess(pid);
    }
}
