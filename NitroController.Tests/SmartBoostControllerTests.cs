using System.Collections.Generic;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public sealed class SmartBoostControllerTests
{
    [TestMethod]
    public void BriefSpikeAboveProchotLimit_DoesNotEscalateBeforeSustainWindow()
    {
        long clockMs = 10_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs);
        controller.SetBaseMode(2);

        controller.ProcessTelemetry(52, timestampMs: clockMs, cpuThrottleLimitC: 80);
        clockMs += 1000;
        controller.ProcessTelemetry(74, timestampMs: clockMs, cpuThrottleLimitC: 80);
        clockMs += 1000;
        controller.ProcessTelemetry(81, timestampMs: clockMs, cpuThrottleLimitC: 80);
        clockMs += 1000;
        controller.ProcessTelemetry(56, timestampMs: clockMs, cpuThrottleLimitC: 80);

        Assert.AreEqual(0, controller.CurrentTier);
        Assert.IsEmpty(applied);
    }

    [TestMethod]
    public void LowProchotLimit_UsesTighterThresholdsAndDoesNotThrottleAt74C()
    {
        long clockMs = 15_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs)
        {
            EscalationSustainSeconds = 0
        };
        controller.SetBaseMode(2);

        // At 80C external PROCHOT, tighter band starts at 76C (limit - 4): 74C must stay Tier 0.
        for (int i = 0; i < 4; i++)
        {
            controller.ProcessTelemetry(74, timestampMs: clockMs, cpuThrottleLimitC: 80);
            clockMs += 1000;
        }

        Assert.AreEqual(0, controller.CurrentTier);
        Assert.IsEmpty(applied);

        // Auto AntiThrottle fraction also stays 0 at 74C on 80C limit (starts at 75C).
        Assert.AreEqual(0.0, AntiThrottlePolicy.ComputeCpuBoostFraction(74, 80));
        Assert.IsGreaterThan(0.0, AntiThrottlePolicy.ComputeCpuBoostFraction(76, 80));
    }

    [TestMethod]
    public void SustainedHighTempAboveProchotLimit_TakesOneStepEveryFiveSeconds()
    {
        long clockMs = 20_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs);
        controller.SetBaseMode(2);

        // Seed median filter and sustain at 80C (emergency on 80C PROCHOT) for 5s.
        for (int i = 0; i < 5; i++)
        {
            controller.ProcessTelemetry(80, timestampMs: clockMs, cpuThrottleLimitC: 80);
            Assert.AreEqual(0, controller.CurrentTier);
            clockMs += 1000;
        }

        controller.ProcessTelemetry(80, timestampMs: clockMs, cpuThrottleLimitC: 80);

        CollectionAssert.AreEqual(new[] { 4 }, applied);

        for (int i = 0; i < 12; i++)
        {
            clockMs += 1000;
            controller.ProcessTelemetry(80, timestampMs: clockMs, cpuThrottleLimitC: 80);
        }
        CollectionAssert.AreEqual(new[] { 4, 3, 0 }, applied);
    }

    [TestMethod]
    public void SingleReadingNearTheLimit_DoesNotTurnBoostOff()
    {
        long clockMs = 30_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs);
        controller.SetBaseMode(2);

        controller.ProcessTelemetry(98, timestampMs: clockMs, cpuThrottleLimitC: 100);

        Assert.AreEqual(0, controller.CurrentTier);
        Assert.IsEmpty(applied);
    }

    [TestMethod]
    public void DeepCooldownWithSensorJitter_FastRecoversToUserBaseBoostMode()
    {
        long clockMs = 40_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs)
        {
            EscalationSustainSeconds = 0
        };
        controller.SetBaseMode(2); // User selected Aggressive

        // Escalate to Tier 3 at 98C
        for (int i = 0; i < 3; i++) controller.ProcessTelemetry(98, timestampMs: clockMs += 1000, cpuThrottleLimitC: 100);
        Assert.AreEqual(3, controller.CurrentTier);
        Assert.AreEqual(0, applied[^1]);

        // Rapid cooldown to ~55C with slight sensor jitter (55 -> 57 -> 56) must still fast-recover to Tier 0 (base mode 2)
        clockMs += 1000;
        controller.ProcessTelemetry(55, timestampMs: clockMs, cpuThrottleLimitC: 100);
        clockMs += 1000;
        controller.ProcessTelemetry(57, timestampMs: clockMs, cpuThrottleLimitC: 100);
        clockMs += 1000;
        controller.ProcessTelemetry(56, timestampMs: clockMs, cpuThrottleLimitC: 100);

        Assert.AreEqual(0, controller.CurrentTier);
        Assert.AreEqual(2, applied[^1]);
        Assert.IsFalse(controller.IsThrottlingMitigated);
    }

    [TestMethod]
    public void Reset_AlwaysRestoresBaseBoostModeWhenMitigated()
    {
        long clockMs = 50_000;
        var applied = new List<int>();
        var controller = new SmartBoostController(mode => applied.Add(mode), () => clockMs)
        {
            EscalationSustainSeconds = 0
        };
        controller.SetBaseMode(4); // Efficient Aggressive

        for (int i = 0; i < 3; i++) controller.ProcessTelemetry(98, timestampMs: clockMs += 1000, cpuThrottleLimitC: 100);
        Assert.AreEqual(0, applied[^1]);

        controller.Reset();
        Assert.AreEqual(0, controller.CurrentTier);
        Assert.AreEqual(4, applied[^1]);
        Assert.IsFalse(controller.IsThrottlingMitigated);
    }
}
