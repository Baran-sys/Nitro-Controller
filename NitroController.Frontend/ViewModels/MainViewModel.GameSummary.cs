using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    private readonly GameSummaryRecorder _gameSummary = new();
    [ObservableProperty] private bool _isGameSummaryEnabled = true;
    [ObservableProperty] private string _lastGameSummaryText = "";

    private void LoadGameSummary(GamesConfig saved)
    {
        IsGameSummaryEnabled = saved.SummaryEnabled;
        LastGameSummaryText = saved.LastSummary is { } last ? FormatGameSummary(last) : "";
        if (saved.LastSummary is { } seed && GameSessionHistoryStore.Instance.GetAll().Count == 0)
        {
            try { GameSessionHistoryStore.Instance.Add(seed); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }

    partial void OnIsGameSummaryEnabledChanged(bool value)
    {
        if (!_gameModeReady || _disposed) return;
        if (!value) EndGameSummary(show: false);
        try { ConfigurationService.Instance.Update(cfg => (cfg.Games ??= new()).SummaryEnabled = value); }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private void BeginGameSummary(string game)
    {
        if (!IsGameSummaryEnabled) return;
        _gameSummary.Begin(game, Environment.TickCount64);
        TelemetryCoordinator.SetDemand(TelemetryDemand.GameSummary, true);
    }

    private void OnGameSummaryTelemetry(TelemetrySnapshot snapshot)
    {
        if (snapshot.IsValid && !snapshot.IsFanOnly)
            _gameSummary.Add(snapshot.CpuTemp, snapshot.GpuTemp, snapshot.CpuPkgPowerWatts, snapshot.GpuPowerWatts, Environment.TickCount64);
    }

    private void PauseGameSummary()
    {
        TelemetryCoordinator.SetDemand(TelemetryDemand.GameSummary, false);
        _gameSummary.Pause(Environment.TickCount64);
    }

    /// <summary>Never throws: the settings from before the game are restored right after this.</summary>
    private void EndGameSummary(bool show = true)
    {
        try
        {
            TelemetryCoordinator.SetDemand(TelemetryDemand.GameSummary, false);
            if (_gameSummary.End(DateTime.Now) is not { } result || !IsGameSummaryEnabled) return;
            LastGameSummaryText = FormatGameSummary(result);
            AppLogger.Log($"[GameSummary] {result}");
            ConfigurationService.Instance.Update(cfg => (cfg.Games ??= new()).LastSummary = result);
            try { GameSessionHistoryStore.Instance.Add(result); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            if (show) Views.ModeToastWindow.ShowNotice(LastGameSummaryText, "IconForegroundBrush");
        }
        catch (Exception ex) { AppLogger.Error($"[GameSummary] {ex.Message}"); }
    }

    internal static string FormatGameSummary(GameSummaryResult result)
    {
        var time = TimeSpan.FromSeconds(result.Seconds);
        var lines = new List<string>
        {
            result.Game + ": " + (time.TotalHours >= 1
                ? LocalizationService.Format(UiText.HoursMinutesEn, (int)time.TotalHours, time.Minutes)
                : LocalizationService.Format(UiText.MinutesEn, time.Minutes))
        };
        AddPart("CPU", result.CpuAverageC, result.CpuMaximumC, result.CpuAverageWatts);
        AddPart("GPU", result.GpuAverageC, result.GpuMaximumC, result.GpuAverageWatts);
        return string.Join("\n", lines);

        void AddPart(string part, int? average, int? maximum, int? watts)
        {
            var values = new List<string>();
            if (average is not null) values.Add(LocalizationService.Format(UiText.SummaryTemperaturesEn, average, maximum));
            if (watts is not null) values.Add(LocalizationService.Format(UiText.SummaryPowerEn, watts));
            if (values.Count > 0) lines.Add(part + ": " + string.Join(", ", values));
        }
    }
}
