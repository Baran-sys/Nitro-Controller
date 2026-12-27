using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public sealed class ModelAndModeAvailabilityTests
{
    /// <summary>A missed model here lets the BIOS "dGPU only" option through, which leaves the laptop with a black screen.</summary>
    [TestMethod]
    [DataRow("Nitro ANV15-51")]
    [DataRow("Nitro ANV16S-41")]
    [DataRow("nitro v 15 anv15-41")]
    [DataRow("Acer Nitro V 15")]
    [DataRow("NitroV16")]
    [DataRow("  Nitro AN515-57  ")]
    [DataRow("Nitro AN517-41")]
    [DataRow("Predator PH315-54")]
    [DataRow("Nitro Lite NL16-71G")]
    [DataRow("Aspire A715-76G")]
    [DataRow("Swift X SFX14")]
    public void ModelsWithoutAMux_AreBlocked(string model) => Assert.IsTrue(AcerModel.IsKnownNoMuxModel(model));

    [TestMethod]
    [DataRow("Nitro AN515-58")]
    [DataRow("Nitro AN17-51")]
    [DataRow("Predator PH16-71")]
    [DataRow("Predator PHN16-72")]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow(null)]
    public void OtherModels_AreNotBlocked(string? model) => Assert.IsFalse(AcerModel.IsKnownNoMuxModel(model));

    [TestMethod]
    public void OnlyPerformanceAndTurbo_NeedThePowerAdapter()
    {
        foreach (byte mode in ProfileManager.AllModes)
        {
            bool needsAdapter = mode is 0x04 or 0x05;
            Assert.AreEqual(!needsAdapter, ProfileManager.IsModeAvailableForPowerSource(mode, PowerSourceKind.Battery), $"Mode {mode} on battery");
            Assert.IsTrue(ProfileManager.IsModeAvailableForPowerSource(mode, PowerSourceKind.Ac), $"Mode {mode} on AC");
            Assert.IsTrue(ProfileManager.IsModeAvailableForPowerSource(mode, PowerSourceKind.Unknown), $"Mode {mode}, unknown source");
        }
    }

    [TestMethod]
    [DataRow(0x02)]
    [DataRow(0x03)]
    [DataRow(0x07)]
    [DataRow(0xFF)]
    public void UnknownModeCodes_AreNeverAvailable(int mode)
    {
        Assert.IsFalse(ProfileManager.IsModeAvailableForPowerSource((byte)mode, PowerSourceKind.Ac));
        Assert.IsEmpty(ProfileManager.GetAvailableModes([(byte)mode], PowerSourceKind.Ac));
    }

    [TestMethod]
    public void AvailableModes_FollowTheMenuOrder_WhateverOrderTheFirmwareUses()
    {
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0x01, 0x04, 0x05 },
            ProfileManager.GetAvailableModes([0x05, 0x01, 0x03, 0x00, 0x04, 0x06], PowerSourceKind.Ac).ToArray());
        Assert.IsEmpty(ProfileManager.GetAvailableModes(null!, PowerSourceKind.Ac));
    }
}
