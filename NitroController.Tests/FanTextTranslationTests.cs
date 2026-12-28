using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class FanTextTranslationTests
{
    [TestCleanup]
    public void RestoreLanguage() => LocalizationService.SetLanguage("en-US", persist: false);

    [TestMethod]
    public void EveryFanRuleName_IsTranslated()
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        Assert.AreEqual("Eğri", new MainViewModel(new MockHardwareService()).ActiveFanOverrideReasonText);
        foreach (FanOverrideReason reason in Enum.GetValues<FanOverrideReason>())
        {
            string name = MainViewModel.FormatOverrideReason(reason);
            Assert.AreNotEqual(name, LocalizationService.Translate(name), $"{reason} has no translation.");
        }
    }

    [TestMethod]
    public void SettingsTexts_FollowTheLanguage()
    {
        LocalizationService.SetLanguage("en-US", persist: false);
        var vm = new MainViewModel(new MockHardwareService());
        vm.RefreshLocalizedText();
        string automation = vm.AutomationStatusSummary;
        string modeKey = vm.ModeKeyBindingSummary;
        // The view model also raises changes from background work.
        var raised = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        vm.PropertyChanged += (_, e) => raised.Enqueue(e.PropertyName);
        LocalizationService.SetLanguage("tr-TR", persist: false);
        vm.RefreshLocalizedText();
        CollectionAssert.IsSubsetOf(new[] { nameof(vm.OneTimeFullChargeActionText), nameof(vm.LearnModeKeyActionText),
            nameof(vm.ModeKeyProgramSummary) }, raised);
        Assert.AreEqual("Başlat", vm.BatteryCalibrationActionText);
        Assert.AreNotEqual(automation, vm.AutomationStatusSummary);
        Assert.AreNotEqual(modeKey, vm.ModeKeyBindingSummary);
    }

    [TestMethod]
    [DataRow("Calibration aborted for thermal safety (CPU 97C, GPU 60C).")]
    [DataRow("Calibration aborted for thermal safety: the CPU temperature cannot be read.")]
    [DataRow("Calibration failed: unable to set Auto fan mode during idle probe (0x01).")]
    [DataRow("Stage 1/3: Read-only EC verification (AN515-58 EC 2.12)...")]
    [DataRow("Stage 2/3: Testing gentle Direct-EC level 15/79...")]
    [DataRow("Stage 2/3: Verifying 0 RPM silent stop (0/79)...")]
    [DataRow("Stage 3/3: Restoring EC Auto and verifying readback...")]
    [DataRow("External EC sensor conflict detected (HWiNFO64, 320 ms).")]
    public void CalibrationMessages_AreTranslated(string message)
    {
        LocalizationService.SetLanguage("tr-TR", persist: false);
        Assert.AreNotEqual(message, LocalizationService.Translate(message));
    }
}
