using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Frontend.Views;

public partial class DiagnosticsWindow : Window
{
    private readonly IHardwareService _hardware;
    private CancellationTokenSource? _githubCopyResetCts;

    public DiagnosticsWindow(IHardwareService hardware)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        InitializeComponent();
        BtnDirectEcTest.Visibility = (_hardware.IsDirectEcFanControlSupported || _hardware.IsDirectEcCandidateHardware)
            ? Visibility.Visible
            : Visibility.Collapsed;
        Loaded += async (_, _) => await RefreshReportAsync();
        Closed += (_, _) =>
        {
            _githubCopyResetCts?.Cancel();
            _githubCopyResetCts?.Dispose();
            _githubCopyResetCts = null;
        };
    }

    private Task RefreshReportAsync() => ShowReportAsync(
        "Collecting hardware diagnostics...",
        () => Task.FromResult(HardwareDiagnosticsReportBuilder.BuildSanitizedReport(_hardware, TelemetryCoordinator.CurrentSnapshot)),
        "Sanitized report ready (personal paths redacted).");

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await RefreshReportAsync();

    private async void BtnEcProbe_Click(object sender, RoutedEventArgs e) => await ShowReportAsync(
        "Probing EC, WMI & HID registers...",
        () => Task.FromResult(DiagnosticReportSanitizer.Sanitize(_hardware.BuildEcProbeReport())),
        "EC Probe report ready (personal paths redacted).");

    /// <summary>Builds one report at a time: they share the EC, and a slow one must not replace the report asked for after it.</summary>
    private async Task ShowReportAsync(string busyText, Func<Task<string>> build, string doneText,
        string errorFormat = "Diagnostics failed: {0}", Action? onError = null)
    {
        ReportButtons.IsEnabled = false;
        StatusText.Text = LocalizationService.Translate(busyText);
        try
        {
            ReportTextBox.Text = await Task.Run(build);
            StatusText.Text = LocalizationService.Translate(doneText);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"[Diagnostics] {ex}");
            if (onError is not null) await Task.Run(onError);
            StatusText.Text = LocalizationService.Format(errorFormat, ex.Message);
        }
        finally
        {
            ReportButtons.IsEnabled = true;
        }
    }

    private async void BtnDirectEcTest_Click(object sender, RoutedEventArgs e)
    {
        var profile = _hardware.ActiveDirectEcProfile;
        string modelLabel = profile is not null
            ? $"{profile.ModelToken} EC {profile.EcVersion} ({profile.StepCount}-step)"
            : "Compal Direct-EC";
        byte gentleLvl = profile?.GentleTestLevel ?? 15;
        byte maxLvl = profile?.MaxDirectLevel ?? NitroController.Core.Hardware.CompalDirectEcFanController.MaxDirectLevel;

        var confirmDialog = new CustomModalDialog
        {
            Owner = this,
            Title = $"Nitro-Controller — {Services.LocalizationService.Translate("Direct-EC Safe Self-Test")}",
            HeaderSubtitle = $" — {Services.LocalizationService.Translate("Direct-EC Safe Self-Test")}",
            Message = Services.LocalizationService.Format(
                "Run the ~11-second {0} Stage 1+2 safe verification?\n\n• Stage 1: Read-only WMI↔MMIO cross-check (0 writes)\n• Step 1: Gentle low speed ({1}/{2}, ~3.5 s)\n• Step 2: Silent stop (0/{2}, ~4.5 s if CPU < 65°C)\n• Step 3: Guaranteed automatic restore to EC Auto\n\nFans are never commanded to Max and thermal abort guards are active.",
                modelLabel, gentleLvl, maxLvl),
            ConfirmText = Services.LocalizationService.Translate("Start"),
            CancelText = Services.LocalizationService.Translate("Cancel"),
            ShowCancelButton = true
        };

        if (confirmDialog.ShowDialog() != true)
            return;

        await ShowReportAsync(
            "Running gentle Direct-EC self-test (~11 s)...",
            async () => DiagnosticReportSanitizer.Sanitize(await _hardware.RunDirectEcSafeSelfTestAsync()),
            "Direct-EC safe self-test complete (EC Auto restored).",
            "Direct-EC test error (Auto restored): {0}",
            () => _hardware.RestoreDirectEcFansToAuto());
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportTextBox.Text ?? string.Empty);
            StatusText.Text = LocalizationService.Translate("Copied sanitized report to clipboard.");
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationService.Format("Copy failed: {0}", ex.Message);
        }
    }

    private async void BtnCopyGitHubIssue_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var verification = ResolveLastDeviceVerification();
            string markdown = await Task.Run(() =>
            {
                var autoAdaptLines = ReadRecentAutoAdaptLogLines();
                return GitHubIssueReportBuilder.BuildMarkdown(
                    appVersion: UpdateCheckService.DisplayVersion,
                    modelName: AcerModel.ProductName,
                    biosVersion: AcerModel.BiosVersion,
                    ecVersion: AcerModel.EcVersion,
                    verification: verification,
                    recentAutoAdaptLines: autoAdaptLines,
                    fanLogSummary: FanLogSummary.FromFile(NitroController.Core.Services.FanDiagnosticLogger.Shared.LogFilePath));
            });

            Clipboard.SetText(markdown);
            StatusText.Text = LocalizationService.Translate("Copied GitHub Issue Markdown report to clipboard.");

            _githubCopyResetCts?.Cancel();
            _githubCopyResetCts?.Dispose();
            var cts = new CancellationTokenSource();
            _githubCopyResetCts = cts;

            BtnCopyGitHubIssue.Content = LocalizationService.Translate("Copied!");
            try
            {
                await Task.Delay(2000, cts.Token);
                if (!cts.IsCancellationRequested)
                    BtnCopyGitHubIssue.Content = LocalizationService.Translate("Copy GitHub Issue Report");
            }
            catch (OperationCanceledException)
            {
                // Cancelled by a subsequent click or window close.
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationService.Format("Copy failed: {0}", ex.Message);
        }
    }

    private DeviceVerificationResult? ResolveLastDeviceVerification()
    {
        if (DataContext is MainViewModel directVm)
            return directVm.LastDeviceVerification;
        if (Owner?.DataContext is MainViewModel ownerVm)
            return ownerVm.LastDeviceVerification;
        if (Application.Current?.MainWindow?.DataContext is MainViewModel mainVm)
            return mainVm.LastDeviceVerification;
        return null;
    }

    private static IReadOnlyList<string> ReadRecentAutoAdaptLogLines(int maxLines = 50)
    {
        try
        {
            string path = AppLogger.LogPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return Array.Empty<string>();

            var matches = new Queue<string>(maxLines);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            while (reader.ReadLine() is { } line)
            {
                if (line.Contains("[AutoAdapt]", StringComparison.OrdinalIgnoreCase))
                {
                    if (matches.Count >= maxLines)
                        matches.Dequeue();
                    matches.Enqueue(line);
                }
            }
            return matches.ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        App.SuppressAutoHide = true;
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = LocalizationService.Translate("Export Sanitized Hardware Diagnostics"),
                Filter = "Text Report (*.txt)|*.txt",
                FileName = $"nitro-controller-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.txt"
            };
            if (dlg.ShowDialog(this) != true) return;
            File.WriteAllText(dlg.FileName, ReportTextBox.Text ?? string.Empty);
            StatusText.Text = LocalizationService.Translate("Exported report successfully.");
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationService.Format("Export failed: {0}", ex.Message);
        }
        finally { App.SuppressAutoHide = false; }
    }
}
