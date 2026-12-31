using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using NitroController.Battery;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Views;

public partial class BatteryHealthHistoryWindow : Window
{
    private sealed class ReadingRow
    {
        public required string DateText { get; init; }
        public required string HealthText { get; init; }
        public required string WearText { get; init; }
        public required string CapacityText { get; init; }
        public required string CycleText { get; init; }
    }

    private readonly BatteryHealthHistoryStore _store;

    public BatteryHealthHistoryWindow(BatteryHealthHistoryStore? store = null)
    {
        _store = store ?? BatteryHealthHistoryStore.Instance;
        InitializeComponent();
        HealthChart.HoveredRecordChanged += OnHoveredRecordChanged;
        Loaded += (_, _) => Reload();
    }

    private void Reload()
    {
        var records = _store.GetAll();
        HealthChart.Records = records;

        var trend = BatteryHealthTrend.Compute(records);
        if (trend.Latest is { } latest)
        {
            CurrentHealthText.Text = string.Create(CultureInfo.InvariantCulture, $"{latest.HealthPercent:0.0}%");
            CurrentWearText.Text = string.Create(CultureInfo.InvariantCulture, $"{latest.WearPercent:0.0}%");
            CyclesText.Text = latest.CycleCount > 0 ? latest.CycleCount.ToString(CultureInfo.InvariantCulture) : "-";
            if (trend.SampleCount >= 2 && trend.HealthChangePercent.HasValue)
            {
                string sign = trend.HealthChangePercent.Value > 0 ? "+" : "";
                ChangeText.Text = string.Create(CultureInfo.InvariantCulture, $"{sign}{trend.HealthChangePercent.Value:0.0}%");
            }
            else
            {
                ChangeText.Text = "-";
            }
        }
        else
        {
            CurrentHealthText.Text = "-";
            CurrentWearText.Text = "-";
            ChangeText.Text = "-";
            CyclesText.Text = "-";
        }

        ReadingsList.ItemsSource = records
            .OrderByDescending(r => r.RecordedAtUtc)
            .Select(r => new ReadingRow
            {
                DateText = r.RecordedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                HealthText = string.Create(CultureInfo.InvariantCulture, $"{r.HealthPercent:0.0}%"),
                WearText = string.Create(CultureInfo.InvariantCulture, $"{r.WearPercent:0.0}%"),
                CapacityText = string.Create(CultureInfo.InvariantCulture, $"{r.FullChargedCapacityMwh / 1000.0:0.0} / {r.DesignedCapacityMwh / 1000.0:0.0} Wh"),
                CycleText = r.CycleCount > 0 ? $"{r.CycleCount}" : "-"
            })
            .ToList();

        BtnExportCsv.IsEnabled = records.Count > 0;
        BtnClearHistory.IsEnabled = records.Count > 0;
        HoverDetailText.Text = records.Count > 0
            ? LocalizationService.Translate("Hover over the chart to inspect a reading.")
            : string.Empty;
        UpdateModeButtons();
    }

    private void OnHoveredRecordChanged(BatteryHealthRecord? record)
    {
        if (record is null)
        {
            HoverDetailText.Text = HealthChart.Records.Count > 0
                ? LocalizationService.Translate("Hover over the chart to inspect a reading.")
                : string.Empty;
            return;
        }

        string date = record.RecordedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string cap = string.Create(CultureInfo.InvariantCulture, $"{record.FullChargedCapacityMwh / 1000.0:0.0} / {record.DesignedCapacityMwh / 1000.0:0.0} Wh");
        string cycles = record.CycleCount > 0 ? $" · {record.CycleCount} cycles" : string.Empty;
        HoverDetailText.Text = string.Create(CultureInfo.InvariantCulture,
            $"{date} — {record.HealthPercent:0.0}% / {record.WearPercent:0.0}% ({cap}){cycles}");
    }

    private void UpdateModeButtons()
    {
        BtnShowHealth.IsEnabled = HealthChart.ShowWear;
        BtnShowWear.IsEnabled = !HealthChart.ShowWear;
    }

    private void BtnShowHealth_Click(object sender, RoutedEventArgs e)
    {
        HealthChart.ShowWear = false;
        UpdateModeButtons();
    }

    private void BtnShowWear_Click(object sender, RoutedEventArgs e)
    {
        HealthChart.ShowWear = true;
        UpdateModeButtons();
    }

    private async void BtnRecordNow_Click(object sender, RoutedEventArgs e)
    {
        BtnRecordNow.IsEnabled = false;
        try
        {
            var snapshot = await Task.Run(BatteryHealthReader.Read);
            if (!snapshot.HasBattery)
            {
                StatusText.Text = LocalizationService.Translate("Battery health: Unavailable");
                return;
            }

            _store.Record(snapshot, force: true);
            StatusText.Text = LocalizationService.Translate("Battery health snapshot recorded.");
            Reload();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            BtnRecordNow.IsEnabled = true;
        }
    }

    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationService.Translate("Export CSV"),
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"nitro-battery-health-{DateTime.Now:yyyy-MM-dd}.csv"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            _store.ExportCsv(dialog.FileName);
            StatusText.Text = LocalizationService.Format(UiText.ExportedCsvEn, dialog.FileName);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _store.Clear();
        StatusText.Text = LocalizationService.Translate("Battery health history cleared.");
        Reload();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
