using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Battery;
using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class HistoryAndComparisonTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Init()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "NitroControllerHistoryTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [TestMethod]
    public void GameSessionHistoryStore_PersistsOrdersUpdatesNotesAndRemoves()
    {
        string path = Path.Combine(_tempDir, "game-sessions.json");
        var store = new GameSessionHistoryStore(path);

        var older = store.Add(new GameSummaryResult("Cyberpunk 2077", new DateTime(2026, 5, 1, 20, 0, 0), 3600, 86, 94, 79, 84, 52, 115), "Before repaste");
        var newer = store.Add(new GameSummaryResult("Cyberpunk 2077", new DateTime(2026, 5, 10, 21, 0, 0), 3720, 76, 84, 71, 76, 55, 118), "After repaste");

        // Reload from disk to verify atomic persistence and newest-first ordering
        var reloaded = new GameSessionHistoryStore(path);
        var all = reloaded.GetAll();
        Assert.HasCount(2, all);
        Assert.AreEqual(newer.Id, all[0].Id);
        Assert.AreEqual(older.Id, all[1].Id);
        Assert.AreEqual("After repaste", all[0].Note);

        // Update note
        Assert.IsTrue(reloaded.UpdateNote(newer.Id, "PTM7950 + fan clean"));
        Assert.AreEqual("PTM7950 + fan clean", new GameSessionHistoryStore(path).GetAll()[0].Note);

        // Remove one entry
        Assert.IsTrue(reloaded.Remove(older.Id));
        Assert.HasCount(1, new GameSessionHistoryStore(path).GetAll());

        // Clear all
        reloaded.Clear();
        Assert.IsEmpty(new GameSessionHistoryStore(path).GetAll());
    }

    [TestMethod]
    public void ThermalComparisonResult_ComputesNegativeDeltaWhenCooler()
    {
        var before = GameSessionRecord.FromSummary(
            new GameSummaryResult("RDR2", new DateTime(2026, 4, 1, 18, 0, 0), 1800, 88, 95, 81, 86, 45, 110),
            "Before");
        var after = GameSessionRecord.FromSummary(
            new GameSummaryResult("RDR2", new DateTime(2026, 4, 2, 18, 0, 0), 2100, 79, 85, 74, 79, 48, null),
            "After");

        var cmp = ThermalComparisonResult.Compare(before, after);

        Assert.AreEqual(-9, cmp.CpuAverageDeltaC);
        Assert.AreEqual(-10, cmp.CpuMaximumDeltaC);
        Assert.AreEqual(-7, cmp.GpuAverageDeltaC);
        Assert.AreEqual(-7, cmp.GpuMaximumDeltaC);
        Assert.AreEqual(3, cmp.CpuWattsDelta);
        Assert.IsNull(cmp.GpuWattsDelta);
        Assert.AreEqual(300, cmp.DurationDeltaSeconds);
    }

    [TestMethod]
    public void GameSessionHistoryStore_ExportsProperlyEscapedCsv()
    {
        string path = Path.Combine(_tempDir, "game-sessions.json");
        string csvPath = Path.Combine(_tempDir, "export.csv");
        var store = new GameSessionHistoryStore(path);
        store.Add(new GameSummaryResult("Game, \"Special\"", new DateTime(2026, 6, 1, 12, 30, 0), 900, 75, 82, 68, 72, 40, 95), "Note, with \"quotes\"");

        store.ExportCsv(csvPath);

        string[] lines = File.ReadAllLines(csvPath);
        Assert.HasCount(2, lines);
        Assert.StartsWith("EndedAt,Game,DurationSeconds", lines[0]);
        Assert.Contains("\"Game, \"\"Special\"\"\"", lines[1]);
        Assert.Contains("\"Note, with \"\"quotes\"\"\"", lines[1]);
    }

    [TestMethod]
    public void BatteryHealthHistoryStore_DeduplicatesSameDayAndTracksTrend()
    {
        string path = Path.Combine(_tempDir, "battery-health-history.json");
        var store = new BatteryHealthHistoryStore(path);

        // Unavailable snapshot is ignored
        Assert.IsFalse(store.Record(BatteryHealthSnapshot.Unavailable, new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc)));

        var day1 = BatteryHealthReader.Compute(57_500, 55_200, 12);
        var day1Same = BatteryHealthReader.Compute(57_500, 55_200, 12);
        var day1Changed = BatteryHealthReader.Compute(57_500, 54_625, 13);
        var day30 = BatteryHealthReader.Compute(57_500, 52_900, 35);

        Assert.IsTrue(store.Record(day1, new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc)));
        // Identical reading on same UTC day is skipped
        Assert.IsFalse(store.Record(day1Same, new DateTime(2026, 1, 1, 15, 0, 0, DateTimeKind.Utc)));
        // Changed capacity/cycles on same UTC day updates today's entry in place
        Assert.IsTrue(store.Record(day1Changed, new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc)));
        Assert.HasCount(1, store.GetAll());
        Assert.AreEqual(13u, store.GetAll()[0].CycleCount);

        // New day adds a second point
        Assert.IsTrue(store.Record(day30, new DateTime(2026, 1, 31, 10, 0, 0, DateTimeKind.Utc)));

        var reloaded = new BatteryHealthHistoryStore(path);
        var records = reloaded.GetAll();
        Assert.HasCount(2, records);

        var trend = BatteryHealthTrend.Compute(records);
        Assert.AreEqual(2, trend.SampleCount);
        Assert.AreEqual(95.0, trend.First!.HealthPercent);
        Assert.AreEqual(92.0, trend.Latest!.HealthPercent);
        Assert.AreEqual(-3.0, trend.HealthChangePercent);
        Assert.AreEqual(3.0, trend.WearChangePercent);
        Assert.AreEqual(22L, trend.CycleDelta);
        Assert.AreEqual(30, trend.SpanDays);

        string csvPath = Path.Combine(_tempDir, "battery.csv");
        reloaded.ExportCsv(csvPath);
        string[] lines = File.ReadAllLines(csvPath);
        Assert.HasCount(3, lines);
        Assert.StartsWith("RecordedAtUtc,HealthPercent,WearPercent", lines[0]);
    }
}
