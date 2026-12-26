using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

/// <summary>Users coming from versions called PreySense must keep their settings, startup task and updates.</summary>
[TestClass]
public sealed class PreySenseMigrationTests
{
    private const string User = "S-1-5-21-1-2-3-1001";
    private string _dir = "";

    [TestInitialize]
    public void Setup() => _dir = Directory.CreateTempSubdirectory("nitro-migration-").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_dir, recursive: true);

    [TestMethod]
    public void OldSettings_AreCopiedAndTheOriginalStays()
    {
        string oldFile = Path.Combine(_dir, "preysense.json"), newFile = Path.Combine(_dir, "sub", "nitro-controller.json");
        File.WriteAllText(oldFile, "old settings");

        Assert.AreEqual(newFile, LegacyFiles.Adopt(newFile, oldFile));
        Assert.AreEqual("old settings", File.ReadAllText(newFile));
        Assert.IsTrue(File.Exists(oldFile));
    }

    [TestMethod]
    public void NewSettings_AreNeverOverwrittenByOldOnes()
    {
        string oldFile = Path.Combine(_dir, "preysense.json"), newFile = Path.Combine(_dir, "nitro-controller.json");
        File.WriteAllText(oldFile, "old");
        File.WriteAllText(newFile, "new");

        Assert.AreEqual(newFile, LegacyFiles.Adopt(newFile, oldFile));
        Assert.AreEqual("new", File.ReadAllText(newFile));
    }

    [TestMethod]
    [DataRow(true, true, true)]    // Enabled: the new task is created, then the old one goes.
    [DataRow(false, false, true)]  // Turned off by the user: stays off.
    public void OldStartupTask_IsMoved(bool oldEnabled, bool expectNew, bool expectOldRemoved)
    {
        var tasks = new FakeScheduler(ExePath(), oldEnabled);
        tasks.Registration.MigrateLegacyTask();

        Assert.AreEqual(expectNew, tasks.Entries.ContainsKey(StartupTaskService.TaskName));
        Assert.AreEqual(expectOldRemoved, !tasks.Entries.ContainsKey(StartupTaskService.LegacyTaskName));
    }

    [TestMethod]
    public void OldStartupTask_StaysWhenTheNewOneCannotBeCreated()
    {
        var tasks = new FakeScheduler(ExePath(), oldEnabled: true) { RefuseCreate = true };
        tasks.Registration.MigrateLegacyTask();

        Assert.IsTrue(tasks.Entries.ContainsKey(StartupTaskService.LegacyTaskName));
    }

    [TestMethod]
    [DataRow("NitroController.exe", true)]
    [DataRow("PreySense.exe", true)]
    [DataRow("dotnet.exe", false)]
    public void Updater_AcceptsBothExeNames(string name, bool expected) =>
        Assert.AreEqual(expected, UpdateCheckService.IsUpdatableExeName(name));

    private string ExePath()
    {
        string exe = Path.Combine(_dir, "NitroController.exe");
        File.WriteAllText(exe, "");
        return exe;
    }

    private sealed class FakeScheduler
    {
        public Dictionary<string, string> Entries { get; } = new();
        public bool RefuseCreate { get; init; }
        public StartupTaskService.StartupTaskRegistration Registration { get; }

        public FakeScheduler(string exe, bool oldEnabled)
        {
            string xml = StartupTaskService.BuildLogonTaskXml(exe, User);
            Entries[StartupTaskService.LegacyTaskName] = oldEnabled ? xml : xml.Replace("<Enabled>true</Enabled>", "<Enabled>false</Enabled>");
            Registration = new(Run, () => exe, () => User);
        }

        private StartupTaskService.SchtasksResult Run(string arguments)
        {
            string name = arguments.Split("/TN \"")[1].Split('"')[0];
            if (arguments.StartsWith("/Create"))
            {
                if (RefuseCreate) return new(1, "denied");
                Entries[name] = File.ReadAllText(arguments.Split("/XML \"")[1].TrimEnd('"'));
                return new(0, "");
            }
            if (!Entries.TryGetValue(name, out string? xml)) return new(1, "not found");
            if (arguments.StartsWith("/Delete")) Entries.Remove(name);
            return new(0, xml);
        }
    }
}
