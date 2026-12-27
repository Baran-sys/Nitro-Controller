using System.Security.Cryptography;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class UpdateInstallerTests
{
    private string _dir = null!;
    private string _exe = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Directory.CreateTempSubdirectory("NitroControllerUpdate-").FullName;
        _exe = Path.Combine(_dir, "NitroController.exe");
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_dir, true);

    [TestMethod]
    public void VerifiedFile_IsOnlyOpenedWithTheRightContents()
    {
        File.WriteAllText(_exe, "new");
        string sha = Convert.ToHexString(SHA256.HashData("new"u8));
        using (FileStream? stream = UpdateInstaller.OpenVerified(_exe, sha.ToLowerInvariant()))
        {
            Assert.IsNotNull(stream);
            Assert.ThrowsExactly<IOException>(() => File.WriteAllText(_exe, "swapped"));
        }
        File.WriteAllText(_exe, "swapped");
        Assert.IsNull(UpdateInstaller.OpenVerified(_exe, sha));
        Assert.IsNull(UpdateInstaller.OpenVerified(Path.Combine(_dir, "missing.exe"), sha));
        File.Delete(_exe); // Neither result may keep the file locked.
    }

    [TestMethod]
    public void RestoreBackup_BringsThePreviousExeBack()
    {
        File.WriteAllText(_exe, "broken new version");
        Assert.IsFalse(UpdateInstaller.RestoreBackup(_exe, out string error));
        Assert.AreNotEqual("", error);
        Assert.AreEqual("broken new version", File.ReadAllText(_exe));

        File.WriteAllText(_exe + UpdateInstaller.BackupSuffix, "previous");
        Assert.IsTrue(UpdateInstaller.RestoreBackup(_exe, out _));
        Assert.AreEqual("previous", File.ReadAllText(_exe));
        Assert.IsFalse(File.Exists(_exe + UpdateInstaller.BackupSuffix));
    }

    [TestMethod]
    public async Task CleanUp_RemovesTheBackupAndCutOffDownloadsOnly()
    {
        string settings = Path.Combine(_dir, "nitro-controller.json");
        string foreign = Path.Combine(_dir, "Other.staged.exe");
        string staged = UpdateInstaller.StagedPathFor(_exe, "v3.8.0");
        foreach (string file in new[] { _exe, _exe + ".old", staged, foreign, settings })
            File.WriteAllText(file, "x");

        await UpdateInstaller.CleanUpLeftoversAsync(_exe, TimeSpan.Zero);

        CollectionAssert.AreEquivalent(new[] { _exe, foreign, settings }, Directory.GetFiles(_dir));
    }
}
