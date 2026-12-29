using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Core.Configuration;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    private static readonly int[] CpuSpeedChoices = [4500, 4000, 3800, 3500, 3200, 3000, 2800, 2500, 2200, 2000, 1800, 1500];
    private readonly HeatWarning _heatWarning = new();
    private readonly object _cpuFrequencyGate = new();
    private CpuFrequencyCap? _cpuFrequencyCap;
    private int? _gameCpuMaxFrequencyMhz;
    private bool _cpuFrequencyReleased;

    [ObservableProperty] private bool _isHeatWarningEnabled = true;

    /// <summary>Tests replace this; simulated mode never touches the Windows power plan.</summary>
    internal CpuFrequencyCap? CpuFrequency
    {
        get => _cpuFrequencyCap ??= _hw is MockHardwareService ? null
            : CpuFrequencyCap.ForWindows(BackupFile("cpu-frequency-backup.json"));
        set => _cpuFrequencyCap = value;
    }

    private BatteryCorePreference? _batteryCores;
    internal BatteryCorePreference? BatteryCores
    {
        get => _batteryCores ??= _hw is MockHardwareService || !IsHybridCpu ? null
            : BatteryCorePreference.ForWindows(BackupFile("battery-cores-backup.json"));
        set => _batteryCores = value;
    }

    private static string BackupFile(string name) =>
        Path.Combine(Path.GetDirectoryName(ConfigurationService.Instance.ConfigPath)!, name);

    public bool IsHybridCpu => NitroController.Core.Hardware.CpuTelemetryReader.IsHybridCpu;

    public IReadOnlyList<string> BatteryCoreNames =>
        [.. new[] { UiText.CoresWindowsEn, UiText.CoresPreferEn, UiText.CoresOnlyEn }.Select(LocalizationService.Translate)];

    public int BatteryCoreIndex
    {
        get => (int)BatteryCorePreference.Parse(ConfigurationService.Instance.GetCurrent().Battery.CorePolicy);
        set
        {
            if (!Enum.IsDefined((BatteryCorePolicy)value) || value == BatteryCoreIndex) return;
            ConfigurationService.Instance.Update(cfg => cfg.Battery.CorePolicy = ((BatteryCorePolicy)value).ToString());
            OnPropertyChanged();
            _ = ApplyBatteryCoresAsync();
        }
    }

    internal Task ApplyBatteryCoresAsync() => Task.Run(() =>
    {
        lock (_cpuFrequencyGate)
        {
            if (_cpuFrequencyReleased || BatteryCores is not { } cores) return;
            if (!cores.Apply((BatteryCorePolicy)BatteryCoreIndex))
                _dispatcher.InvokeAsync(() => DiagnosticMessage = UiText.CoresFailedEn);
        }
    });

    private int? SavedCpuMaxFrequencyMhz => CpuFrequencyCap.Normalize(CurrentTuningConfig.CpuMaxFrequencyMhz);

    // A value typed into the settings file is listed with the usual ones.
    private static int[] SpeedChoicesWith(int? own) =>
        [.. (own is int mhz ? CpuSpeedChoices.Append(mhz) : CpuSpeedChoices).Distinct().OrderDescending()];

    private static string SpeedName(int mhz) => (mhz / 1000.0).ToString("0.0##", System.Globalization.CultureInfo.CurrentUICulture) + " GHz";

    public IReadOnlyList<string> CpuSpeedLimitNames =>
        [LocalizationService.Translate(UiText.NoLimitEn), .. SpeedChoicesWith(SavedCpuMaxFrequencyMhz).Select(SpeedName)];

    public int CpuSpeedLimitIndex
    {
        get => SavedCpuMaxFrequencyMhz is int mhz ? Array.IndexOf(SpeedChoicesWith(mhz), mhz) + 1 : 0;
        set
        {
            int[] choices = SpeedChoicesWith(SavedCpuMaxFrequencyMhz);
            if (value < 0 || value > choices.Length || value == CpuSpeedLimitIndex) return;
            int? mhz = value == 0 ? null : choices[value - 1];
            TuningStore.Update(cfg => cfg.Tuning.CpuMaxFrequencyMhz = mhz);
            OnPropertyChanged();
            _ = ApplyCpuFrequencyCapAsync();
        }
    }

    public IReadOnlyList<string> GameCpuSpeedLimitNames =>
        [LocalizationService.Translate("Default"), LocalizationService.Translate(UiText.NoLimitEn),
            .. SpeedChoicesWith(CpuFrequencyCap.Normalize(SelectedGameProfile?.CpuMaxFrequencyMhz)).Select(SpeedName)];

    /// <summary>Default follows the tuning window; no limit lifts its cap while the game runs.</summary>
    public int SelectedGameCpuSpeedLimitIndex
    {
        get => SelectedGameProfile?.CpuMaxFrequencyMhz is not int saved ? 0
            : CpuFrequencyCap.Normalize(saved) is int mhz ? Array.IndexOf(SpeedChoicesWith(mhz), mhz) + 2 : 1;
        set
        {
            if (SelectedGameProfile is not { } game || value < 0) return;
            int[] choices = SpeedChoicesWith(CpuFrequencyCap.Normalize(game.CpuMaxFrequencyMhz));
            if (value >= choices.Length + 2) return;
            game.CpuMaxFrequencyMhz = value switch { 0 => null, 1 => 0, _ => choices[value - 2] };
            OnPropertyChanged();
        }
    }

    /// <summary>Translated lists lose their selection when they are replaced, so the index is announced after each.</summary>
    private void RefreshLocalizedChoices()
    {
        OnPropertyChanged(nameof(BatteryCoreNames));
        OnPropertyChanged(nameof(BatteryCoreIndex));
        OnPropertyChanged(nameof(CpuSpeedLimitNames));
        OnPropertyChanged(nameof(CpuSpeedLimitIndex));
        OnPropertyChanged(nameof(GameCpuSpeedLimitNames));
        OnPropertyChanged(nameof(SelectedGameCpuSpeedLimitIndex));
        if (ConfigurationService.Instance.GetCurrent().Games?.LastSummary is { } last) LastGameSummaryText = FormatGameSummary(last);
    }

    internal int? EffectiveCpuMaxFrequencyMhz =>
        !IsHardwareTuningEnabled ? null : _gameCpuMaxFrequencyMhz ?? SavedCpuMaxFrequencyMhz;

    internal Task ApplyCpuFrequencyCapAsync() => Task.Run(() =>
    {
        lock (_cpuFrequencyGate)
        {
            if (_cpuFrequencyReleased || CpuFrequency is not { } cap) return;
            if (!cap.Apply(EffectiveCpuMaxFrequencyMhz))
                _dispatcher.InvokeAsync(() => DiagnosticMessage = UiText.CpuSpeedLimitFailedEn);
        }
    });

    /// <summary>
    /// On some laptops a mode change selects another Windows power plan. The cap and the battery cores move to the
    /// new plan and the earlier one gets its own values back. Without such a change nothing is written.
    /// </summary>
    internal Task FollowPowerPlanAsync() => Task.WhenAll(ApplyCpuFrequencyCapAsync(), ApplyBatteryCoresAsync());

    internal Task SetGameCpuFrequencyAsync(int? mhz)
    {
        _gameCpuMaxFrequencyMhz = mhz;
        return ApplyCpuFrequencyCapAsync();
    }

    /// <summary>At exit the power plan goes back to what it was; nothing may write it after that.</summary>
    internal void ReleaseCpuFrequencyCap()
    {
        lock (_cpuFrequencyGate)
        {
            if (_cpuFrequencyReleased) return;
            _cpuFrequencyReleased = true;
            CpuFrequency?.Apply(null);
            BatteryCores?.Apply(BatteryCorePolicy.Windows);
        }
    }

    partial void OnIsHeatWarningEnabledChanged(bool value)
    {
        UpdateHeatWarningDemand();
        if (_disposed) return;
        try { ConfigurationService.Instance.Update(cfg => cfg.General.HeatWarningEnabled = value); }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private void UpdateHeatWarningDemand() =>
        TelemetryCoordinator.SetDemand(TelemetryDemand.HeatWarning, !_disposed && IsHeatWarningEnabled);

    private void OnHeatWarningTelemetry(TelemetrySnapshot snapshot)
    {
        if (_disposed || !snapshot.IsValid || !IsHeatWarningEnabled) return;
        if (!_heatWarning.Process(snapshot.CpuTemp, Environment.TickCount64)) return;
        AppLogger.Log($"[HeatWarning] CPU at {snapshot.CpuTemp}°C for at least {HeatWarning.SustainedMs / 1000}s.");
        _dispatcher.InvokeAsync(() => Views.ModeToastWindow.ShowNotice(
            LocalizationService.Format(UiText.HeatWarningEn, HeatWarning.LimitC, HeatWarning.SustainedMs / 1000)));
    }
}
