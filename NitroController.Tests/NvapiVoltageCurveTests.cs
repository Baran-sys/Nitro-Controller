using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class NvapiVoltageCurveTests
{
    // Shaped like the RTX 4060 Laptop table: rising voltages, then the memory clocks at 600 mV.
    private static List<GpuCurvePoint> Table(Func<int, GpuCurvePoint> core, int memoryOffset)
    {
        var points = Enumerable.Range(0, 60).Select(core).ToList();
        points.Add(new(600, 405, 0));
        points.Add(new(600, 6821, 0));
        points.Add(new(600, 7825 + memoryOffset, memoryOffset));
        return points;
    }

    [TestMethod]
    public void FlattenedCurve_IsReadAsAnUndervolt()
    {
        var points = Table(i => i <= 30 ? new(600 + i * 10, 1830 + i * 20, 279) : new(600 + i * 10, 2430, -1675), 1000);
        Assert.AreEqual(new GpuCurveReading(279, 1000, 2430, 900), NvapiVoltageCurve.Decode(points));
    }

    [TestMethod]
    public void StockAndShiftedCurves_HaveNoCap()
    {
        // Both end flat, like a stock curve at its highest voltages.
        Assert.AreEqual(new GpuCurveReading(0, 0, null, null), NvapiVoltageCurve.Decode(Table(i => new(600 + i * 10, Math.Min(1500 + i * 20, 2500), 0), 0)));
        Assert.AreEqual(new GpuCurveReading(150, 500, null, null), NvapiVoltageCurve.Decode(Table(i => new(600 + i * 10, Math.Min(1650 + i * 20, 2650), 150), 500)));
    }

    [TestMethod]
    public void UnknownLayout_GivesNoValue()
    {
        Assert.IsNull(NvapiVoltageCurve.Decode([]));
        Assert.IsNull(NvapiVoltageCurve.Decode(Enumerable.Repeat(new GpuCurvePoint(0, 0, 0), 80).ToList()));
        Assert.IsNull(NvapiVoltageCurve.TryRead(IntPtr.Zero));
    }

    [TestMethod]
    public void Points_FollowTheDriversMask()
    {
        byte[] info = new byte[0x182c], status = new byte[0x1c28], offsets = new byte[0x2420];
        info[4] = 1;
        info[4 + 16] = 0b1000; // Point 131, where the memory clock sits.
        BitConverter.TryWriteBytes(status.AsSpan(0x44 + 4), 480000);
        BitConverter.TryWriteBytes(status.AsSpan(0x44 + 8), 450000);
        BitConverter.TryWriteBytes(offsets.AsSpan(0x44 + 20), 279000);
        BitConverter.TryWriteBytes(status.AsSpan(0x44 + 131 * 28 + 4), 8825000);
        BitConverter.TryWriteBytes(status.AsSpan(0x44 + 131 * 28 + 8), 600000);
        BitConverter.TryWriteBytes(offsets.AsSpan(0x44 + 131 * 36 + 20), 1000000);
        CollectionAssert.AreEqual(new GpuCurvePoint[] { new(450, 480, 279), new(600, 8825, 1000) }, NvapiVoltageCurve.ReadPoints(info, status, offsets));
    }

    [TestMethod]
    public void Note_ShowsTheUndervolt()
    {
        string before = LocalizationService.CurrentLanguage;
        try
        {
            LocalizationService.SetLanguage("tr-TR", persist: false);
            Assert.AreEqual("Şu an: undervolt, 900 mV'de en çok 2430 MHz (çekirdek +279 MHz, bellek +1000 MHz)",
                MainViewModel.DescribeGpuClocks(new(279, 1000, 2430, 900)));
        }
        finally { LocalizationService.SetLanguage(before, persist: false); }
    }

    /// <summary>For a laptop with an awake NVIDIA GPU: shows what the driver answers. Reads only.</summary>
    [TestMethod]
    public void RealGpu_AnswersInTheKnownLayout()
    {
        if (Environment.GetEnvironmentVariable("NITRO_REAL_GPU") != "1") Assert.Inconclusive("Set NITRO_REAL_GPU=1 to read the real GPU.");
        var reading = NvidiaGpuControl.Shared.ReadVoltageCurve();
        Console.WriteLine(MainViewModel.DescribeGpuClocks(reading));
        Assert.IsNotNull(reading);
    }
}
