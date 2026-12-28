using System;
using System.Collections.Generic;
using System.IO;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SecurityCatalogIssueReportTests
{
    [TestMethod]
    public void AntiCheatSafeMode_BlocksDriverInit_AndResetsCleanlyWhenDisabled()
    {
        var events = new List<bool>();
        void Handler(bool value) => events.Add(value);

        HardwareSecurityPolicy.AntiCheatSafeModeChanged += Handler;
        try
        {
            CpuDriverRuntime.ApplyAntiCheatSafeMode(true);

            Assert.IsTrue(HardwareSecurityPolicy.IsAntiCheatSafeMode);
            Assert.IsNull(CpuDriverRuntime.Backend);
            Assert.IsNull(CpuDriverRuntime.Telemetry);
            Assert.IsNull(CpuDriverRuntime.PowerLimits);
            Assert.IsNull(CpuDriverRuntime.DirectEcMmioBackend);
            Assert.AreEqual("Disabled (Anti-Cheat Safe Mode — pure userspace).", CpuDriverRuntime.Status);
            Assert.AreEqual("Disabled (Anti-Cheat Safe Mode — pure userspace).", CpuDriverRuntime.DirectEcMmioStatus);

            CpuDriverRuntime.ApplyAntiCheatSafeMode(false);

            Assert.IsFalse(HardwareSecurityPolicy.IsAntiCheatSafeMode);
            Assert.AreEqual("PawnIO driver has not been initialized.", CpuDriverRuntime.Status);
            Assert.AreEqual("Direct-EC MMIO driver not requested.", CpuDriverRuntime.DirectEcMmioStatus);
            CollectionAssert.AreEqual(new[] { true, false }, events);
        }
        finally
        {
            HardwareSecurityPolicy.AntiCheatSafeModeChanged -= Handler;
            CpuDriverRuntime.ApplyAntiCheatSafeMode(false);
        }
    }

    [TestMethod]
    public void StoredSafeMode_ThatCannotBeRead_KeepsTheDriverOff()
    {
        try
        {
            CpuDriverRuntime.ApplyStoredSafeMode(() => false);
            Assert.IsFalse(HardwareSecurityPolicy.IsAntiCheatSafeMode);

            CpuDriverRuntime.ApplyStoredSafeMode(() => throw new InvalidOperationException("damaged settings"));
            Assert.IsTrue(HardwareSecurityPolicy.IsAntiCheatSafeMode);
        }
        finally { CpuDriverRuntime.ApplyAntiCheatSafeMode(false); }
    }

    [TestMethod]
    public void ExternalDeviceCatalog_ValidJsonOverride_WinsInAcerFirmwareProfileFor()
    {
        const string json = """
        {
          "profiles": [
            {
              "modelPrefix": "AN17-41",
              "family": "Nitro 17",
              "fanControlStyle": "FixedDuty",
              "requiresBalancedResetBeforeApply": true,
              "modeChangeSettleMs": 450,
              "supportsTurboMode": true,
              "supportsEcoMode": false,
              "supportsCustomFanControl": true,
              "notes": "Community verified profile"
            }
          ]
        }
        """;

        try
        {
            Assert.IsTrue(ExternalDeviceCatalog.LoadFromJson(json));

            var resolved = AcerFirmwareProfile.For("AN17-41-R58V");
            Assert.IsTrue(resolved.IsExternalOverride);
            Assert.AreEqual("AN17-41", resolved.ModelCode);
            Assert.AreEqual("Nitro 17", resolved.Family);
            Assert.IsTrue(resolved.FixedFanSpeeds);
            Assert.IsTrue(resolved.RequiresBalancedModeReset);
            Assert.AreEqual(450, resolved.ModeChangeSettleMs);
            Assert.IsTrue(resolved.SupportsTurboMode);
            Assert.IsFalse(resolved.SupportsEcoMode);
            Assert.IsTrue(resolved.SupportsCustomFanControl);
            Assert.AreEqual("Community verified profile", resolved.Notes);
        }
        finally
        {
            ExternalDeviceCatalog.ClearOverrides();
        }
    }

    [TestMethod]
    public void ExternalDeviceCatalog_LongestPrefixWins_CaseInsensitive()
    {
        const string json = """
        {
          "profiles": [
            {
              "modelPrefix": "AN17",
              "family": "Nitro 17 Base",
              "fanControlStyle": "BoostOverAuto",
              "modeChangeSettleMs": 200
            },
            {
              "modelPrefix": "AN17-41-R5",
              "family": "Nitro 17 R5 Specific",
              "fanControlStyle": "FixedDuty",
              "modeChangeSettleMs": 600
            },
            {
              "modelPrefix": "AN17-41",
              "family": "Nitro 17 41",
              "fanControlStyle": "BoostOverAuto",
              "modeChangeSettleMs": 350
            }
          ]
        }
        """;

        try
        {
            Assert.IsTrue(ExternalDeviceCatalog.LoadFromJson(json));

            Assert.IsTrue(ExternalDeviceCatalog.TryResolve("an17-41-r58v", out var specific));
            Assert.IsNotNull(specific);
            Assert.AreEqual("AN17-41-R5", specific.ModelCode);
            Assert.IsTrue(specific.FixedFanSpeeds);
            Assert.AreEqual(600, specific.ModeChangeSettleMs);

            Assert.IsTrue(ExternalDeviceCatalog.TryResolve("AN17-41-R999", out var mid));
            Assert.IsNotNull(mid);
            Assert.AreEqual("AN17-41", mid.ModelCode);
            Assert.IsFalse(mid.FixedFanSpeeds);
            Assert.AreEqual(350, mid.ModeChangeSettleMs);
        }
        finally
        {
            ExternalDeviceCatalog.ClearOverrides();
        }
    }

    [TestMethod]
    public void ExternalDeviceCatalog_ClampsSettleMs_SkipsBlankPrefix_AndIgnoresInvalidJson()
    {
        const string validWithOutOfBounds = """
        {
          "profiles": [
            {
              "modelPrefix": "   ",
              "family": "ShouldBeIgnored"
            },
            {
              "modelPrefix": "PHN16-71",
              "modeChangeSettleMs": -250
            },
            {
              "modelPrefix": "PHN16-72",
              "modeChangeSettleMs": 99999
            }
          ]
        }
        """;

        try
        {
            Assert.IsTrue(ExternalDeviceCatalog.LoadFromJson(validWithOutOfBounds));
            Assert.AreEqual(2, ExternalDeviceCatalog.LoadedProfileCount);

            Assert.IsTrue(ExternalDeviceCatalog.TryResolve("PHN16-71", out var low));
            Assert.IsNotNull(low);
            Assert.AreEqual(0, low.ModeChangeSettleMs);

            Assert.IsTrue(ExternalDeviceCatalog.TryResolve("PHN16-72", out var high));
            Assert.IsNotNull(high);
            Assert.AreEqual(3000, high.ModeChangeSettleMs);

            // Invalid JSON must not throw and must not crash catalog resolution.
            Assert.IsFalse(ExternalDeviceCatalog.LoadFromJson("{ not valid json !!!"));
            Assert.IsTrue(ExternalDeviceCatalog.TryResolve("PHN16-72", out var stillThere));
            Assert.IsNotNull(stillThere);
        }
        finally
        {
            ExternalDeviceCatalog.ClearOverrides();
        }
    }

    [TestMethod]
    public void ExternalDeviceCatalog_LoadFromFile_LoadsTempProfileFile()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"nitro-catalog-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempPath, """
            {
              "profiles": [
                {
                  "modelPrefix": "ANV16-99",
                  "family": "Nitro V 16 Custom",
                  "fanControlStyle": "FixedDuty",
                  "modeChangeSettleMs": 500
                }
              ]
            }
            """);

            Assert.IsTrue(ExternalDeviceCatalog.LoadFromFile(tempPath));
            var resolved = AcerFirmwareProfile.For("ANV16-99-Test");
            Assert.IsTrue(resolved.IsExternalOverride);
            Assert.AreEqual("ANV16-99", resolved.ModelCode);
            Assert.AreEqual(500, resolved.ModeChangeSettleMs);
        }
        finally
        {
            ExternalDeviceCatalog.ClearOverrides();
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [TestMethod]
    public void GitHubIssueReportBuilder_IncludesSystemSummaryChecksAndSanitizesPii()
    {
        var verification = new DeviceVerificationResult(
            HardwareFingerprint: "AN17-41|BoardX|V1.15|EC1.04",
            ModelName: "Nitro AN17-41",
            FirmwareProfileName: "AN17-41 (FixedDuty)",
            IsFirstRunOrHardwareChanged: true,
            Checks:
            [
                new DeviceFeatureCheck("PowerModes", VerificationCheckStatus.Ok, "4 modes supported, active=Balanced"),
                new DeviceFeatureCheck("ModeKey", VerificationCheckStatus.Warning, "No listener on C:\\Users\\SecretUser\\NitroController"),
                new DeviceFeatureCheck("KeyboardLighting", VerificationCheckStatus.Unsupported, "No RGB controller detected")
            ],
            SummaryLine: "Nitro AN17-41 verified with 1 warning(s)",
            DetailedLogReport: "[DeviceVerify] details");

        string[] logs =
        [
            "[AutoAdapt] Loaded profile from C:\\Users\\SecretUser\\AppData\\Local\\NitroController\\device-profiles.json",
            "[AutoAdapt] api_key=super_secret_value_12345 Bearer abcdefghijklmnop",
            "[AutoAdapt] Anti-Cheat Safe Mode (Pure Userspace) = False"
        ];

        string md = GitHubIssueReportBuilder.BuildMarkdown(
            appVersion: "2.4.0-test",
            modelName: "Nitro AN17-41",
            biosVersion: "V1.15",
            ecVersion: "EC1.04",
            verification: verification,
            recentAutoAdaptLines: logs);

        StringAssert.Contains(md, "2.4.0-test");
        StringAssert.Contains(md, "Nitro AN17-41");
        StringAssert.Contains(md, "V1.15");
        StringAssert.Contains(md, "EC1.04");
        StringAssert.Contains(md, "AN17-41 (FixedDuty)");
        StringAssert.Contains(md, "[PASS]");
        StringAssert.Contains(md, "[WARN]");
        StringAssert.Contains(md, "[FAIL/UNSUPPORTED]");
        StringAssert.Contains(md, "PowerModes");
        StringAssert.Contains(md, "ModeKey");
        StringAssert.Contains(md, "KeyboardLighting");
        StringAssert.Contains(md, "### Steps to Reproduce");
        StringAssert.Contains(md, "[AutoAdapt] Anti-Cheat Safe Mode (Pure Userspace) = False");

        // Ensure PII and secrets are redacted
        Assert.IsFalse(md.Contains("SecretUser", StringComparison.OrdinalIgnoreCase), "Username should be redacted.");
        Assert.IsFalse(md.Contains("super_secret_value_12345", StringComparison.Ordinal), "API key should be redacted.");
        Assert.IsFalse(md.Contains("abcdefghijklmnop", StringComparison.Ordinal), "Bearer token should be redacted.");
        StringAssert.Contains(md, "<redacted>");
    }

    [TestMethod]
    public void GitHubIssueReportBuilder_HandlesNullVerificationAndLogs()
    {
        string md = GitHubIssueReportBuilder.BuildMarkdown(
            appVersion: "2.4.0",
            modelName: "Predator PHN16-71",
            biosVersion: null,
            ecVersion: null,
            verification: null,
            recentAutoAdaptLines: null);

        StringAssert.Contains(md, "2.4.0");
        StringAssert.Contains(md, "Predator PHN16-71");
        StringAssert.Contains(md, "### Device Startup Verification");
        StringAssert.Contains(md, "### Steps to Reproduce");
    }
}
