using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace NitroController.Core.Diagnostics;

/// <summary>Turns a fan log into the few numbers a bug report needs: temperatures, needless fan starts, unsteady levels.</summary>
public static class FanLogSummary
{
    private const int NeedlessStartBelowC = 60;
    private const int SteadyTargetRpm = 15;
    private const double GapSeconds = 30;

    private readonly record struct Row(
        DateTimeOffset Time, string Mode, string Control, int Cpu, int Gpu, int TargetRpm, int Output, int Rpm, bool Emergency);

    /// <summary>Returns null when there is no log or it has no usable lines.</summary>
    public static string? FromFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Build(Lines(reader));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        static IEnumerable<string> Lines(StreamReader reader)
        {
            while (reader.ReadLine() is { } line) yield return line;
        }
    }

    public static string? Build(IEnumerable<string> csvLines)
    {
        ArgumentNullException.ThrowIfNull(csvLines);
        Dictionary<string, int>? columns = null;
        var modes = new Dictionary<string, int>();
        Row? first = null, last = null;
        int rows = 0, starts = 0, needless = 0, levelChanges = 0, emergencies = 0, gaps = 0;
        int maxCpu = -1, maxGpu = -1, maxRpm = -1;
        double steadyMinutes = 0;

        foreach (string line in csvLines)
        {
            string[] cells = line.Split(',');
            if (columns is null)
            {
                columns = cells.Select((name, index) => (name: name.Trim('\uFEFF', ' '), index)).DistinctBy(c => c.name).ToDictionary(c => c.name, c => c.index);
                continue;
            }
            if (Parse(cells, columns) is not { } row) continue; // The line being written right now, or a damaged one.

            rows++;
            first ??= row;
            maxCpu = Math.Max(maxCpu, row.Cpu);
            maxGpu = Math.Max(maxGpu, row.Gpu);
            maxRpm = Math.Max(maxRpm, row.Rpm);
            string mode = $"{row.Mode}/{row.Control}";
            modes[mode] = modes.GetValueOrDefault(mode) + 1;

            if (last is { } before)
            {
                double seconds = (row.Time - before.Time).TotalSeconds;
                bool continuous = seconds is >= 0 and <= GapSeconds;
                if (!continuous) gaps++;
                if (row.Emergency && !before.Emergency) emergencies++;

                bool sameSetting = continuous && row.Mode == before.Mode && row.Control == before.Control && row.Control == "Custom";
                if (sameSetting && before.Output == 0 && row.Output > 0)
                {
                    starts++;
                    if (row.Cpu is >= 0 and < NeedlessStartBelowC && row.Gpu < NeedlessStartBelowC) needless++;
                }
                if (sameSetting && row.TargetRpm > 0 && Math.Abs(row.TargetRpm - before.TargetRpm) <= SteadyTargetRpm)
                {
                    steadyMinutes += seconds / 60;
                    if (row.Output != before.Output) levelChanges++;
                }
            }
            last = row;
        }

        if (first is not { } from || last is not { } to) return null;

        var text = new StringBuilder();
        text.AppendLine($"Period: {from.Time:yyyy-MM-dd HH:mm} - {to.Time:yyyy-MM-dd HH:mm} ({rows} samples, {gaps} gaps over {GapSeconds:0} s)");
        text.AppendLine("Modes: " + string.Join(", ", modes.OrderByDescending(m => m.Value).Select(m => $"{m.Key} {m.Value * 100.0 / rows:0}%")));
        text.AppendLine($"Highest: CPU {Celsius(maxCpu)}, GPU {Celsius(maxGpu)}, {(maxRpm >= 0 ? $"{maxRpm} RPM" : "RPM not read")}");
        text.AppendLine($"Custom curve: {starts} fan starts, {needless} of them below {NeedlessStartBelowC}°C");
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Steady target: {levelChanges} level changes in {steadyMinutes:0} min"));
        text.Append($"Emergency cooling: {emergencies} times");
        return text.ToString();
    }

    private static string Celsius(int value) => value >= 0 ? $"{value}°C" : "not read";

    private static Row? Parse(string[] cells, Dictionary<string, int> columns)
    {
        string Text(string name) => columns.TryGetValue(name, out int i) && i < cells.Length ? cells[i] : string.Empty;
        int Number(string name) => int.TryParse(Text(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : -1;

        // The last column can hold a quoted list, so only the ones before it are counted.
        if (cells.Length < columns.Count ||
            !DateTimeOffset.TryParse(Text("TimestampLocal"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return null;

        bool directEc = Text("EcState") == "DirectEC";
        int output = directEc
            ? Math.Max(Number("SentCpuEcRaw"), Number("SentGpuEcRaw"))
            : Math.Max(Number("SentCpuDuty"), Number("SentGpuDuty"));
        return new Row(time, Text("PowerMode"), Text("ControlMode"), Number("CpuTempC"), Number("GpuTempC"), Number("CpuTargetRpm"),
            output, Math.Max(Number("MeasuredCpuRpm"), Number("MeasuredGpuRpm")), Text("EmergencyActive") == "true");
    }
}
