using System.Security.Principal;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DataFolderTests
{
    private string _dir = null!, _data = null!, _old = null!, _cwd = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "NitroDataFolder-" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_dir, "data");
        _old = Path.Combine(_dir, "old");
        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_old);
        _cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_old);
        DataFolder.Current = _data;
    }

    [TestCleanup]
    public void Cleanup()
    {
        DataFolder.Current = null;
        Directory.SetCurrentDirectory(_cwd);
        Directory.Delete(_dir, true);
    }

    private string NewFile => Path.Combine(_data, ConfigurationService.ConfigFileName);

    private static void WriteSettings(string path, bool light)
    {
        new ConfigurationService(path).Update(c => c.General.KeepAwakeEnabled = light);
        Assert.IsTrue(File.Exists(path));
    }

    [TestMethod]
    [DataRow(ConfigurationService.ConfigFileName)]
    [DataRow(LegacyFiles.ConfigFileName)]
    public void SettingsNextToTheApp_AreCopiedAndTheOldFileStays(string oldName)
    {
        string old = Path.Combine(_old, oldName);
        WriteSettings(old, true);
        string before = File.ReadAllText(old);

        var service = new ConfigurationService();

        Assert.AreEqual(NewFile, service.ConfigPath);
        Assert.IsTrue(service.GetCurrent().General.KeepAwakeEnabled);
        service.Update(c => c.General.KeepAwakeEnabled = false);
        Assert.AreEqual(before, File.ReadAllText(old));
    }

    [TestMethod]
    public void SettingsInTheDataFolder_WinOverACopyNextToTheApp()
    {
        WriteSettings(NewFile, true);
        WriteSettings(Path.Combine(_old, ConfigurationService.ConfigFileName), false);
        Assert.IsTrue(new ConfigurationService().GetCurrent().General.KeepAwakeEnabled);
    }

    [TestMethod]
    public void WithoutOldSettings_TheNewFileIsWrittenToTheDataFolder()
    {
        var service = new ConfigurationService();
        service.Update(c => c.General.KeepAwakeEnabled = true);
        Assert.IsTrue(File.Exists(NewFile));
        Assert.IsEmpty(Directory.GetFiles(_old));
    }

    [TestMethod]
    public void Folder_IsProtectedAndOneMadeBySomeoneElseIsMovedAside()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            Assert.Inconclusive("Needs administrator rights.");

        string path = Path.Combine(_dir, DataFolderSetup.FolderName);
        Directory.CreateDirectory(path); // Temp folder rules: the user can change it.
        File.WriteAllText(Path.Combine(path, "planted.txt"), "x");

        Assert.AreEqual(path, DataFolderSetup.Prepare(_dir, out string? note));
        Assert.IsNotNull(note);
        Assert.IsEmpty(Directory.GetFiles(path));
        string aside = Directory.GetDirectories(_dir, DataFolderSetup.FolderName + ".untrusted-*").Single();
        Assert.IsTrue(File.Exists(Path.Combine(aside, "planted.txt")));

        File.WriteAllText(Path.Combine(path, "kept.txt"), "x");
        Assert.AreEqual(path, DataFolderSetup.Prepare(_dir, out note));
        Assert.IsNull(note);
        Assert.IsTrue(File.Exists(Path.Combine(path, "kept.txt")));
    }
}
