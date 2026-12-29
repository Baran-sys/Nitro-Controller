using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NitroController.Core.Configuration;
using NitroController.Core.Diagnostics;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Views;

/// <summary>Shown once after a new installation: language, start-up and what this laptop supports.</summary>
public partial class WelcomeWindow : Window
{
    public sealed record FeatureLine(string Name, string State);

    private readonly DeviceVerificationResult _laptop;
    private readonly IReadOnlyList<string> _tuningTools;

    internal WelcomeWindow(DeviceVerificationResult laptop, IReadOnlyList<string> tuningTools)
    {
        _laptop = laptop;
        _tuningTools = tuningTools;
        InitializeComponent();
        LanguageSelector.SelectedIndex = LocalizationService.LanguageIndex;
        ShowTexts();
    }

    /// <summary>Someone who updates has a verified laptop in the settings already and does not need this.</summary>
    internal static bool IsNeeded(GeneralConfig general) =>
        !general.WelcomeShown && string.IsNullOrEmpty(general.LastVerifiedHardwareFingerprint);

    internal static IReadOnlyList<string> FindTuningTools()
    {
        var names = ExternalMonitorDetector.GetProcessNames();
        bool Runs(string process) => names.Contains(process, StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        if (Runs(ExternalTuningLock.AfterburnerProcess) || File.Exists(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner", "MSIAfterburner.exe")))
            found.Add("MSI Afterburner");
        if (Runs(ExternalTuningLock.ThrottleStopProcess)) found.Add("ThrottleStop");
        return found;
    }

    private void ShowTexts()
    {
        ModelText.Text = _laptop.ModelName;
        FeatureList.ItemsSource = _laptop.Checks.Where(check => NameOf(check.Feature) is not null).Select(check => new FeatureLine(
            LocalizationService.Translate(NameOf(check.Feature)!),
            LocalizationService.Translate(check.Status switch
            {
                VerificationCheckStatus.Ok => UiText.FeatureReadyEn,
                VerificationCheckStatus.Unsupported => UiText.FeatureUnsupportedEn,
                _ => UiText.FeatureUncertainEn
            }))).ToArray();
        ToolsText.Visibility = _tuningTools.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolsText.Text = LocalizationService.Format(UiText.WelcomeToolsEn, string.Join(", ", _tuningTools));
    }

    private static string? NameOf(string feature) => feature switch
    {
        "PowerModes" => UiText.FeaturePowerModesEn,
        "ModeKey" => UiText.FeatureModeKeyEn,
        "FanControl" => UiText.FeatureFansEn,
        "KeyboardLighting" => UiText.FeatureKeyboardEn,
        "DisplayAndMux" => UiText.FeatureDisplayEn,
        "BatteryControl" => UiText.FeatureBatteryEn,
        _ => null
    };

    private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || LanguageSelector.SelectedItem is not ComboBoxItem { Tag: string language }) return;
        LocalizationService.SetLanguage(language);
        ShowTexts();
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Close();
}
