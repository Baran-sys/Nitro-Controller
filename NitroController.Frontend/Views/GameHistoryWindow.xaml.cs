using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NitroController.Core.Services;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Views;

public partial class GameHistoryWindow : Window
{
    private sealed class SessionListItem
    {
        public required GameSessionRecord Record { get; init; }
        public required string DateText { get; init; }
        public required string GameTitle { get; init; }
        public required string DurationText { get; init; }
        public required string MetricsLine { get; init; }
        public required string PickerLabel { get; init; }
        public override string ToString() => PickerLabel;
    }

    private static readonly SolidColorBrush CoolerBrush = CreateFrozenBrush(0x2E, 0xCC, 0x71);
    private static readonly SolidColorBrush HotterBrush = CreateFrozenBrush(0xE7, 0x4C, 0x3C);

    private readonly GameSessionHistoryStore _store;
    private List<GameSessionRecord> _allRecords = new();
    private List<SessionListItem> _filteredItems = new();
    private bool _suppressSelection;

    public GameHistoryWindow(GameSessionHistoryStore? store = null)
    {
        _store = store ?? GameSessionHistoryStore.Instance;
        InitializeComponent();
        Loaded += (_, _) => ReloadAll();
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void ReloadAll(string? keepGameFilter = null)
    {
        _suppressSelection = true;
        try
        {
            _allRecords = _store.GetAll().ToList();
            string allLabel = LocalizationService.Translate("All Games");
            var games = new List<string> { allLabel };
            games.AddRange(_allRecords.Select(r => r.Game).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase));

            GameFilterCombo.ItemsSource = games;
            int idx = keepGameFilter is not null ? games.FindIndex(g => string.Equals(g, keepGameFilter, StringComparison.OrdinalIgnoreCase)) : 0;
            GameFilterCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _suppressSelection = false;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        _suppressSelection = true;
        try
        {
            string? selectedGame = GameFilterCombo.SelectedIndex > 0 ? GameFilterCombo.SelectedItem as string : null;
            var matching = selectedGame is null
                ? _allRecords
                : _allRecords.Where(r => string.Equals(r.Game, selectedGame, StringComparison.OrdinalIgnoreCase)).ToList();

            _filteredItems = matching.Select(BuildListItem).ToList();
            SessionsList.ItemsSource = _filteredItems;
            EmptyHistoryText.Visibility = _filteredItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SessionCountText.Text = LocalizationService.Format(UiText.SessionsCountEn, _filteredItems.Count);
            BtnExportCsv.IsEnabled = _filteredItems.Count > 0;
            BtnClearAll.IsEnabled = _allRecords.Count > 0;
            BtnDeleteSelected.IsEnabled = false;
            BtnSaveNote.IsEnabled = false;
            NoteTextBox.IsEnabled = false;
            NoteTextBox.Text = string.Empty;

            BaselineCombo.ItemsSource = _filteredItems;
            TargetCombo.ItemsSource = _filteredItems;

            if (_filteredItems.Count >= 2)
            {
                // Older session as baseline (index 1), newer session as target (index 0)
                BaselineCombo.SelectedIndex = 1;
                TargetCombo.SelectedIndex = 0;
            }
            else if (_filteredItems.Count == 1)
            {
                BaselineCombo.SelectedIndex = 0;
                TargetCombo.SelectedIndex = 0;
            }
            else
            {
                BaselineCombo.SelectedIndex = -1;
                TargetCombo.SelectedIndex = -1;
            }
        }
        finally
        {
            _suppressSelection = false;
        }

        UpdateComparison();
    }

    private static SessionListItem BuildListItem(GameSessionRecord r)
    {
        string date = r.EndedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string dur = FormatDuration(r.Seconds);
        string title = string.IsNullOrWhiteSpace(r.Note) ? r.Game : $"{r.Game} [{r.Note}]";

        var parts = new List<string>();
        if (r.CpuAverageC.HasValue)
            parts.Add($"CPU {r.CpuAverageC}°C / {r.CpuMaximumC ?? r.CpuAverageC}°C" + (r.CpuAverageWatts.HasValue ? $" ({r.CpuAverageWatts} W)" : ""));
        if (r.GpuAverageC.HasValue)
            parts.Add($"GPU {r.GpuAverageC}°C / {r.GpuMaximumC ?? r.GpuAverageC}°C" + (r.GpuAverageWatts.HasValue ? $" ({r.GpuAverageWatts} W)" : ""));

        string picker = string.IsNullOrWhiteSpace(r.Note)
            ? $"{date} · {r.Game} ({dur})"
            : $"{date} · {r.Game} [{r.Note}]";

        return new SessionListItem
        {
            Record = r,
            DateText = date,
            GameTitle = title,
            DurationText = dur,
            MetricsLine = parts.Count > 0 ? string.Join("  ·  ", parts) : "-",
            PickerLabel = picker
        };
    }

    private static string FormatDuration(int seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1
            ? LocalizationService.Format(UiText.HoursMinutesEn, (int)t.TotalHours, t.Minutes)
            : LocalizationService.Format(UiText.MinutesEn, Math.Max(1, t.Minutes));
    }

    private void GameFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection) ApplyFilter();
    }

    private void SessionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        bool hasSelection = SessionsList.SelectedItem is SessionListItem;
        BtnDeleteSelected.IsEnabled = hasSelection;
        BtnSaveNote.IsEnabled = hasSelection;
        NoteTextBox.IsEnabled = hasSelection;
        NoteTextBox.Text = SessionsList.SelectedItem is SessionListItem item ? (item.Record.Note ?? string.Empty) : string.Empty;
    }

    private void ComparisonCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSelection) UpdateComparison();
    }

    private void UpdateComparison()
    {
        if (BaselineCombo.SelectedItem is not SessionListItem a || TargetCombo.SelectedItem is not SessionListItem b)
        {
            ComparisonGrid.Visibility = Visibility.Collapsed;
            ComparisonHintText.Visibility = Visibility.Visible;
            return;
        }

        var cmp = ThermalComparisonResult.Compare(a.Record, b.Record);
        ComparisonGrid.Visibility = Visibility.Visible;
        ComparisonHintText.Visibility = Visibility.Collapsed;

        SetMetricRow(CmpCpuAvgA, CmpCpuAvgB, CmpCpuAvgDelta, a.Record.CpuAverageC, b.Record.CpuAverageC, cmp.CpuAverageDeltaC, "°C", lowerIsBetter: true);
        SetMetricRow(CmpCpuMaxA, CmpCpuMaxB, CmpCpuMaxDelta, a.Record.CpuMaximumC, b.Record.CpuMaximumC, cmp.CpuMaximumDeltaC, "°C", lowerIsBetter: true);
        SetMetricRow(CmpGpuAvgA, CmpGpuAvgB, CmpGpuAvgDelta, a.Record.GpuAverageC, b.Record.GpuAverageC, cmp.GpuAverageDeltaC, "°C", lowerIsBetter: true);
        SetMetricRow(CmpGpuMaxA, CmpGpuMaxB, CmpGpuMaxDelta, a.Record.GpuMaximumC, b.Record.GpuMaximumC, cmp.GpuMaximumDeltaC, "°C", lowerIsBetter: true);
        SetMetricRow(CmpCpuWA, CmpCpuWB, CmpCpuWDelta, a.Record.CpuAverageWatts, b.Record.CpuAverageWatts, cmp.CpuWattsDelta, " W", lowerIsBetter: false);
        SetMetricRow(CmpGpuWA, CmpGpuWB, CmpGpuWDelta, a.Record.GpuAverageWatts, b.Record.GpuAverageWatts, cmp.GpuWattsDelta, " W", lowerIsBetter: false);
    }

    private void SetMetricRow(TextBlock valA, TextBlock valB, TextBlock deltaBlock, int? a, int? b, int? delta, string unit, bool lowerIsBetter)
    {
        valA.Text = a.HasValue ? $"{a.Value}{unit}" : "-";
        valB.Text = b.HasValue ? $"{b.Value}{unit}" : "-";
        if (!delta.HasValue)
        {
            deltaBlock.Text = "-";
            deltaBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            return;
        }

        string sign = delta.Value > 0 ? "+" : "";
        deltaBlock.Text = $"{sign}{delta.Value}{unit}";
        if (delta.Value == 0 || !lowerIsBetter)
            deltaBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        else
            deltaBlock.Foreground = delta.Value < 0 ? CoolerBrush : HotterBrush;
    }

    private void BtnSaveNote_Click(object sender, RoutedEventArgs e)
    {
        if (SessionsList.SelectedItem is not SessionListItem item) return;
        string? filter = GameFilterCombo.SelectedIndex > 0 ? GameFilterCombo.SelectedItem as string : null;
        if (_store.UpdateNote(item.Record.Id, NoteTextBox.Text))
        {
            StatusText.Text = LocalizationService.Translate("Session note saved.");
            ReloadAll(filter);
        }
    }

    private void BtnDeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SessionsList.SelectedItem is not SessionListItem item) return;
        string? filter = GameFilterCombo.SelectedIndex > 0 ? GameFilterCombo.SelectedItem as string : null;
        if (_store.Remove(item.Record.Id))
        {
            StatusText.Text = LocalizationService.Translate("Session removed.");
            ReloadAll(filter);
        }
    }

    private void BtnClearAll_Click(object sender, RoutedEventArgs e)
    {
        _store.Clear();
        StatusText.Text = LocalizationService.Translate("Session history cleared.");
        ReloadAll();
    }

    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationService.Translate("Export CSV"),
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"nitro-game-sessions-{DateTime.Now:yyyy-MM-dd}.csv"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            _store.ExportCsv(dialog.FileName, _filteredItems.Select(i => i.Record));
            StatusText.Text = LocalizationService.Format(UiText.ExportedCsvEn, dialog.FileName);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
