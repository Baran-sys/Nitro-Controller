using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class AcerServiceDebloaterSafetyTests
{
    [TestMethod]
    [DataRow(@"C:\Users\Acer\AppData\Local\Discord\app-1.0\Discord.exe", "Discord Inc.")]
    [DataRow(@"C:\Users\acer nitro\AppData\Local\Programs\Code\Code.exe", "Microsoft Corporation")]
    [DataRow(@"D:\SteamLibrary\steamapps\common\Predator Hunting Grounds\Game.exe", "IllFonic")]
    [DataRow(@"C:\Tools\ray.exe", "Tracer Software")]
    public void OtherVendorsPrograms_AreNotTreatedAsAcerSoftware(string path, string company) =>
        Assert.IsFalse(AcerServiceDebloater.IsAcerOwnedBinary(path, company));

    [TestMethod]
    [DataRow(@"C:\Program Files\Acer\Care Center\LiveUpdate.exe", null)]
    [DataRow(@"C:\Users\Acer\AppData\Local\Acer\tool.exe", null)]
    [DataRow(@"C:\Program Files (x86)\PredatorSense\PSLauncher.exe", null)]
    [DataRow(@"C:\Windows\System32\DriverStore\FileRepository\predatorservice.inf_amd64_1\a.exe", null)]
    [DataRow(@"C:\Program Files\Other\x.exe", "Acer Incorporated")]
    public void AcerPrograms_AreStillRecognized(string path, string? company) =>
        Assert.IsTrue(AcerServiceDebloater.IsAcerOwnedBinary(path, company));

    [TestMethod]
    public void ScheduledTasks_AreNotMatchedByTheWindowsAccountName()
    {
        Assert.IsFalse(AcerServiceDebloater.IsAcerTaskIdentity(
            @"Zoom Update \Zoom Update C:\Users\Acer\AppData\Roaming\Zoom\Zoom.exe --folder ""C:\Users\Acer"" C:\Users\Acer"));
        Assert.IsFalse(AcerServiceDebloater.IsAcerTaskIdentity(
            @"Nitro-Controller \Nitro-Controller C:\Users\Acer\Desktop\NitroController.exe"));
        Assert.IsTrue(AcerServiceDebloater.IsAcerTaskIdentity(@"ACCAgent \ACCAgent C:\Program Files\Acer\agent.exe"));
        Assert.IsTrue(AcerServiceDebloater.IsAcerTaskIdentity(@"Software Update Application \AcerCMUpdateTask x.exe"));
    }

    [TestMethod]
    public void Backup_IsOnDiskBeforeAnythingIsDisabled_AndKeepsTheFirstRecordedState()
    {
        string dir = Path.Combine(Path.GetTempPath(), "NitroDebloat-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "backup.json");
        try
        {
            var backup = new AcerServicesBackupSnapshot();
            Assert.IsTrue(AcerServiceDebloater.TryBackUpServices(backup, ["AASSvc", "PSSvc"], Entry(2), path));
            Assert.HasCount(2, AcerServiceDebloater.LoadBackupSnapshot(path)!.Services);

            Assert.IsTrue(AcerServiceDebloater.TryBackUpServices(backup, ["AASSvc", "NSSvc"], Entry(3), path));
            var saved = AcerServiceDebloater.LoadBackupSnapshot(path)!.Services;
            Assert.HasCount(3, saved);
            Assert.AreEqual(2, saved.Single(s => s.ServiceName == "AASSvc").OriginalStartDword);

            // A folder in place of the file: the backup cannot be written, so the caller must not go on.
            string blocked = Path.Combine(dir, "blocked");
            Directory.CreateDirectory(blocked);
            Assert.IsFalse(AcerServiceDebloater.TryBackUpServices(new(), ["AASSvc"], Entry(2), blocked));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static Func<string, ServiceBackupEntry?> Entry(int start) =>
        name => new ServiceBackupEntry { ServiceName = name, OriginalStartDword = start };
}
