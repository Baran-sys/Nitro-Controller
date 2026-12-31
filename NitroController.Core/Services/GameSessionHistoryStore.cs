using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NitroController.Core.Configuration;

namespace NitroController.Core.Services;

/// <summary>A persisted post-game thermal and power session record.</summary>
public sealed record GameSessionRecord(
    string Id,
    string Game,
    DateTime EndedAt,
    int Seconds,
    int? CpuAverageC,
    int? CpuMaximumC,
    int? GpuAverageC,
    int? GpuMaximumC,
    int? CpuAverageWatts,
    int? GpuAverageWatts,
    string? Note = null)
{
    public static GameSessionRecord FromSummary(GameSummaryResult summary, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new GameSessionRecord(
            Id: Guid.NewGuid().ToString("N"),
            Game: summary.Game,
            EndedAt: summary.EndedAt,
            Seconds: summary.Seconds,
            CpuAverageC: summary.CpuAverageC,
            CpuMaximumC: summary.CpuMaximumC,
            GpuAverageC: summary.GpuAverageC,
            GpuMaximumC: summary.GpuMaximumC,
            CpuAverageWatts: summary.CpuAverageWatts,
            GpuAverageWatts: summary.GpuAverageWatts,
            Note: string.IsNullOrWhiteSpace(note) ? null : note.Trim());
    }
}

/// <summary>Comparison deltas (Target minus Baseline). Negative °C means Target ran cooler.</summary>
public sealed record ThermalComparisonResult(
    GameSessionRecord Baseline,
    GameSessionRecord Target,
    int? CpuAverageDeltaC,
    int? CpuMaximumDeltaC,
    int? GpuAverageDeltaC,
    int? GpuMaximumDeltaC,
    int? CpuWattsDelta,
    int? GpuWattsDelta,
    int DurationDeltaSeconds)
{
    public static ThermalComparisonResult Compare(GameSessionRecord baseline, GameSessionRecord target)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(target);
        return new ThermalComparisonResult(
            Baseline: baseline,
            Target: target,
            CpuAverageDeltaC: Delta(target.CpuAverageC, baseline.CpuAverageC),
            CpuMaximumDeltaC: Delta(target.CpuMaximumC, baseline.CpuMaximumC),
            GpuAverageDeltaC: Delta(target.GpuAverageC, baseline.GpuAverageC),
            GpuMaximumDeltaC: Delta(target.GpuMaximumC, baseline.GpuMaximumC),
            CpuWattsDelta: Delta(target.CpuAverageWatts, baseline.CpuAverageWatts),
            GpuWattsDelta: Delta(target.GpuAverageWatts, baseline.GpuAverageWatts),
            DurationDeltaSeconds: target.Seconds - baseline.Seconds);
    }

    private static int? Delta(int? target, int? baseline) =>
        target.HasValue && baseline.HasValue ? target.Value - baseline.Value : null;
}

/// <summary>Thread-safe persistent store for game session thermal history and CSV export.</summary>
public sealed class GameSessionHistoryStore
{
    public const string FileName = "game-sessions.json";
    public const int MaxEntries = 500;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<GameSessionHistoryStore> _instance = new(
        () => new GameSessionHistoryStore(),
        System.Threading.LazyThreadSafetyMode.PublicationOnly);

    public static GameSessionHistoryStore Instance => _instance.Value;

    private readonly object _gate = new();
    private readonly string _filePath;
    private List<GameSessionRecord> _records;

    public string FilePath => _filePath;

    public GameSessionHistoryStore(string? customPath = null)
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

    public IReadOnlyList<GameSessionRecord> GetAll()
    {
        lock (_gate)
        {
            return _records.ToArray();
        }
    }

    public GameSessionRecord Add(GameSummaryResult summary, string? note = null)
    {
        var record = GameSessionRecord.FromSummary(summary, note);
        return Add(record);
    }

    public GameSessionRecord Add(GameSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            _records.Insert(0, record);
            _records = _records
                .OrderByDescending(r => r.EndedAt)
                .Take(MaxEntries)
                .ToList();
            PersistLocked();
            return record;
        }
    }

    public bool UpdateNote(string id, string? note)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (_gate)
        {
            int idx = _records.FindIndex(r => string.Equals(r.Id, id, StringComparison.Ordinal));
            if (idx < 0) return false;
            string? cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            _records[idx] = _records[idx] with { Note = cleaned };
            PersistLocked();
            return true;
        }
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (_gate)
        {
            int removed = _records.RemoveAll(r => string.Equals(r.Id, id, StringComparison.Ordinal));
            if (removed == 0) return false;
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

    public void ExportCsv(string outputPath, IEnumerable<GameSessionRecord>? records = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string csv = FormatCsv(records ?? GetAll());
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(outputPath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static string FormatCsv(IEnumerable<GameSessionRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var sb = new StringBuilder();
        sb.AppendLine("EndedAt,Game,DurationSeconds,DurationMinutes,CpuAvgC,CpuMaxC,GpuAvgC,GpuMaxC,CpuAvgW,GpuAvgW,Note");
        foreach (var r in records)
        {
            string ended = r.EndedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string mins = (r.Seconds / 60.0).ToString("0.0", CultureInfo.InvariantCulture);
            sb.Append(EscapeCsv(ended)).Append(',')
              .Append(EscapeCsv(r.Game)).Append(',')
              .Append(r.Seconds.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(mins).Append(',')
              .Append(FormatInt(r.CpuAverageC)).Append(',')
              .Append(FormatInt(r.CpuMaximumC)).Append(',')
              .Append(FormatInt(r.GpuAverageC)).Append(',')
              .Append(FormatInt(r.GpuMaximumC)).Append(',')
              .Append(FormatInt(r.CpuAverageWatts)).Append(',')
              .Append(FormatInt(r.GpuAverageWatts)).Append(',')
              .Append(EscapeCsv(r.Note ?? string.Empty))
              .AppendLine();
        }
        return sb.ToString();
    }

    private static string FormatInt(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    internal static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        bool needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!needsQuotes) return value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private List<GameSessionRecord> LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_filePath)) return new();
            string json = AtomicJsonDocumentStore.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<GameSessionRecord>>(json, SerializerOptions);
            if (loaded is null) return new();
            return loaded
                .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Game))
                .Select(r => string.IsNullOrWhiteSpace(r.Id) ? r with { Id = Guid.NewGuid().ToString("N") } : r)
                .OrderByDescending(r => r.EndedAt)
                .Take(MaxEntries)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[GameSessionHistory] Failed to load '{_filePath}': {ex.Message}");
            return new();
        }
    }

    private void PersistLocked()
    {
        string json = JsonSerializer.Serialize(_records, SerializerOptions);
        AtomicJsonDocumentStore.WriteAtomic(_filePath, json, "game-sessions");
    }
}
