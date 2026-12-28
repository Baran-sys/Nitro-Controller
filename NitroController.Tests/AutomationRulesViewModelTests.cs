using NitroController.Core.Automation;
using NitroController.Core.Configuration;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class AutomationRulesViewModelTests
{
    private int _changes;

    [TestInitialize]
    [TestCleanup]
    public void NoRules() => ConfigurationService.Instance.Update(cfg => cfg.General.AutomationRules = []);

    private AutomationRulesViewModel Model() => new(["Quiet", "Balanced"], ["60 Hz"], () => _changes++);
    private static List<AutomationRule> Saved => ConfigurationService.Instance.GetCurrent().General.AutomationRules;

    [TestMethod]
    [DataRow("Plugged in", "Performance Mode", "Quiet", AutomationActionType.SetPowerMode, "quiet")]
    [DataRow("On battery", "Fans", "Max", AutomationActionType.SetFanMode, "Max")]
    [DataRow("External display connected", "Refresh Rate", "60 Hz", AutomationActionType.SetRefreshRate, "60")]
    [DataRow("Time of day", "Keyboard light", "Off", AutomationActionType.SetRgbEnabled, "off")]
    [DataRow("App running", "Keyboard brightness", "25%", AutomationActionType.SetRgbBrightness, "25")]
    public void AddedRule_IsOneTheEngineRuns(string trigger, string action, string value, AutomationActionType type, string parameter)
    {
        var model = Model();
        model.SelectedTrigger = trigger;
        model.SelectedAction = action;
        model.SelectedValue = value;
        model.AppName = @"""C:\Games\Game.exe""";
        model.AddCommand.Execute(null);

        Assert.HasCount(1, Saved, model.Message);
        Assert.AreEqual(type, Saved[0].Action);
        Assert.AreEqual(parameter, Saved[0].ActionParameter);
        var context = new AutomationContext(IsOnAcPower: trigger != "On battery", HasExternalMonitor: true, new TimeOnly(23, 0), ["game"]);
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(Saved[0], context));
        Assert.AreEqual(1, _changes);
    }

    [TestMethod]
    [DataRow("22:00", "22:00")]
    [DataRow("25:00", "07:00")]
    [DataRow("", "07:00")]
    public void WrongTimes_AreRefusedWithAReason(string from, string to)
    {
        var model = Model();
        model.SelectedTrigger = "Time of day";
        (model.TimeFrom, model.TimeTo) = (from, to);
        model.AddCommand.Execute(null);
        Assert.IsEmpty(Saved);
        Assert.AreNotEqual(string.Empty, model.Message);
    }

    [TestMethod]
    public void SameRuleTwice_AndAnEmptyApp_AreRefused()
    {
        var model = Model();
        model.AddCommand.Execute(null);
        model.AddCommand.Execute(null);
        Assert.HasCount(1, Saved);
        Assert.AreNotEqual(string.Empty, model.Message);
        model.SelectedTrigger = "App running";
        model.AddCommand.Execute(null);
        Assert.HasCount(1, Saved);
    }

    [TestMethod]
    [DataRow(@"C:\Games\")]
    [DataRow("\" \"")]
    public void AnAppWithoutAFileName_IsRefused(string app)
    {
        var model = new AutomationRulesViewModel(["Quiet"], [], () => { }) { SelectedTrigger = "App running", AppName = app };
        model.AddCommand.Execute(null);
        Assert.IsTrue(model.HasNoRules);
        Assert.AreNotEqual("", model.Message);
    }

    [TestMethod]
    public void HandWrittenRules_AreShownToo()
    {
        ConfigurationService.Instance.Update(cfg => cfg.General.AutomationRules =
            [new() { Trigger = AutomationTriggerType.BatteryPower, Action = AutomationActionType.SleepDgpu }, new(), null!,
             new() { Trigger = (AutomationTriggerType)99, Action = (AutomationActionType)99, ActionParameter = null! }]);
        var model = Model();
        Assert.HasCount(3, model.Rules);
        model.RemoveCommand.Execute(model.Rules[2]);
        Assert.HasCount(2, model.Rules);
    }

    [TestMethod]
    public void WithoutRefreshRates_ThatChangeIsNotOffered() =>
        Assert.DoesNotContain("Refresh Rate", new AutomationRulesViewModel(["Quiet"], [], () => { }).ActionNames);
}
