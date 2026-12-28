using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class FanCoreRegressionTests
{
    private static FanCurveProfile Curve(int coolRpm, int hotTempC, int hotRpm) => new()
    {
        ControlMode = FanControlMode.Custom,
        RampUpSeconds = 0,
        RampDownSeconds = 0,
        CooldownDwellSeconds = 0,
        MinRpmFloor = 2000,
        UseEcAutoBelowMin = false,
        CpuPoints = [new(40, coolRpm), new(hotTempC, hotRpm)],
        GpuPoints = [new(40, coolRpm), new(hotTempC, hotRpm)]
    };

    [TestMethod]
    public void MinRpmFloorAboveTheMeasuredTopSpeed_RunsTheFanFlatOutInsteadOfThrowing()
    {
        static SingleFanCalibration SlowFan() => new() { Points = [new(0, 0), new(10, 1200), new(100, 3500)] };
        var calibration = new FanCalibrationData { Cpu = SlowFan(), Gpu = SlowFan() };
        calibration.Normalize();
        var profile = Curve(2000, 80, 3500);
        profile.MinRpmFloor = 4000;

        var (cpu, gpu, _) = new FanCurveFollower().EvaluateClosedLoop(80, 80, 3000, 3000, profile, calibration, nowMs: 1000);

        Assert.AreEqual(3500, FanCurveFollower.ResolveEffectiveMinRpm(4000, calibration.Cpu));
        Assert.AreEqual(100, cpu);
        Assert.AreEqual(100, gpu);
    }

    [TestMethod]
    public void InstantRampUp_KeepsTheRampLimitUntilTheDutyReachesTheTarget()
    {
        var profile = Curve(2000, 80, 6400);
        profile.RampDownSeconds = 4;
        var follower = new FanCurveFollower();
        long now = 0;
        int duty = 0;
        void Run(int temp, int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                now += 1000;
                int rpm = FanStage.DutyToPhysicalRpm(duty, FanStage.CpuMaxRpm);
                (duty, _, _) = follower.EvaluateClosedLoop(temp, temp, rpm, rpm, profile, nowMs: now);
            }
        }

        Run(45, 10);
        Assert.IsLessThan(30, duty);
        Run(80, 10);

        Assert.IsGreaterThanOrEqualTo(95, duty, "The 3%/s trim limit must not slow down a ramp that is still under way.");
    }

    [TestMethod]
    public void AcousticBalancing_NeverTrimsBelowTheAntiThrottleFloor()
    {
        var profile = Curve(2000, 95, 2500);
        profile.AcousticFanBalancing = true;
        var follower = new FanCurveFollower();

        follower.EvaluateClosedLoop(84, 50, 5000, 2000, profile, nowMs: 1000, minCpuRpmFloorOverride: 5000);

        Assert.AreEqual(FanOverrideReason.AntiThrottle, follower.LastOverrideReason);
        Assert.IsGreaterThanOrEqualTo(5000.0, follower.LastTargetCpuRpm);
        Assert.IsGreaterThan(3000.0, follower.LastTargetGpuRpm, "The other fan must still help.");
    }

    [TestMethod]
    public void CalibrationWithAnEmptyPointInTheSettingsFile_StillLoads()
    {
        var fan = new SingleFanCalibration { Points = [new(0, 0), null!, new(20, 2200), new(100, 6000)] };

        fan.NormalizeMonotonic();

        Assert.HasCount(3, fan.Points);
        Assert.AreEqual(6000, fan.MaxRpm);
    }

    [TestMethod]
    public async Task Calibration_WatchesTheTemperatureWhileTheFansSettle()
    {
        int waited = 0, restored = 0;
        var service = new FanCalibrationService(
            (_, _) => true,
            () => (true, 0, 0),
            () => (waited >= 2000 ? 90 : 60, 50),
            () => restored++,
            settleDelayMs: 6000,
            delayAsync: (ms, _) => { waited += ms; return Task.CompletedTask; });

        var result = await service.RunAsync();

        Assert.AreEqual(FanCalibrationStatus.ThermalAbort, result.Status);
        Assert.AreEqual(2000, waited, "It must stop during the wait, not after it.");
        Assert.AreEqual(1, restored);
    }

    [TestMethod]
    public async Task Calibration_StopsWhenTheCpuTemperatureCannotBeRead()
    {
        var duties = new List<int>();
        int restored = 0;
        var service = new FanCalibrationService(
            setFanSpeeds: (cpu, _) => { duties.Add(cpu); return true; },
            readExactRpms: () => (true, 2200, 2200),
            readTemperatures: () => (-1, -1),
            restorePreviousMode: () => restored++,
            settleDelayMs: 0,
            sampleIntervalMs: 0,
            delayAsync: (_, _) => Task.CompletedTask);

        var result = await service.RunAsync();

        Assert.AreEqual(FanCalibrationStatus.ThermalAbort, result.Status);
        Assert.Contains("cannot be read", result.Message);
        Assert.IsLessThan(5, duties.Count);
        Assert.AreEqual(1, restored);
    }
}
