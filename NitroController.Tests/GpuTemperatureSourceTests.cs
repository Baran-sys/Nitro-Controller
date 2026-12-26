using System;
using System.Collections.Generic;
using NitroController.Gpu;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class GpuTemperatureSourceTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(64)]
    [DataRow(125)]
    public void ValidEcReading_IsUsedWithoutTouchingTheNvidiaDriver(int ecTemperature)
    {
        var source = new GpuTemperatureSource();

        int? result = source.Resolve(ecTemperature,
            () => throw new InvalidOperationException("The NVIDIA driver must not be queried."));

        Assert.AreEqual(ecTemperature, result);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(126)]
    public void MissingEcReading_FallsBackToTheNvidiaDriver(int ecTemperature)
    {
        Assert.AreEqual(83, new GpuTemperatureSource().Resolve(ecTemperature, () => 83));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow(0)]
    [DataRow(-5)]
    [DataRow(255)]
    public void NoValidReadingAnywhere_StaysUnavailable(int? nvidiaTemperature)
    {
        Assert.IsNull(new GpuTemperatureSource().Resolve(0, () => nvidiaTemperature));
    }

    [TestMethod]
    public void EcReadingIsPreferredAgainOnceItReturns()
    {
        var source = new GpuTemperatureSource();
        Assert.AreEqual(80, source.Resolve(0, () => 80));
        Assert.AreEqual(71, source.Resolve(71, () => 80));
    }

    [TestMethod]
    public void Fallback_IsLoggedOnceAndOnlyWhenItSuppliesATemperature()
    {
        var log = new List<string>();
        var source = new GpuTemperatureSource(log.Add);

        source.Resolve(60, () => 70);
        source.Resolve(0, () => null);
        Assert.IsEmpty(log);

        source.Resolve(0, () => 70);
        source.Resolve(0, () => 75);
        Assert.HasCount(1, log);
    }

    [TestMethod]
    public void HotGpuWithCoolCpu_DrivesTheGpuFanWhenOnlyTheNvidiaDriverReportsIt()
    {
        const int coolCpu = 55;
        int resolved = new GpuTemperatureSource().Resolve(0, () => 82) ?? 0;

        Assert.AreEqual(0, GpuDutyAfterWarmup(coolCpu, gpuTemp: 0), "Without a GPU temperature the GPU curve is idle.");
        Assert.IsGreaterThanOrEqualTo(40, GpuDutyAfterWarmup(coolCpu, resolved), "The GPU curve must follow the driver temperature.");
    }

    private static int GpuDutyAfterWarmup(int cpuTemp, int gpuTemp)
    {
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            CpuPoints = [new FanCurvePoint(40, 0), new FanCurvePoint(60, 2500), new FanCurvePoint(90, 6000)],
            GpuPoints = [new FanCurvePoint(40, 0), new FanCurvePoint(60, 2500), new FanCurvePoint(90, 6000)],
            AcousticFanBalancing = false,
        };
        int duty = 0;
        for (long now = 1_000; now <= 60_000; now += 1_000)
            duty = follower.EvaluateClosedLoop(cpuTemp, gpuTemp, 2500, 2500, profile, nowMs: now).GpuPercent;
        return duty;
    }
}
