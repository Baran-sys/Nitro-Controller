using NitroController.Overlay;

namespace NitroController.Tests;

[TestClass]
public class FpsReadoutTests
{
    [TestMethod]
    public void ColumnAppearsAfterThreeSecondsOfFrames()
    {
        var readout = new FpsReadout();
        Assert.IsFalse(readout.IsVisible(0));
        readout.Update(60, 1000);
        Assert.IsFalse(readout.IsVisible(3999));
        readout.Update(60, 4000);
        Assert.IsTrue(readout.IsVisible(4000));
    }

    [TestMethod]
    public void ShortStall_KeepsTheColumn()
    {
        var readout = new FpsReadout();
        readout.Update(60, 0);
        Assert.IsTrue(readout.IsVisible(3000));
        readout.Update(-1, 4000);
        Assert.IsTrue(readout.IsVisible(6999));
        readout.Update(60, 7000);
        Assert.IsTrue(readout.IsVisible(7000), "Returning frames must not start the show delay again.");
    }

    [TestMethod]
    public void LongStallAndReset_HideTheColumn()
    {
        var readout = new FpsReadout();
        readout.Update(60, 0);
        Assert.IsTrue(readout.IsVisible(3000));
        readout.Update(-1, 4000);
        Assert.IsFalse(readout.IsVisible(7000));
        readout.Update(60, 8000);
        Assert.IsFalse(readout.IsVisible(8000));
        Assert.IsTrue(readout.IsVisible(11_000));
        readout.Reset();
        Assert.IsFalse(readout.IsVisible(11_000));
    }
}
