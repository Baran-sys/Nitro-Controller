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
}
