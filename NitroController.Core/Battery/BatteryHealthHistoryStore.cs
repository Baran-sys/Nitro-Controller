using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NitroController.Core.Configuration;
using NitroController.Core.Services;

namespace NitroController.Battery;

/// <summary>A single persisted battery health measurement.</summary>
public sealed record BatteryHealthRecord(
    DateTime RecordedAtUtc,
    uint DesignedCapacityMwh,
    uint FullChargedCapacityMwh,
    uint CycleCount,
    double HealthPercent,
    double WearPercent);

/// <summary>Summary statistics over a chronological list of battery health records.</summary>
public sealed record BatteryHealthTrend(
    int SampleCount,
    BatteryHealthRecord? First,
    BatteryHealthRecord? Latest,
    double? HealthChangePercent,
    double? WearChangePercent,
    long? CycleDelta,
    int SpanDays)
{
    public static BatteryHealthTrend Compute(IReadOnlyList<BatteryHealthRecord> records)
    {
        if (records is null || records.Count == 0)
            return new BatteryHealthTrend(0, null, null, null, null, null, 0);

        var first = records[0];
        var latest = records[^1];
        double healthChange = Math.Round(latest.HealthPercent - first.HealthPercent, 1);
        double wearChange = Math.Round(latest.WearPercent - first.WearPercent, 1);
        long? cycleDelta = first.CycleCount > 0 && latest.CycleCount >= first.CycleCount
            ? (long)latest.CycleCount - first.CycleCount
            : null;
        int spanDays = Math.Max(0, (int)Math.Round((latest.RecordedAtUtc - first.RecordedAtUtc).TotalDays));
        return new BatteryHealthTrend(records.Count, first, latest, healthChange, wearChange, cycleDelta, spanDays);
    }
}

/// <summary>Thread-safe persistent store for daily battery health / wear-level history and CSV export.</summary>
public sealed class BatteryHealthHistoryStore
{
    public const string FileName = "battery-health-history.json";
    public const int MaxEntries = 2000;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<BatteryHealthHistoryStore> _instance = new(
        () => new BatteryHealthHistoryStore(),
        System.Threading.LazyThreadSafetyMode.PublicationOnly);

    public static BatteryHealthHistoryStore Instance => _instance.Value;

    private readonly object _gate = new();
    private readonly string _filePath;
    private List<BatteryHealthRecord> _records;

    public string FilePath => _filePath;

    public BatteryHealthHistoryStore(string? customPath = null)
    {
        _filePath = ResolvePath(customPath);
        _records = LoadFromDisk();
    }

    private static string ResolvePath(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath)) return customPath;
        string folder = DataFolder.Current ?? AppContext.BaseDirectory;
        return Path.Combine(folder, FileName);
    }

    public IReadOnlyList<BatteryHealthRecord> GetAll()
    {
        lock (_gate)
        {
            return _records.ToArray();
        }
    }

    /// <summary>
    /// Records a valid battery health snapshot. By default keeps at most one entry per UTC day
    /// (updating today's entry if capacity or cycle count changed) so the chart stays clean over months.
    /// </summary>
    public bool Record(BatteryHealthSnapshot snapshot, DateTime? utcNow = null, bool force = false)
    {
        if (!snapshot.HasBattery || !snapshot.HealthPercent.HasValue || !snapshot.WearPercent.HasValue)
            return false;

        DateTime now = (utcNow ?? DateTime.UtcNow).ToUniversalTime();
        var entry = new BatteryHealthRecord(
            RecordedAtUtc: now,
            DesignedCapacityMwh: snapshot.DesignedCapacityMwh,
            FullChargedCapacityMwh: snapshot.FullChargedCapacityMwh,
            CycleCount: snapshot.CycleCount,
            HealthPercent: snapshot.HealthPercent.Value,
            WearPercent: snapshot.WearPercent.Value);

        lock (_gate)
        {
            int sameDayIdx = _records.FindLastIndex(r => r.RecordedAtUtc.Date == now.Date);
            if (sameDayIdx >= 0 && !force)
            {
                var existing = _records[sameDayIdx];
                bool unchanged = existing.DesignedCapacityMwh == entry.DesignedCapacityMwh
                    && existing.FullChargedCapacityMwh == entry.FullChargedCapacityMwh
                    && existing.CycleCount == entry.CycleCount;
                if (unchanged) return false;
                _records[sameDayIdx] = entry;
            }
            else
            {
                _records.Add(entry);
            }

            _records = _records
                .OrderBy(r => r.RecordedAtUtc)
                .TakeLast(MaxEntries)
                .ToList();
            PersistLocked();
            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_records.Count == 0) return;
            _records.Clear();
            PersistLocked();
        }
    }

    public void ExportCsv(string outputPath, IEnumerable<BatteryHealthRecord>? records = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string csv = FormatCsv(records ?? GetAll());
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(outputPath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static string FormatCsv(IEnumerable<BatteryHealthRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var sb = new StringBuilder();
        sb.AppendLine("RecordedAtUtc,HealthPercent,WearPercent,FullChargedCapacityMwh,DesignedCapacityMwh,CycleCount");
        foreach (var r in records)
        {
            sb.Append(r.RecordedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(r.HealthPercent.ToString("0.0", CultureInfo.InvariantCulture)).Append(',')
              .Append(r.WearPercent.ToString("0.0", CultureInfo.InvariantCulture)).Append(',')
              .Append(r.FullChargedCapacityMwh.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.DesignedCapacityMwh.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.CycleCount.ToString(CultureInfo.InvariantCulture))
              .AppendLine();
        }
        return sb.ToString();
    }

    private List<BatteryHealthRecord> LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_filePath)) return new();
            string json = AtomicJsonDocumentStore.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<BatteryHealthRecord>>(json, SerializerOptions);
            if (loaded is null) return new();
            return loaded
                .Where(r => r is not null && r.DesignedCapacityMwh > 0 && r.FullChargedCapacityMwh > 0)
                .OrderBy(r => r.RecordedAtUtc)
                .TakeLast(MaxEntries)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[BatteryHealthHistory] Failed to load '{_filePath}': {ex.Message}");
            return new();
        }
    }

    private void PersistLocked()
    {
        string json = JsonSerializer.Serialize(_records, SerializerOptions);
        AtomicJsonDocumentStore.WriteAtomic(_filePath, json, "battery-health-history");
    }
}
