using NitroController.Frontend.Controls;

namespace NitroController.Tests;

[TestClass]
public sealed class FanCurveChartLabelTests
{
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
