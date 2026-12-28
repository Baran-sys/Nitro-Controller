using NitroController.Core.Hardware;

namespace NitroController.Tests;

/// <summary>External EC profiles name raw memory addresses, so every limit is checked at its exact edge.</summary>
[TestClass]
public sealed class CompalEcProfileRegistryTests
{
    private static CompalEcProfileRegistry.JsonProfileDto ValidDto() => new()
    {
        ProfileId = " test-profile ",
        ModelToken = "AN515-99",
        ExpectedBaseBoard = "  ",
        EcVersion = "1.00",
        ExpectedMmioBaseHex = "0xFE0B0800",
        MaxDirectLevel = 79,
        CpuFlagsXramHex = "0xF506",
        CpuLevelXramHex = "0xF525",
        GpuFlagsXramHex = "0xF52D",
        GpuLevelXramHex = "0xF54C"
    };

    [TestMethod]
    public void ValidProfile_KeepsItsAddresses_AndAlwaysNeedsLiveQualification()
    {
        Assert.IsTrue(CompalEcProfileRegistry.TryValidateDto(ValidDto(), out var profile, out string error), error);

        Assert.AreEqual("test-profile", profile!.ProfileId);
        Assert.IsNull(profile.ExpectedBaseBoard, "A blank board name means any board.");
        Assert.AreEqual(0xFE0B0800UL, profile.ExpectedMmioBase);
        Assert.AreEqual((byte)79, profile.MaxDirectLevel);
        Assert.AreEqual((ushort)0xF506, profile.CpuFlagsXram);
        Assert.AreEqual((ushort)0xF525, profile.CpuLevelXram);
        Assert.AreEqual((ushort)0xF52D, profile.GpuFlagsXram);
        Assert.AreEqual((ushort)0xF54C, profile.GpuLevelXram);
        Assert.IsTrue(profile.RequiresLiveQualification);
    }

    [TestMethod]
    [DataRow("0xFC000000", true)]
    [DataRow("feffffff", true)]
    [DataRow("0xFBFFFFFF", false)]
    [DataRow("0xFF000000", false)]
    [DataRow("0x1FE0B0800", false)] // The low 32 bits alone would look valid.
    [DataRow("0xFE0B08001FE0B0800", false)] // Does not fit in 64 bits.
    [DataRow("-1", false)]
    [DataRow("EC", false)]
    [DataRow("not hex", false)]
    [DataRow("", false)]
    [DataRow(null, false)]
    public void MmioBase_MustBeInsideTheEcWindow(string? value, bool accepted)
    {
        var dto = ValidDto();
        dto.ExpectedMmioBaseHex = value;
        AssertValidation(dto, accepted);
    }

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(9, false)]
    [DataRow(10, true)]
    [DataRow(120, true)]
    [DataRow(121, false)]
    [DataRow(255, false)]
    public void MaxDirectLevel_MustFitTheFanTable(int level, bool accepted)
    {
        var dto = ValidDto();
        dto.MaxDirectLevel = (byte)level;
        AssertValidation(dto, accepted);
    }

    [TestMethod]
    [DataRow("0xF300", true)]
    [DataRow("0xF5FF", true)]
    [DataRow("0xF2FF", false)]
    [DataRow("0xF600", false)]
    [DataRow("0x1F506", false)] // Must not be cut down to 0xF506.
    [DataRow("", false)]
    [DataRow(null, false)]
    public void EveryFanRegister_MustBeInsideTheFanArea(string? value, bool accepted)
    {
        Action<CompalEcProfileRegistry.JsonProfileDto>[] registers =
        [
            dto => dto.CpuFlagsXramHex = value,
            dto => dto.CpuLevelXramHex = value,
            dto => dto.GpuFlagsXramHex = value,
            dto => dto.GpuLevelXramHex = value
        ];
        foreach (var setRegister in registers)
        {
            var dto = ValidDto();
            setRegister(dto);
            AssertValidation(dto, accepted);
        }
    }

    [TestMethod]
    public void MissingIdentity_IsRejected()
    {
        AssertValidation(null, accepted: false);
        foreach (string? blank in new[] { null, "", "  " })
        {
            var noId = ValidDto();
            noId.ProfileId = blank;
            AssertValidation(noId, accepted: false);

            var noModel = ValidDto();
            noModel.ModelToken = blank;
            AssertValidation(noModel, accepted: false);

            var noVersion = ValidDto();
            noVersion.EcVersion = blank;
            AssertValidation(noVersion, accepted: false);
        }
    }

    [TestMethod]
    public void ProfileFile_IsOptional_AndABrokenOneIsIgnored()
    {
        string folder = Directory.CreateTempSubdirectory("NitroControllerEcProfiles").FullName;
        try
        {
            string path = Path.Combine(folder, "ec-profiles.json");
            Assert.IsEmpty(CompalEcProfileRegistry.LoadFromFileIfPresent(path));

            File.WriteAllText(path, "[ { \"profileId\": ");
            Assert.IsEmpty(CompalEcProfileRegistry.LoadFromFileIfPresent(path));

            // One bad entry must not take the good one with it.
            var bad = ValidDto();
            bad.MaxDirectLevel = 0;
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new[] { null, bad, ValidDto() }));
            Assert.AreEqual("test-profile", CompalEcProfileRegistry.LoadFromFileIfPresent(path).Single().ProfileId);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void AssertValidation(CompalEcProfileRegistry.JsonProfileDto? dto, bool accepted)
    {
        Assert.AreEqual(accepted, CompalEcProfileRegistry.TryValidateDto(dto, out var profile, out string error), error);
        Assert.AreEqual(accepted, profile is not null);
        Assert.AreEqual(accepted, error.Length == 0, "A rejected profile needs a reason for the log.");
    }
}
