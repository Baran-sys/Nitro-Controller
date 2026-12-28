using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class GameProfileEditsTests
{
    [TestMethod]
    public void OnlyAChangedGameCountsAsEdited()
    {
        var edits = new GameProfileEdits();
        var game = new GameProfile { ExecutablePath = @"C:\Games\a.exe", CpuPl1Watts = 45 };
        Assert.IsFalse(edits.IsEdited(game), "A game that was never saved here has nothing to compare with.");
        edits.MarkSaved([game]);
        Assert.IsFalse(edits.IsEdited(game));

        game.CpuPl1Watts = 60;
        Assert.IsTrue(edits.IsEdited(game));
        game.CpuPl1Watts = 45;
        Assert.IsFalse(edits.IsEdited(game), "Going back to the saved value leaves nothing to save.");

        game.FanControlModeOverride = "Max";
        edits.MarkSaved(game);
        Assert.IsFalse(edits.IsEdited(game));
    }

    [TestMethod]
    public void RestoreGivesTheSavedValuesBack()
    {
        var edits = new GameProfileEdits();
        var game = new GameProfile { DisplayName = "A", PowerMode = 4, GpuDeltaWatts = 15, KeyboardLightingOff = true };
        edits.MarkSaved(game);
        game.PowerMode = 5; game.GpuDeltaWatts = null; game.KeyboardLightingOff = null;

        GameProfile restored = edits.Restore(game);

        Assert.AreEqual((byte)4, restored.PowerMode);
        Assert.AreEqual(15, restored.GpuDeltaWatts);
        Assert.IsTrue(restored.KeyboardLightingOff);
        Assert.IsFalse(edits.IsEdited(restored));
    }
}
