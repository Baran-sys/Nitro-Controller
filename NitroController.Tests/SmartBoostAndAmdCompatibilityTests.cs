using System.Collections.Generic;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class SmartBoostAndAmdCompatibilityTests
{
    [TestMethod]
    public void SmartBoost_EngagesMultiTierMitigationOnRisingTemperature()
    {
        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode))
        {
            BasePerfBoostMode = 2, // Aggressive
            EscalationSustainSeconds = 0
        };

        // Normal steady warmup (slow ~0.5°C/s rise, no fast spike)
        controller.ProcessTelemetry(83, timestampMs: 1000);
        Assert.IsFalse(controller.IsThrottlingMitigated);
        Assert.AreEqual(0, controller.CurrentTier);
        Assert.IsEmpty(appliedModes);

        // Tier 1 Soft (84°C gentle): two samples confirm median >= 84°C
        controller.ProcessTelemetry(84, timestampMs: 3000);
        controller.ProcessTelemetry(84, timestampMs: 4000);
        Assert.IsTrue(controller.IsThrottlingMitigated);
        Assert.AreEqual(1, controller.CurrentTier);
        Assert.HasCount(1, appliedModes);
        Assert.AreEqual(4, appliedModes[0]);

        // Tier 2 Moderate (88°C gentle): steps down to Efficient Enabled (3)
        controller.ProcessTelemetry(88, timestampMs: 8000);
        controller.ProcessTelemetry(88, timestampMs: 9000);
        Assert.AreEqual(2, controller.CurrentTier);
        Assert.HasCount(2, appliedModes);
        Assert.AreEqual(3, appliedModes[1]);

        // Tier 3 Emergency (93°C): disables boost (0) to stop TjMax cooking
        controller.ProcessTelemetry(93, timestampMs: 14000);
        controller.ProcessTelemetry(93, timestampMs: 15000);
        Assert.AreEqual(3, controller.CurrentTier);
        Assert.HasCount(3, appliedModes);
        Assert.AreEqual(0, appliedModes[2]);

        // Subsequent emergency sample: no redundant applier call
        controller.ProcessTelemetry(94, timestampMs: 16000);
        Assert.HasCount(3, appliedModes);
    }

    [TestMethod]
    public void SmartBoost_PredictiveTrendPreventsSpikeOvershoot()
    {
        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode))
        {
            BasePerfBoostMode = 2,
            EscalationSustainSeconds = 0
        };

        controller.ProcessTelemetry(76, timestampMs: 1000);
        Assert.AreEqual(0, controller.CurrentTier);

        // Rapid climb (76 -> 85 -> 86 in 1s steps): median confirms 85°C with positive slope -> Teff >= 88°C Moderate
        controller.ProcessTelemetry(85, timestampMs: 2000);
        controller.ProcessTelemetry(86, timestampMs: 3000);
        controller.ProcessTelemetry(86, timestampMs: 4000);
        Assert.IsGreaterThanOrEqualTo(2, controller.CurrentTier, "The lookahead should go past the first step while the heat rises fast.");
        Assert.IsNotEmpty(appliedModes);
    }

    [TestMethod]
    public void SmartBoost_RecoversStepByStepWithHysteresis()
    {
        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode))
        {
            BasePerfBoostMode = 2,
            EscalationSustainSeconds = 0,
            SoftRecoverySamples = 2,
            ModerateRecoverySamples = 2,
            EmergencyRecoverySamples = 2
        };

        // Enter Tier 3, one step per sample
        for (int i = 0; i < 3; i++) controller.ProcessTelemetry(94, timestampMs: 700 + i * 100);
        Assert.AreEqual(3, controller.CurrentTier);

        // Stabilize <= 85°C (median confirms 84°C on 2nd sample, 2 consecutive confirmed samples -> Tier 2)
        controller.ProcessTelemetry(84, timestampMs: 2000);
        Assert.AreEqual(3, controller.CurrentTier);
        controller.ProcessTelemetry(84, timestampMs: 3000);
        controller.ProcessTelemetry(84, timestampMs: 4000);
        Assert.AreEqual(2, controller.CurrentTier);
        Assert.AreEqual(3, appliedModes[^1]);

        // Stabilize <= 81°C -> steps down to Tier 1 (mode 4)
        controller.ProcessTelemetry(80, timestampMs: 5000);
        controller.ProcessTelemetry(80, timestampMs: 6000);
        controller.ProcessTelemetry(80, timestampMs: 7000);
        Assert.AreEqual(1, controller.CurrentTier);
        Assert.AreEqual(4, appliedModes[^1]);

        // Cool below 76°C -> first sample only, then temp bumps up resetting counter
        controller.ProcessTelemetry(75, timestampMs: 8000);
        controller.ProcessTelemetry(79, timestampMs: 9000);
        Assert.AreEqual(1, controller.CurrentTier);

        // Consecutive <= 76°C samples -> returns to BasePerfBoostMode (2)
        controller.ProcessTelemetry(75, timestampMs: 10000);
        controller.ProcessTelemetry(74, timestampMs: 11000);
        controller.ProcessTelemetry(74, timestampMs: 12000);
        Assert.AreEqual(0, controller.CurrentTier);
        Assert.IsFalse(controller.IsThrottlingMitigated);
        Assert.AreEqual(2, appliedModes[^1]);
    }

    [TestMethod]
    public void SmartBoost_RespectsBaseModeCeilingAndResetRestoresBase()
    {
        // When user's base mode is Enabled (1), Tier 1 must step down to Efficient Enabled (3), never up to 4.
        Assert.AreEqual(3, SmartBoostController.ResolveTierBoostMode(tier: 1, baseMode: 1));
        Assert.AreEqual(0, SmartBoostController.ResolveTierBoostMode(tier: 1, baseMode: 0));

        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode))
        {
            BasePerfBoostMode = 2,
            EscalationSustainSeconds = 0
        };

        controller.ProcessTelemetry(95, timestampMs: 1000);
        Assert.IsTrue(controller.IsThrottlingMitigated);
        Assert.HasCount(1, appliedModes);

        // Immediate Reset restores BasePerfBoostMode without waiting for telemetry ticks
        controller.Reset();
        Assert.IsFalse(controller.IsThrottlingMitigated);
        Assert.HasCount(2, appliedModes);
        Assert.AreEqual(2, appliedModes[1]);
    }

    [TestMethod]
    public void SmartBoost_DisablingRestoresBaseBoostMode()
    {
        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode))
        {
            BasePerfBoostMode = 2,
            EscalationSustainSeconds = 0
        };

        controller.ProcessTelemetry(95, timestampMs: 1000);
        Assert.IsTrue(controller.IsThrottlingMitigated);
        Assert.HasCount(1, appliedModes);

        // Disabling should immediately unthrottle and restore base mode
        controller.IsEnabled = false;
        controller.ProcessTelemetry(95, timestampMs: 2000);
        Assert.IsFalse(controller.IsThrottlingMitigated);
        Assert.HasCount(2, appliedModes);
        Assert.AreEqual(2, appliedModes[1]);
    }

    [TestMethod]
    public void SmartBoost_ShortPeaksAtTheLimitChangeNothing()
    {
        var applied = new List<int>();
        var controller = new SmartBoostController(applied.Add);
        controller.SetBaseMode(2);
        long now = 0;
        void Tick(int temp) => controller.ProcessTelemetry(temp, now += 1000, cpuThrottleLimitC: 100);

        // A 12th gen Core i7 does this whenever a program opens.
        for (int round = 0; round < 10; round++)
        {
            for (int i = 0; i < 3; i++) Tick(100);
            for (int i = 0; i < 4; i++) Tick(80);
        }

        Assert.IsEmpty(applied);
    }

    [TestMethod]
    public void SmartBoost_StopsAtTheMildestStepThatIsEnough()
    {
        var applied = new List<int>();
        var controller = new SmartBoostController(applied.Add);
        controller.SetBaseMode(2);
        long now = 0;
        void Tick(int temp) => controller.ProcessTelemetry(temp, now += 1000, cpuThrottleLimitC: 100);

        for (int i = 0; i < 7; i++) Tick(100);
        CollectionAssert.AreEqual(new[] { 4 }, applied, "One step first, even at the limit.");
        for (int i = 0; i < 60; i++) Tick(92); // The first step was enough.
        CollectionAssert.AreEqual(new[] { 4 }, applied);

        for (int i = 0; i < 20; i++) Tick(100); // Still too hot after every step.
        CollectionAssert.AreEqual(new[] { 4, 3, 0 }, applied);
    }

    [TestMethod]
    public void SmartBoost_SwingsLessAndLessUnderASteadyLoad()
    {
        var applied = new List<int>();
        var controller = new SmartBoostController(applied.Add);
        controller.SetBaseMode(2);
        long now = 0;
        void Run(int seconds)
        {
            // Too hot with full boost, cool enough to step back as soon as boost is reduced.
            for (int i = 0; i < seconds; i++)
                controller.ProcessTelemetry(controller.CurrentTier == 0 ? 95 : 84, now += 1000, cpuThrottleLimitC: 100);
        }

        Run(120);
        int early = applied.Count;
        Run(120);
        int late = applied.Count - early;
        Assert.IsLessThan(early, late, $"{early} changes in the first two minutes, {late} in the next two.");

        // Once the load is gone the full boost is back at once and the waiting time is forgotten.
        for (int i = 0; i < 6; i++) controller.ProcessTelemetry(55, now += 1000, cpuThrottleLimitC: 100);
        Assert.AreEqual(0, controller.CurrentTier);
    }

    [TestMethod]
    public void SmartBoost_IgnoresInvalidTemperatures()
    {
        var appliedModes = new List<int>();
        var controller = new SmartBoostController(mode => appliedModes.Add(mode));

        controller.ProcessTelemetry(null);
        controller.ProcessTelemetry(-1);
        controller.ProcessTelemetry(0);

        Assert.IsFalse(controller.IsThrottlingMitigated);
        Assert.IsEmpty(appliedModes);
    }

    [TestMethod]
    public void CpuVendorHelper_ReturnsValidVendorProperties()
    {
        string vendor = CpuVendorHelper.Vendor;
        Assert.IsFalse(string.IsNullOrWhiteSpace(vendor));
        bool isAmd = CpuVendorHelper.IsAmd;
        bool isIntel = CpuVendorHelper.IsIntel;
        Assert.IsTrue(isAmd || isIntel || vendor == "Unknown");
    }

    [TestMethod]
    public void DeviceHelper_TriggerPnpReenumeration_ExecutesSafely()
    {
        // Must never throw an unhandled exception even in test sandbox
        DeviceHelper.TriggerPnpReenumeration();
    }

    [TestMethod]
    public void NativeCpuInformation_SampleClocks_ReturnsSensibleValuesOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;

        var sample = NativeCpuInformation.SampleClocks();
        Assert.IsNotNull(sample);
        Assert.IsGreaterThan(0, sample.Value.CoreCount);
        Assert.IsGreaterThan(0, sample.Value.MaxCurrentMhz);
        Assert.IsGreaterThan(0, sample.Value.AverageCurrentMhz);
        Assert.IsGreaterThan(0, sample.Value.MaxNominalMhz);
    }
}
