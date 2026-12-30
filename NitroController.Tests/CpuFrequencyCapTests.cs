using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class CpuFrequencyCapTests
{
    private readonly string _folder = Directory.CreateTempSubdirectory("nitro-cap").FullName;
    private readonly FakePolicy _windows = new();
    private string Backup => Path.Combine(_folder, "backup.json");
    private CpuFrequencyCap NewCap() => new(_windows, Backup);

    [TestCleanup]
    public void Clean() => Directory.Delete(_folder, recursive: true);

    [TestMethod]
    public void Cap_KeepsLowerLimits_AndGivesTheOldValuesBack()
    {
        var before = new uint[] { 0, 2000, 0, 4800 };
        _windows.Values[_windows.Active] = before;
        var cap = NewCap();
        Assert.IsTrue(cap.Apply(3000));
        CollectionAssert.AreEqual(new uint[] { 3000, 2000, 3000, 3000 }, _windows.Values[_windows.Active]);
        Assert.IsTrue(cap.Apply(2500));
        CollectionAssert.AreEqual(new uint[] { 2500, 2000, 2500, 2500 }, _windows.Values[_windows.Active]);
        Assert.IsTrue(cap.Apply(null));
        CollectionAssert.AreEqual(before, _windows.Values[_windows.Active]);
        Assert.IsFalse(File.Exists(Backup));
    }

    [TestMethod]
    public void AfterACrash_TheNextStartGivesTheOldValuesBack()
    {
        Assert.IsTrue(NewCap().Apply(2000));
        Assert.IsTrue(NewCap().Apply(null), "A new process has only the file.");
        CollectionAssert.AreEqual(new uint[4], _windows.Values[_windows.Active]);
    }

    [TestMethod]
    public void AValueChangedByHand_IsNotOverwrittenOnRestore()
    {
        var cap = NewCap();
        Assert.IsTrue(cap.Apply(3000));
        _windows.Values[_windows.Active] = [3000, 1800, 3000, 3000];
        Assert.IsTrue(cap.Apply(null));
        CollectionAssert.AreEqual(new uint[] { 0, 1800, 0, 0 }, _windows.Values[_windows.Active]);
    }

    [TestMethod]
    public void AnotherPowerPlan_GetsTheCap_AndTheFirstIsCleaned()
    {
        var cap = NewCap();
        Guid first = _windows.Active, second = Guid.NewGuid();
        Assert.IsTrue(cap.Apply(3000));
        _windows.Values[second] = new uint[4];
        _windows.Active = second;
        Assert.IsTrue(cap.Apply(3000));
        CollectionAssert.AreEqual(new uint[4], _windows.Values[first]);
        Assert.AreEqual(3000u, _windows.Values[second][0]);

        // A deleted plan must not block the limit forever.
        _windows.Values.Remove(second);
        _windows.Active = first;
        Assert.IsTrue(cap.Apply(null));
        Assert.IsFalse(File.Exists(Backup));
    }

    [TestMethod]
    public void ARefusedWrite_LeavesNothingBehind()
    {
        _windows.RefuseCap = true;
        Assert.IsFalse(NewCap().Apply(3000));
        CollectionAssert.AreEqual(new uint[4], _windows.Values[_windows.Active]);
        Assert.IsFalse(File.Exists(Backup));
    }

    [TestMethod]
    public void NonsenseValues_MeanNoLimit()
    {
        foreach (int? mhz in new int?[] { null, 0, -5, 100, 90000 }) Assert.IsNull(CpuFrequencyCap.Normalize(mhz));
        Assert.AreEqual(3000, CpuFrequencyCap.Normalize(3000));
    }

    [TestMethod]
    public void HeatWarning_NeedsThirtySecondsWithoutABreak_AndWaitsBeforeRepeating()
    {
        var warning = new HeatWarning();
        int Count(int fromSecond, int toSecond, int temp)
        {
            int count = 0;
            for (int s = fromSecond; s <= toSecond; s++) if (warning.Process(temp, s * 1000L)) count++;
            return count;
        }
        Assert.AreEqual(0, Count(1, 29, 97));
        Assert.AreEqual(0, Count(30, 30, 90), "Cooling down starts the time again.");
        Assert.AreEqual(0, Count(31, 60, 97));
        Assert.AreEqual(1, Count(61, 120, 97));
        Assert.AreEqual(0, Count(121, 660, 97));
        Assert.AreEqual(1, Count(661, 700, 97));

        warning = new HeatWarning();
        Assert.IsFalse(warning.Process(97, 1000));
        Assert.IsFalse(warning.Process(97, 3_600_000), "An hour of sleep is not an hour of heat.");
        Assert.IsFalse(warning.Process(null, 3_601_000));
    }

    [TestMethod]
    public void BatteryCores_ReturnToTheOwnWindowsSetting()
    {
        _windows.Values[_windows.Active] = [3, 5];
        var cores = new BatteryCorePreference(_windows, Backup);
        Assert.IsTrue(cores.Apply(BatteryCorePolicy.PreferEfficiency));
        CollectionAssert.AreEqual(new uint[] { 4, 4 }, _windows.Values[_windows.Active]);
        Assert.IsTrue(cores.Apply(BatteryCorePolicy.OnlyEfficiency));
        CollectionAssert.AreEqual(new uint[] { 3, 3 }, _windows.Values[_windows.Active]);
        Assert.IsTrue(cores.Apply(BatteryCorePolicy.Windows));
        CollectionAssert.AreEqual(new uint[] { 3, 5 }, _windows.Values[_windows.Active]);
        foreach (string? value in new[] { null, "", "nonsense", "7" })
            Assert.AreEqual(BatteryCorePolicy.Windows, BatteryCorePreference.Parse(value));
        Assert.AreEqual(BatteryCorePolicy.OnlyEfficiency, BatteryCorePreference.Parse("OnlyEfficiency"));
    }

    [TestMethod]
    public void GameSummary_LeavesOutSleepAndShortGames()
    {
        var recorder = new GameSummaryRecorder();
        recorder.Begin("Oyun", 0);
        for (int s = 0; s <= 50; s++) recorder.Add(80, 60, 40, 0, s * 1000L);
        Assert.IsNull(recorder.End(DateTime.Now), "Under a minute.");
        Assert.IsNull(recorder.End(DateTime.Now), "Nothing is running.");

        recorder.Begin("Oyun", 0);
        for (int s = 0; s <= 60; s++) recorder.Add(80, null, 40, 0, s * 1000L);
        recorder.Begin("Oyun", 36_000_000); // The watcher reports the same game again after waking up.
        for (int s = 0; s <= 20; s++) recorder.Add(92, null, 60, 0, 36_000_000 + s * 3000L);
        var result = recorder.End(DateTime.Now)!;
        Assert.AreEqual(120, result.Seconds, "Ten hours asleep do not count.");
        Assert.AreEqual((86, 92, 50), (result.CpuAverageC, result.CpuMaximumC, result.CpuAverageWatts));
        Assert.IsNull(result.GpuAverageC);
        Assert.IsNull(result.GpuAverageWatts, "A sleeping GPU is not an average of 0 W.");

        recorder.Begin("Oyun", 0);
        for (int s = 0; s <= 60; s++) recorder.Add(80, 60, 40, 50, s * 1000L);
        recorder.Pause(60_000);
        recorder.Add(99, 99, 99, 99, 61_000);
        recorder.Begin("Oyun", 70_000);
        for (int s = 70; s <= 80; s++) recorder.Add(80, 60, 40, 50, s * 1000L);
        var kept = recorder.End(DateTime.Now)!;
        Assert.AreEqual((70, (int?)80), (kept.Seconds, kept.CpuMaximumC), "Saving the games keeps the run.");

        recorder.Begin("Oyun", 0);
        for (int s = 0; s <= 90; s++) recorder.Add(80, 60, 40, 50, s * 1000L);
        recorder.Pause(90_000);
        recorder.Begin("Oyun", 86_400_000);
        Assert.IsNull(recorder.End(DateTime.Now), "The next day is a new run.");

        string text = NitroController.Frontend.ViewModels.MainViewModel.FormatGameSummary(result with { Seconds = 3900 });
        Assert.HasCount(2, text.Split('\n'));
        StringAssert.Contains(text, "92°C");
    }

    [TestMethod]
    public void Welcome_IsOnlyForNewInstallations()
    {
        Assert.IsTrue(NitroController.Frontend.Views.WelcomeWindow.IsNeeded(new()));
        Assert.IsFalse(NitroController.Frontend.Views.WelcomeWindow.IsNeeded(new() { WelcomeShown = true }));
        Assert.IsFalse(NitroController.Frontend.Views.WelcomeWindow.IsNeeded(new() { LastVerifiedHardwareFingerprint = "an update" }));
    }

    internal sealed class FakePolicy : IPowerPlanValues
    {
        public Guid Active { get; set; } = Guid.NewGuid();
        public Dictionary<Guid, uint[]> Values { get; } = [];
        public bool RefuseCap { get; set; }
        public FakePolicy() => Values[Active] = new uint[4];
        public Guid? ActiveScheme() => Active;
        public uint[]? Read(Guid scheme) => Values.TryGetValue(scheme, out var value) ? value : null;
        public bool Write(Guid scheme, uint[] limits)
        {
            if (RefuseCap && limits.Any(v => v != 0)) { Values[scheme] = [limits[0], 0, limits[2], limits[3]]; return false; }
            Values[scheme] = limits;
            return true;
        }
    }
}
