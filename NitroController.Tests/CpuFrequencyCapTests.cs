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
        var before = new CpuFrequencyLimits(0, 2000, 0, 4800);
        _windows.Values[_windows.Active] = before;
        var cap = NewCap();
        Assert.IsTrue(cap.Apply(3000));
        Assert.AreEqual(new CpuFrequencyLimits(3000, 2000, 3000, 3000), _windows.Values[_windows.Active]);
        Assert.IsTrue(cap.Apply(2500));
        Assert.AreEqual(new CpuFrequencyLimits(2500, 2000, 2500, 2500), _windows.Values[_windows.Active]);
        Assert.IsTrue(cap.Apply(null));
        Assert.AreEqual(before, _windows.Values[_windows.Active]);
        Assert.IsFalse(File.Exists(Backup));
    }

    [TestMethod]
    public void AfterACrash_TheNextStartGivesTheOldValuesBack()
    {
        Assert.IsTrue(NewCap().Apply(2000));
        Assert.IsTrue(NewCap().Apply(null), "A new process has only the file.");
        Assert.AreEqual(default, _windows.Values[_windows.Active]);
    }

    [TestMethod]
    public void AValueChangedByHand_IsNotOverwrittenOnRestore()
    {
        var cap = NewCap();
        Assert.IsTrue(cap.Apply(3000));
        _windows.Values[_windows.Active] = _windows.Values[_windows.Active] with { Dc = 1800 };
        Assert.IsTrue(cap.Apply(null));
        Assert.AreEqual(new CpuFrequencyLimits(0, 1800, 0, 0), _windows.Values[_windows.Active]);
    }

    [TestMethod]
    public void AnotherPowerPlan_GetsTheCap_AndTheFirstIsCleaned()
    {
        var cap = NewCap();
        Guid first = _windows.Active, second = Guid.NewGuid();
        Assert.IsTrue(cap.Apply(3000));
        _windows.Values[second] = default;
        _windows.Active = second;
        Assert.IsTrue(cap.Apply(3000));
        Assert.AreEqual(default, _windows.Values[first]);
        Assert.AreEqual(3000u, _windows.Values[second].Ac);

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
        Assert.AreEqual(default, _windows.Values[_windows.Active]);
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

    private sealed class FakePolicy : ICpuFrequencyPolicy
    {
        public Guid Active { get; set; } = Guid.NewGuid();
        public Dictionary<Guid, CpuFrequencyLimits> Values { get; } = [];
        public bool RefuseCap { get; set; }
        public FakePolicy() => Values[Active] = default;
        public Guid? ActiveScheme() => Active;
        public CpuFrequencyLimits? Read(Guid scheme) => Values.TryGetValue(scheme, out var value) ? value : null;
        public bool Write(Guid scheme, CpuFrequencyLimits limits)
        {
            if (RefuseCap && limits != default) { Values[scheme] = limits with { Dc = 0 }; return false; }
            Values[scheme] = limits;
            return true;
        }
    }
}
