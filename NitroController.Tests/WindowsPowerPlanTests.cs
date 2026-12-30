using NitroController.Core.Configuration;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WindowsPowerPlanTests
{
    private static readonly Guid Own = new("0f02c2ca-fd61-4f72-9f9a-ddf262ac0cc9");
    private static readonly Guid Balanced = WindowsPowerPolicy.SchemeBalanced;
    private readonly List<Guid> _activated = [];

    [TestInitialize]
    public void Start()
    {
        WindowsPowerPlans.ActiveReader = () => Own;
        WindowsPowerPlans.Activator = plan => { _activated.Add(plan); return true; };
    }

    [TestCleanup]
    public void Stop()
    {
        WindowsPowerPlans.ListReader = null;
        WindowsPowerPlans.ActiveReader = null;
        WindowsPowerPlans.Activator = null;
        WindowsPowerPolicy.PerModePlanResolver = null;
        ConfigurationService.Instance.Update(cfg => cfg.Tuning.Balanced.WindowsPowerPlan = cfg.Tuning.Turbo.WindowsPowerPlan = null);
    }

    [TestMethod]
    public void RealPlans_AreListedWithTheActiveOne()
    {
        WindowsPowerPlans.ActiveReader = null;
        var plans = WindowsPowerPlans.List();
        Assert.IsTrue(plans.Any(p => p.Id == WindowsPowerPlans.Active()));
        Assert.IsTrue(plans.All(p => p.Name.Length > 0));
    }

    [TestMethod]
    public void Choices_StartWithNoChangeAndKeepEqualNamesApart()
    {
        var names = MainViewModel.PowerPlanChoices([new(Own, "Game", true), new(Balanced, "Game", true)], Own);
        Assert.HasCount(3, names);
        Assert.AreEqual(LocalizationService.Format(UiText.KeepPowerPlanNowEn, "Game"), names[0]);
        CollectionAssert.AreEqual(new[] { "Game", "Game (2)" }, names.Skip(1).ToArray());
    }

    [TestMethod]
    public void ModeChange_SelectsOnlyAChosenPlan()
    {
        var vm = new MainViewModel(new MockHardwareService()) { CpuBoostWriter = _ => true };
        _activated.Clear();
        vm.ApplyCpuBoostForMode(0x05);
        Assert.IsEmpty(_activated, "Without a choice the user's plan stays.");
        ConfigurationService.Instance.Update(cfg => cfg.Tuning.Turbo.WindowsPowerPlan = Balanced);
        vm.ApplyCpuBoostForMode(0x05);
        CollectionAssert.AreEqual(new[] { Balanced }, _activated);
    }

    [TestMethod]
    public void PowerModeChoice_LeavesThePlanAlone()
    {
        var vm = new MainViewModel(new MockHardwareService()) { CpuBoostWriter = _ => true, ActivePowerMode = 0x01 };
        _activated.Clear();
        vm.SetWindowsPowerModeOverrideIndexForModeIndex(2, 3);
        Thread.Sleep(300); // The power mode is written in the background.
        vm.SetWindowsPowerModeOverrideIndexForModeIndex(2, 0);
        Thread.Sleep(300);
        Assert.IsEmpty(_activated);
    }

    [TestMethod]
    public void LaptopsWithoutFirmwareModes_PreferTheChosenPlan()
    {
        WindowsPowerPolicy.PerModePlanResolver = _ => Own;
        Assert.IsTrue(WindowsPowerPolicy.TryApplyPowerSchemeForMode(0x01));
        WindowsPowerPolicy.PerModePlanResolver = null;
        Assert.IsTrue(WindowsPowerPolicy.TryApplyPowerSchemeForMode(0x01));
        CollectionAssert.AreEqual(new[] { Own, Balanced }, _activated);
    }
}
