using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Helpers;

namespace NitroController.Tests;

[TestClass]
public sealed class RuntimeAutoAdaptationTests
{
    [TestMethod]
    public void AcerFirmwareProfile_UnseenFutureNitroOrPredator_AutoDetectsModelCodeWithLiveProbe()
    {
        var nitro = AcerFirmwareProfile.For("Nitro AN17-73");
        Assert.AreEqual("AN17-73", nitro.ModelCode);
        Assert.IsTrue(nitro.IsDynamicallyDetected);
        Assert.IsNull(nitro.WmiOperatingModesSupported);

        var nitroV = AcerFirmwareProfile.For("Nitro ANV16-73");
        Assert.AreEqual("ANV16-73", nitroV.ModelCode);
        Assert.IsTrue(nitroV.IsDynamicallyDetected);
        Assert.IsNull(nitroV.WmiOperatingModesSupported);

        var predator = AcerFirmwareProfile.For("Predator PHN16-74");
        Assert.AreEqual("PHN16-74", predator.ModelCode);
        Assert.IsTrue(predator.IsDynamicallyDetected);
        Assert.IsNull(predator.WmiOperatingModesSupported);

        var nonAcer = AcerFirmwareProfile.For("Custom Desktop PC");
        Assert.IsNull(nonAcer.ModelCode);
        Assert.IsFalse(nonAcer.IsDynamicallyDetected);
    }

    [TestMethod]
    public void AcerFirmwareProfile_ExpandedLegacyAndNitroVModels_RecognizedAsKnown()
    {
        foreach (string model in new[] { "Nitro ANV15-41", "Nitro AN515-55", "Nitro AN517-54", "Predator PHN16-72" })
        {
            var profile = AcerFirmwareProfile.For(model);
            Assert.IsNotNull(profile.ModelCode, $"Expected known profile for {model}");
            Assert.IsFalse(profile.IsDynamicallyDetected, $"Expected {model} in KnownModels");
        }
    }

    [TestMethod]
    public void WmiController_SetPowerMode_AutoLearnsBalancedModeResetWhenDirectJumpStaysStuck()
    {
        byte ecMode = 0x04; // Start in Performance
        var writtenModes = new List<byte>();

        using var wmi = new WmiController
        {
            FirmwareProfileOverride = AcerFirmwareProfile.For("Nitro AN17-73")
        };
        wmi.CommandOverride = (method, input) =>
        {
            if (method == AcerWmi.GamingMethods.GetMiscSetting)
            {
                if (input == 0x000Aul)
                {
                    // Supported modes mask: Quiet (bit 0), Balanced (bit 1), Performance (bit 4), Turbo (bit 5)
                    ulong mask = (1ul << 0) | (1ul << 1) | (1ul << 4) | (1ul << 5);
                    return (true, mask << 8);
                }
                if (input == 0x0Bul)
                    return (true, (ulong)ecMode << 8);
            }
            else if (method == AcerWmi.GamingMethods.SetMiscSetting && (input & 0xFF) == 0x0B)
            {
                byte requested = (byte)((input >> 8) & 0xFF);
                writtenModes.Add(requested);

                // Simulate firmware that rejects direct non-Balanced -> non-Balanced jumps
                // (silently stays on ecMode) unless stepped through Balanced (0x01).
                if (requested == 0x01 || ecMode == 0x01)
                    ecMode = requested;

                return (true, 0ul);
            }

            return (false, 0ul);
        };

        Assert.IsFalse(wmi.RuntimeRequiresBalancedModeReset);

        bool ok = wmi.SetPowerMode(0x05); // Performance (0x04) -> Turbo (0x05)
        Assert.IsTrue(ok);
        Assert.AreEqual((byte)0x05, ecMode);
        Assert.IsTrue(wmi.RuntimeRequiresBalancedModeReset, "Should auto-learn Balanced detour requirement.");
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x01, 0x05 }, writtenModes);

        // Next non-Balanced jump (0x05 -> 0x00) should proactively step through 0x01 immediately.
        writtenModes.Clear();
        bool ok2 = wmi.SetPowerMode(0x00);
        Assert.IsTrue(ok2);
        Assert.AreEqual((byte)0x00, ecMode);
        CollectionAssert.AreEqual(new byte[] { 0x01, 0x00 }, writtenModes);
    }

    [TestMethod]
    public void WmiController_EnableRuntimeFixedFanSpeeds_SwitchesWriteOrderingToSpeedBeforeBehavior()
    {
        var callOrder = new List<string>();
        using var wmi = new WmiController
        {
            FirmwareProfileOverride = AcerFirmwareProfile.For("Nitro AN17-73"),
            FanModeOverrideForTests = "Auto"
        };
        wmi.CommandOverride = (method, input) =>
        {
            callOrder.Add(method);
            return (true, 0ul);
        };

        // Initially BoostOverAuto: SetFanBehavior comes BEFORE SetFanSpeed.
        Assert.IsTrue(wmi.SetFanControlWmi(2, 45, 45));
        Assert.AreEqual(AcerWmi.GamingMethods.SetFanBehavior, callOrder[0]);

        // After runtime FixedDuty adaptation: SetFanSpeed MUST come BEFORE SetFanBehavior.
        callOrder.Clear();
        wmi.EnableRuntimeFixedFanSpeeds("unit-test-stall");
        Assert.IsTrue(wmi.RuntimeFixedFanSpeeds);
        Assert.IsTrue(wmi.SetFanControlWmi(2, 50, 50));
        Assert.AreEqual(AcerWmi.GamingMethods.SetFanSpeed, callOrder[0]);
        Assert.AreEqual(AcerWmi.GamingMethods.SetFanBehavior, callOrder[^1]);

        // Explicit BoostOverAuto override still takes precedence over runtime learning.
        callOrder.Clear();
        wmi.FanModeOverrideForTests = "BoostOverAuto";
        wmi.InvalidateFanTargets();
        Assert.IsTrue(wmi.SetFanControlWmi(2, 55, 55));
        Assert.AreEqual(AcerWmi.GamingMethods.SetFanBehavior, callOrder[0]);
    }

    [TestMethod]
    public void DeviceStartupVerifier_DetectsConflictingAcerServicesAndDynamicProfile()
    {
        var hw = new MockHardwareService();
        var inputWithConflict = new DeviceStartupCheckInput(
            ModelName: "Nitro AN17-73",
            BaseBoardProduct: "TestBoard",
            BiosVersion: "V1.00",
            EcVersion: "1.00",
            WmiApgeSubscribed: true,
            WmiGenericSubscribed: true,
            HidModeKeyReaders: 0,
            KeyboardHookInstalled: true,
            IsRgbSupported: true,
            HasFanCalibration: true,
            PreviousHardwareFingerprint: null,
            RunningConflictingServices: ["NitroSenseService", "AcerQuickAccessService"]);

        var result = DeviceStartupVerifier.Verify(hw, inputWithConflict);
        Assert.IsTrue(result.FirmwareProfileName.Contains("AN17-73 [Auto]", StringComparison.Ordinal));
        var conflictCheck = System.Linq.Enumerable.First(result.Checks, c => c.Feature == "VendorServiceConflict");
        Assert.AreEqual(VerificationCheckStatus.Warning, conflictCheck.Status);
        StringAssert.Contains(conflictCheck.Detail, "NitroSenseService");
        Assert.IsFalse(result.AllCoreChecksPassed);

        var inputClean = inputWithConflict with { RunningConflictingServices = Array.Empty<string>() };
        var cleanResult = DeviceStartupVerifier.Verify(hw, inputClean);
        var cleanCheck = System.Linq.Enumerable.First(cleanResult.Checks, c => c.Feature == "VendorServiceConflict");
        Assert.AreEqual(VerificationCheckStatus.Ok, cleanCheck.Status);
    }

    [TestMethod]
    public void AppLogger_PersistsAutoAdaptTag()
    {
        Assert.IsTrue(AppLogger.ShouldPersist("[AutoAdapt] Learned RequiresBalancedModeReset=true"));
    }
}
