using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class UnsavedEditsTests
{
    [TestMethod]
    public void LoadedDraft_IsUnsavedOnlyAfterAnEditAndUntilTheSave()
    {
        var drafts = new DraftSet<int, ModeTuningConfig>();
        Assert.IsFalse(drafts.HasUnsavedEdits);
        drafts.Load(2, new ModeTuningConfig { CpuPl1Watts = 45 });
        Assert.IsFalse(drafts.HasUnsavedEdits);

        drafts[2].GpuCoreClockOffsetMhz = 100;
        Assert.IsTrue(drafts.HasUnsavedEdits);
        drafts.MarkSaved(2);
        Assert.IsFalse(drafts.HasUnsavedEdits);

        drafts[2].GpuCoreClockOffsetMhz = 0;
        Assert.IsTrue(drafts.HasUnsavedEdits);
        drafts[2].GpuCoreClockOffsetMhz = 100;
        Assert.IsFalse(drafts.HasUnsavedEdits, "Going back to the saved value leaves nothing to save.");
    }

    [TestMethod]
    public void DraftCopiedToAnotherMode_CountsAsUnsavedUntilAllAreSaved()
    {
        var drafts = new DraftSet<int, ModeTuningConfig>();
        drafts.Load(0, new ModeTuningConfig());
        drafts[1] = new ModeTuningConfig { CpuPl1Watts = 30 };
        Assert.IsTrue(drafts.HasUnsavedEdits);
        drafts.MarkAllSaved();
        Assert.IsFalse(drafts.HasUnsavedEdits);
        drafts[1].CpuPl1Watts = 35;
        drafts.Clear();
        Assert.IsFalse(drafts.HasUnsavedEdits);
    }

    [TestMethod]
    public void FanDraft_IsUnsavedOnlyWhenTheUserChangedSomething()
    {
        var saved = NitroController.Mode.FanCurveProfile.CreateDefault(1);
        var draft = saved.Copy();
        draft.MinRpmFloor = 2100;
        Assert.IsFalse(NitroController.Frontend.Views.FanCurveWindow.DiffersFromSaved(draft, saved));
        draft.CpuPoints[0].Rpm += 100;
        Assert.IsTrue(NitroController.Frontend.Views.FanCurveWindow.DiffersFromSaved(draft, saved));
    }
}
