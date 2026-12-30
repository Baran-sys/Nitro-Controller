using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class ExternalTuningLockTests
{
    [TestInitialize]
    public void Start()
    {
        ExternalTuningLock.ResetForTests();
        ExternalTuningLock.OverrideReader = _ => false;
    }

    [TestCleanup]
    public void Clean()
    {
        ExternalMonitorDetector.ProcessNameProvider = null;
        ExternalTuningLock.ResetForTests();
    }

    private static void Run(params string[] names)
    {
        ExternalMonitorDetector.ProcessNameProvider = () => names;
        ExternalTuningLock.Enabled = true;
    }

    [TestMethod]
    public void EachTool_LocksOnlyItsOwnArea()
    {
        Run("explorer", "msiafterburner", "RTSS");
        Assert.IsTrue(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.GpuClocks));
        Assert.IsFalse(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.CpuLimits));

        Run("ThrottleStop");
        Assert.IsFalse(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.GpuClocks));
        Assert.IsTrue(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.CpuLimits));

        Run("RTSS", "RTSSHooksLoader64");
        Assert.IsFalse(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.GpuClocks), "The overlay alone sets no clocks.");
    }

    [TestMethod]
    public void ScheduledAfterburner_LocksGpuClocksWhileItIsClosed()
    {
        const string starts = @"<Task><Actions><Exec><Command>C:\Program Files (x86)\MSI Afterburner\msiafterburner.exe</Command><Arguments>/s</Arguments></Exec></Actions></Task>";
        const string mentions = "<Task><RegistrationInfo><Description>After MSIAfterburner.exe</Description></RegistrationInfo><Actions><Exec><Command>notepad.exe</Command></Exec></Actions></Task>";
        Run("explorer");
        ScheduledAfterburner.TaskXmlProvider = () => [mentions];
        Assert.IsFalse(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.GpuClocks));

        ScheduledAfterburner.TaskXmlProvider = () => [mentions, starts];
        Assert.IsTrue(ExternalTuningLock.SkipWrite(ExternalTuningArea.GpuClocks));
        Assert.IsFalse(ExternalTuningLock.IsManagedElsewhere(ExternalTuningArea.CpuLimits));
        ExternalTuningLock.OverrideReader = _ => true;
        Assert.IsFalse(ExternalTuningLock.SkipWrite(ExternalTuningArea.GpuClocks), "The user can still manage the clocks here.");

        var note = new ExternalToolNoteViewModel(ExternalTuningArea.GpuClocks);
        note.Show(ExternalToolNoteState.Managed, "x", running: false);
        Assert.IsTrue(note.IsVisible);
        Assert.IsFalse(note.CanOpen, "Nothing to open when the program is not found.");
        note.Show(ExternalToolNoteState.Managed, "x", running: false, canStart: true);
        Assert.IsTrue(note.CanOpen, "A closed but installed program can be started from here.");
    }

    [TestMethod]
    public void ClosedAfterburner_IsFoundWhereItsTaskStartsIt()
    {
        string folder = Path.Combine(Path.GetTempPath(), "Nitro & Test " + Guid.NewGuid().ToString("N"));
        string exe = Path.Combine(folder, "MSIAfterburner.exe");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(exe, "");
            string xml = $"<Task><Actions><Exec><Command>\"{exe.Replace("&", "&amp;")}\"</Command><Arguments>/s</Arguments></Exec></Actions></Task>";
            Assert.AreEqual(exe, ScheduledAfterburner.ProgramPath(xml), ignoreCase: true);
            Run("explorer");
            ScheduledAfterburner.TaskXmlProvider = () => [xml];
            Assert.AreEqual(exe, ExternalTuningLock.FindClosedProgram(ExternalTuningArea.GpuClocks), ignoreCase: true);
            Assert.IsNull(ExternalTuningLock.FindClosedProgram(ExternalTuningArea.CpuLimits));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [TestMethod]
    public void NothingIsLocked_WithoutRealHardware()
    {
        Run("MSIAfterburner", "ThrottleStop");
        ExternalTuningLock.Enabled = false;
        Assert.IsFalse(ExternalTuningLock.SkipWrite(ExternalTuningArea.GpuClocks));
        Assert.IsFalse(ExternalTuningLock.SkipWrite(ExternalTuningArea.CpuLimits));
    }

    [TestMethod]
    public void UserChoice_ReleasesOnlyThatArea()
    {
        Run("MSIAfterburner", "ThrottleStop");
        ExternalTuningLock.OverrideReader = area => area == ExternalTuningArea.GpuClocks;
        Assert.IsFalse(ExternalTuningLock.SkipWrite(ExternalTuningArea.GpuClocks));
        Assert.IsTrue(ExternalTuningLock.SkipWrite(ExternalTuningArea.CpuLimits));
    }

    [TestMethod]
    public void SkippedWrite_IsRememberedUntilOneGoesThrough()
    {
        Run("ThrottleStop");
        Assert.IsTrue(ExternalTuningLock.SkipWrite(ExternalTuningArea.CpuLimits));
        Run("explorer");
        Assert.IsTrue(ExternalTuningLock.HasSkippedWrite(ExternalTuningArea.CpuLimits), "Closing the tool applies nothing by itself.");
        Assert.IsFalse(ExternalTuningLock.SkipWrite(ExternalTuningArea.CpuLimits));
        Assert.IsFalse(ExternalTuningLock.HasSkippedWrite(ExternalTuningArea.CpuLimits));
    }

    [TestMethod]
    public void CpuLimitsAndTurbo_AreNotWrittenWhileThrottleStopRuns()
    {
        Run("ThrottleStop");
        Assert.IsTrue(PowerLimitController.SetCpuPowerLimits(45, 90));
        Assert.AreEqual(CpuPowerLimitController.ManagedByThrottleStopStatus, PowerLimitController.LastCpuPowerLimitStatus);
        Assert.IsTrue(PowerLimitController.SetCpuBoost(0));

        // The backend refuses every access, so reaching it would fail the transaction.
        var backend = new RefusingBackend();
        var result = new CpuPowerLimitController(backend).ExecuteCombinedTransaction(0xFED10000, 45, 90, true, 28);
        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.MsrUpdated || result.MmioUpdated);
        Assert.AreEqual(0, backend.Calls);
    }

    [TestMethod]
    public void Note_TellsWhoManagesTheSettings()
    {
        Assert.AreEqual(ExternalToolNoteState.None, ExternalToolNoteViewModel.Resolve(false, false, false));
        Assert.AreEqual(ExternalToolNoteState.Managed, ExternalToolNoteViewModel.Resolve(true, false, true));
        Assert.AreEqual(ExternalToolNoteState.ManagedHere, ExternalToolNoteViewModel.Resolve(true, true, false));
        Assert.AreEqual(ExternalToolNoteState.NotAppliedYet, ExternalToolNoteViewModel.Resolve(true, true, true));
        Assert.AreEqual(ExternalToolNoteState.NotAppliedYet, ExternalToolNoteViewModel.Resolve(false, false, true));

        var note = new ExternalToolNoteViewModel(ExternalTuningArea.GpuClocks);
        note.Show(ExternalToolNoteState.Managed, "x");
        Assert.IsTrue(note.IsVisible && note.CanOpen && note.HasValues);
        StringAssert.Contains(note.Text, "MSI Afterburner");
        note.Show(ExternalToolNoteState.None, "");
        Assert.IsFalse(note.IsVisible);
    }

    private sealed class RefusingBackend : ICpuDriverBackend
    {
        public int Calls { get; private set; }
        public bool IsInitialized => true;
        public string Name => "refusing";
        public bool ReadMsr(uint msr, out ulong value) { value = 0; return Refuse(); }
        public bool WriteMsr(uint msr, ulong value) => Refuse();
        public bool ReadPhysicalDword(ulong physicalAddress, out uint value) { value = 0; return Refuse(); }
        public bool WritePhysicalDword(ulong physicalAddress, uint value) => Refuse();
        public bool TryReadMchbar(out ulong address) { address = 0; return Refuse(); }
        public void Dispose() { }
        private bool Refuse() { Calls++; return false; }
    }
}
