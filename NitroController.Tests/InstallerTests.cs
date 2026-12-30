using System;
using System.IO;
using Microsoft.Win32;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class InstallerTests
{
    [TestMethod]
    public void ListedVersion_FollowsUpdatesOfTheInstalledCopyOnly()
    {
        string path = @"Software\Nitro-Controller-Test-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.IsFalse(InstalledVersionEntry.Update(Registry.CurrentUser, path, @"C:\App\NitroController.exe", "3.8.0"), "Not installed.");
            using var entry = Registry.CurrentUser.CreateSubKey(path);
            entry.SetValue("DisplayVersion", "3.7.3");
            Assert.IsFalse(InstalledVersionEntry.Update(Registry.CurrentUser, path, @"C:\App\NitroController.exe", "3.8.0"), "No folder known.");
            entry.SetValue("InstallLocation", @"C:\App\");
            Assert.IsFalse(InstalledVersionEntry.Update(Registry.CurrentUser, path, @"D:\Portable\NitroController.exe", "3.8.0"), "A portable copy.");
            Assert.AreEqual("3.7.3", entry.GetValue("DisplayVersion"));
            Assert.IsTrue(InstalledVersionEntry.Update(Registry.CurrentUser, path, @"c:\app\NitroController.exe", "3.8.0"));
            Assert.AreEqual("3.8.0", entry.GetValue("DisplayVersion"));
            Assert.IsFalse(InstalledVersionEntry.Update(Registry.CurrentUser, path, @"C:\App\NitroController.exe", "3.8.0"), "Already right.");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [TestMethod]
    public void ListedVersion_UsesTheKeyThatSetupWrites()
    {
        string script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "installer", "NitroController.iss"));
        string id = InstalledVersionEntry.KeyPath[(InstalledVersionEntry.KeyPath.LastIndexOf('\\') + 1)..^"_is1".Length];
        StringAssert.Contains(script, "#define MyAppGuid \"" + id.Trim('{', '}') + "\"");
        StringAssert.Contains(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "packaging", "winget", "new-manifest.ps1")),
            $"ProductCode: '{id}_is1'");
    }
}
