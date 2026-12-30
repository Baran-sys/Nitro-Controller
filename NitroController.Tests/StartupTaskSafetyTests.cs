using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class StartupTaskSafetyTests
{
    private const string Users = "S-1-5-32-545", SomeUser = "S-1-5-21-1-2-3-1001", CreatorOwner = "S-1-3-0";
    private const int ReadAndExecute = 0x1200A9, Modify = 0x1301BF, Full = 0x1F01FF, GenericAll = 0x10000000;
    private const int GenericReadExecute = unchecked((int)0xA0000000);

    private string _dir = null!;
    private string _exe = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Directory.CreateTempSubdirectory("NitroControllerSafety-").FullName;
        _exe = Path.Combine(_dir, "NitroController.exe");
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_dir, true);

    // As icacls shows them on a folder in Program Files.
    private static readonly PathAccessEntry[] ProgramFilesRules =
    [
        new(PathAccessRules.TrustedInstallerSid, Full, true, false),
        new(PathAccessRules.SystemSid, Full, true, false),
        new(PathAccessRules.SystemSid, GenericAll, true, true),
        new(PathAccessRules.AdministratorsSid, Full, true, false),
        new(Users, ReadAndExecute, true, false),
        new(Users, GenericReadExecute, true, true),
        new(CreatorOwner, GenericAll, true, true),
        new("S-1-15-2-1", ReadAndExecute, true, false)
    ];

    [TestMethod]
    public void ProgramFilesRules_AreProtected()
    {
        Assert.IsTrue(PathAccessRules.OnlyAdministratorsCanChange(PathAccessRules.AdministratorsSid, ProgramFilesRules));
        Assert.IsTrue(PathAccessRules.OnlyAdministratorsCanChange(PathAccessRules.TrustedInstallerSid, ProgramFilesRules));
    }

    [TestMethod]
    [DataRow(Users, Modify, false)]
    [DataRow(SomeUser, Modify, false)]          // A folder given to one account, not to the Users group.
    [DataRow("S-1-5-4", 0x2, false)]            // Interactive users may write.
    [DataRow("S-1-5-11", 0x40, false)]          // Deleting children is enough to swap the exe.
    [DataRow(SomeUser, 0x40000, false)]         // May rewrite the rules.
    [DataRow(Users, GenericAll, true)]          // Only for new children, like the unpacked DLLs.
    [DataRow(CreatorOwner, Full, false)]
    public void OneMoreWriter_MakesTheFolderUnsafe(string sid, int mask, bool inheritOnly) =>
        Assert.IsFalse(PathAccessRules.OnlyAdministratorsCanChange(PathAccessRules.AdministratorsSid,
            [.. ProgramFilesRules, new(sid, mask, true, inheritOnly)]));

    [TestMethod]
    public void DenyRule_IsNotTakenForAPermission() =>
        Assert.IsTrue(PathAccessRules.OnlyAdministratorsCanChange(PathAccessRules.AdministratorsSid,
            [.. ProgramFilesRules, new(Users, Modify, false, false)]));

    [TestMethod]
    [DataRow(SomeUser)]
    [DataRow(null)]
    public void OwnerWithoutAdministratorRights_MakesTheFolderUnsafe(string? owner) =>
        Assert.IsFalse(PathAccessRules.OnlyAdministratorsCanChange(owner, ProgramFilesRules));

    [TestMethod]
    public void BootCommandLine_KeepsUnpackedFilesNextToTheExe()
    {
        string line = BootRuntimeCache.BuildCommandLine(_exe, "--apply-lighting");
        Assert.AreEqual($"/d /v:off /s /c \"set \"DOTNET_BUNDLE_EXTRACT_BASE_DIR={_dir}{Path.DirectorySeparatorChar}Nitro-Controller.runtime\"&& \"{_exe}\" --apply-lighting\"", line);
        Assert.IsTrue(BootRuntimeCache.CanBeLaunched(@"C:\Program Files (x86)\A & B\NitroController.exe"));
        Assert.IsFalse(BootRuntimeCache.CanBeLaunched(@"C:\Program Files\%TEMP%\NitroController.exe"));
    }

    [TestMethod]
    public void OlderUnpackedVersions_AreRemovedButNothingElse()
    {
        string versions = Path.Combine(_dir, "Nitro-Controller.runtime", "NitroController");
        string running = Directory.CreateDirectory(Path.Combine(versions, "new")).FullName;
        Directory.CreateDirectory(Path.Combine(versions, "old", "sub"));
        string unrelated = Directory.CreateDirectory(Path.Combine(_dir, "runtime", "NitroController", "x")).FullName;

        // Not started from the cache, like the normal app: touches nothing.
        BootRuntimeCache.RemoveOlderVersions(_exe, unrelated);
        Assert.HasCount(2, Directory.GetDirectories(versions));

        BootRuntimeCache.RemoveOlderVersions(_exe, running + Path.DirectorySeparatorChar);
        CollectionAssert.AreEqual(new[] { running }, Directory.GetDirectories(versions));
        Assert.IsTrue(Directory.Exists(unrelated));

        BootRuntimeCache.Remove(_exe);
        Assert.IsFalse(Directory.Exists(Path.Combine(_dir, "Nitro-Controller.runtime")));
        Assert.IsTrue(Directory.Exists(unrelated));
    }

    [TestMethod]
    public void MissingBootLighting_IsExplainedOnlyWhileStartupIsOn()
    {
        Assert.AreEqual(UiText.BootLightingNeedsProgramFilesEn, UiText.BootLightingNote(true, StartupTaskService.BootLighting.FolderNotProtected));
        Assert.AreEqual(UiText.BootLightingFailedEn, UiText.BootLightingNote(true, StartupTaskService.BootLighting.Failed));
        Assert.AreEqual("", UiText.BootLightingNote(true, StartupTaskService.BootLighting.Registered));
        Assert.AreEqual("", UiText.BootLightingNote(true, StartupTaskService.BootLighting.Unknown));
        Assert.AreEqual("", UiText.BootLightingNote(false, StartupTaskService.BootLighting.FolderNotProtected));
        foreach (string language in new[] { "tr-TR", "zh-CN", "hi-IN", "es-ES", "fr-FR" })
        foreach (string text in new[] { UiText.BootLightingNeedsProgramFilesEn, UiText.BootLightingFailedEn })
            Assert.IsTrue(UiText.For(language)!.ContainsKey(text), language);
    }
}
