using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class AcerServiceDebloaterSafetyTests
{
    [TestMethod]
    [DataRow(@"C:\Users\Acer\AppData\Local\Discord\app-1.0\Discord.exe", "Discord Inc.")]
    [DataRow(@"C:\Users\acer nitro\AppData\Local\Programs\Code\Code.exe", "Microsoft Corporation")]
    [DataRow(@"D:\SteamLibrary\steamapps\common\Predator Hunting Grounds\Game.exe", "IllFonic")]
    [DataRow(@"D:\SteamLibrary\steamapps\common\Predator\Game.exe", "")]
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
    [DataRow(@"C:\acer-nitro-power-limit-unlock\unlock.exe", "", null)]
    [DataRow(@"C:\Program Files\acer-nitro-power-limit-unlock\unlock.exe", "", null)]
    [DataRow(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", @"-File ""C:\Tools\Acer\unlock.ps1""", @"C:\Tools\Acer")]
    [DataRow("python.exe", @"D:\Predator\QuickAccess.py", @"D:\Predator")]
    [DataRow(@"C:\Users\Acer\AppData\Roaming\Zoom\Zoom.exe", @"--folder ""C:\Users\Acer""", @"C:\Users\Acer")]
    [DataRow(@"D:\SteamLibrary\steamapps\common\Predator\Game.exe", "", null)]
    public void TheUsersOwnTasks_AreNotTreatedAsAcerTasks(string program, string arguments, string? folder) =>
        Assert.IsFalse(AcerServiceDebloater.IsAcerTask(@"\Acer Predator CareCenter QuickAccess", [new(program, arguments, folder)], _ => "Microsoft Corporation"));

    [TestMethod]
    [DataRow(@"""C:\Program Files\Acer\Care Center\LiveUpdate.exe""", "", null, null)]
    [DataRow(@"%ProgramFiles%\Acer\agent.exe", "", null, null)]
    [DataRow("agent.exe", "", @"C:\Program Files (x86)\Acer\", null)]
    [DataRow(@"C:\Windows\System32\cmd.exe", @"/c start """" ""C:\Program Files\Acer\agent.exe""", null, "Microsoft Corporation")]
    [DataRow(@"C:\OEM\Tools\update.exe", "", null, "Acer Incorporated")]
    [DataRow(@"C:\Program Files\WindowsApps\AcerIncorporated.NitroSenseV31_1.0\NitroSense.exe", "", null, null)]
    public void AcersOwnTasks_AreStillRecognized(string program, string arguments, string? folder, string? company) =>
        Assert.IsTrue(AcerServiceDebloater.IsAcerTask(@"\Software Update", [new(program, arguments, folder)], _ => company));

    [TestMethod]
    public void PowerLimitUnlockTasks_AreLeftAlone()
    {
        // As the acer-nitro-power-limit-unlock scripts register them; 3.7.1 turned the first one off at every start.
        const string powerShell = @"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe";
        foreach (var (task, folder, script) in new[]
        {
            (@"\AcerNitro_ACTP_180W_Fix", "actpfix", "actpfix_pawnio.ps1"),
            (@"\ACTPFix (PawnIO)", "actpfix", "actpfix_pawnio.ps1"),
            (@"\ProjectHookFix (PawnIO)", "projecthookfix", "projecthookfix_pawnio.ps1"),
            (@"\SmbusIinFix_Watchdog", "SmbusIinFix", "smbus_iin_daemon.ps1")
        })
        {
            string dir = @"C:\ProgramData\" + folder;
            string arguments = $@"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{dir}\{script}"" -DelaySeconds 15";
            Assert.IsFalse(AcerServiceDebloater.IsAcerTask(task, [new(powerShell, arguments, dir)], _ => "Microsoft Corporation"), task);
        }
    }

    [TestMethod]
    [DataRow(false, false, true, false)] // NitroSense uninstalled: "enabled" used to turn itself off again here.
    [DataRow(true, false, true, true)]
    [DataRow(false, true, true, true)]
    [DataRow(true, true, false, false)]
    public void ShownState_KeepsTheChoice_WhenNoAcerServiceIsInstalled(bool wants, bool installed, bool allDisabled, bool shown) =>
        Assert.AreEqual(shown, AcerServiceDebloater.IsShownAsDisabled(wants, installed, allDisabled));

    [TestMethod]
    public void Switch_ShowsWhatTheServicesReallyAre()
    {
        using var vm = new NitroController.Frontend.ViewModels.MainViewModel(new MockHardwareService());

        vm.ShowAcerServicesResult(disable: true, ok: false, disabled: false);
        Assert.IsFalse(vm.IsAcerServicesDebloated);
        Assert.AreEqual(NitroController.Frontend.ViewModels.MainViewModel.AcerServicesNotAllStopped, vm.DiagnosticMessage);

        vm.ShowAcerServicesResult(disable: true, ok: true, disabled: true);
        Assert.IsTrue(vm.IsAcerServicesDebloated);
        Assert.AreEqual("Acer Services Debloated", vm.DiagnosticMessage);

        vm.ShowAcerServicesResult(disable: false, ok: false, disabled: true);
        Assert.IsTrue(vm.IsAcerServicesDebloated);
        Assert.AreEqual(NitroController.Frontend.ViewModels.MainViewModel.AcerServicesNotAllRestored, vm.DiagnosticMessage);
    }

    [TestMethod]
    public void SavingTheSession_DoesNotReplaceTheChoice()
    {
        var config = NitroController.Core.Configuration.ConfigurationService.Instance;
        bool before = config.GetCurrent().General.AcerServicesDebloated;
        config.Update(c => c.General.AcerServicesDebloated = false);
        try
        {
            using var vm = new NitroController.Frontend.ViewModels.MainViewModel(new MockHardwareService());
            vm.IsAcerServicesDebloated = true; // What the live check may put on screen.
            vm.PersistSessionSettings();
            Assert.IsFalse(config.GetCurrent().General.AcerServicesDebloated);
        }
        finally { config.Update(c => c.General.AcerServicesDebloated = before); }
    }

    [TestMethod]
    public void TaskWithoutAProgram_IsAcersOnlyInAcersFolder()
    {
        Assert.IsTrue(AcerServiceDebloater.IsAcerTask(@"\Acer\Launch", [], _ => null));
        Assert.IsFalse(AcerServiceDebloater.IsAcerTask(@"\Tracer\Launch", [], _ => null));
        Assert.IsFalse(AcerServiceDebloater.IsAcerTask(@"\Acer 180w fix", [], _ => null));
    }

    [TestMethod]
    public void TasksOfOtherVendors_AreGivenBackOnce_AndStayRecordedWhenThatFails()
    {
        var recorded = new List<string> { @"\Acer\Update", @"\MyUnlock", @"\Locked" };
        var givenBack = new List<string>();
        Action? Find(string path) => path switch
        {
            @"\Acer\Update" => null,
            @"\Locked" => () => throw new UnauthorizedAccessException(),
            _ => () => givenBack.Add(path)
        };

        Assert.IsTrue(AcerServiceDebloater.TakeOutOtherVendorsTasks(recorded, Find));
        Assert.IsFalse(AcerServiceDebloater.TakeOutOtherVendorsTasks(recorded, Find));

        CollectionAssert.AreEqual(new[] { @"\MyUnlock" }, givenBack);
        CollectionAssert.AreEqual(new[] { @"\Acer\Update", @"\Locked" }, recorded);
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
