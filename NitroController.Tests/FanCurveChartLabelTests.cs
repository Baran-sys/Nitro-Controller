using NitroController.Frontend.Controls;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public sealed class FanCurveChartLabelTests
{
    [TestMethod]
    public void RemovingAPoint_KeepsTheRestAndAtLeastTwo()
    {
        var profile = new FanCurveProfile();
        profile.CpuPoints.Clear();
        profile.CpuPoints.AddRange([new(50, 2000), new(70, 3500), new(90, 5500)]);

        Assert.IsFalse(profile.TryRemovePoint(gpu: false, 3, null));
        Assert.IsTrue(profile.TryRemovePoint(gpu: false, 1, null));
        CollectionAssert.AreEqual(new[] { 50, 90 }, profile.CpuPoints.Select(p => p.TempC).ToArray());
        Assert.AreEqual(90, profile.Stages[1].CpuRiseC);
        Assert.AreEqual(FanStage.DisabledTripCelsius, profile.Stages[2].CpuRiseC, "The old last stage must be gone.");
        Assert.IsFalse(profile.TryRemovePoint(gpu: false, 0, null), "Two points are the least a curve needs.");
    }

    [TestMethod]
    public void CloseStages_DoNotDrawTheirLabelsOverEachOther()
    {
        double[] x = [10, 18, 60, 70, 120];
        CollectionAssert.AreEqual(new[] { true, false, true, false, true }, WpfFanCurveControl.LabelsThatFit(x, -1, 24));
    }

    [TestMethod]
    public void SelectedStage_AlwaysKeepsItsLabel()
    {
        double[] x = [10, 18, 60, 70, 120];
        CollectionAssert.AreEqual(new[] { true, false, false, true, true }, WpfFanCurveControl.LabelsThatFit(x, 3, 24));
        CollectionAssert.AreEqual(new[] { false, true, true, false, true }, WpfFanCurveControl.LabelsThatFit(x, 1, 24));
    }
}
