using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Configuration;
using NitroController.Core.Input;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Rgb;

namespace NitroController.Frontend.ViewModels;

/// <summary>Actions the physical Mode / Turbo button can run.</summary>
public partial class MainViewModel
{
    private const string OpenProgramAction = "OpenProgram";

    private static readonly (string Config, string Label)[] ModeKeyActions =
    [
        ("CycleModes", "Cycle Modes"),
        ("ToggleTurbo", "Toggle Turbo"),
        ("ToggleMaxFans", "Toggle Max Fans"),
        ("ToggleMicrophone", "Mute Microphone"),
        ("ToggleOverlay", "Toggle Overlay"),
        ("ToggleKeyboardLight", "Keyboard Light"),
        ("ToggleWindow", "Show / Hide App"),
        (OpenProgramAction, "Open Program"),
        ("None", "Do Nothing"),
    ];

    /// <summary>One press can arrive through WMI, HID and the keyboard hook; toggles must run only once.</summary>
    internal const int ModeKeyToggleDebounceMs = 400;
    private const int ModeKeySwitchDebounceMs = 80;

    public IReadOnlyList<string> ModeKeyActionOptions { get; } = ModeKeyActions.Select(a => a.Label).ToArray();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeKeyProgramVisible))]
    private string _selectedModeKeyAction = "Cycle Modes";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModeKeyProgram))]
    [NotifyPropertyChangedFor(nameof(ModeKeyProgramSummary))]
    private string _modeKeyProgramPath = string.Empty;

    public bool IsModeKeyProgramVisible => ModeKeyLabelToConfig(SelectedModeKeyAction) == OpenProgramAction;
    public bool HasModeKeyProgram => ModeKeyProgramPath.Length > 0;
    public string ModeKeyProgramSummary => HasModeKeyProgram
        ? ModeKeyProgramPath
        : LocalizationService.Translate("No program selected.");

    /// <summary>Set by the main window; shows or hides the app.</summary>
    internal Action? ToggleWindowHandler { get; set; }
    internal Action ToggleOverlayHandler { get; set; } = OverlayBridge.Toggle;
    internal Func<bool> ToggleMicrophoneHandler { get; set; } = FnFunctionStateWatcher.TryToggleMicrophoneMuted;
    internal Func<string, Task<bool>> OpenProgramHandler { get; set; } = UnelevatedLauncher.OpenAsync;

    private long? _lastModeKeyEventMs;
    private bool _isTogglingMaxFans;
    private readonly Dictionary<byte, string> _fanModeBeforeMax = new();

    internal static string ModeKeyActionToLabel(string? configValue)
    {
        string value = configValue?.Trim() ?? string.Empty;
        return ModeKeyActions.FirstOrDefault(a => a.Config == value).Label ?? ModeKeyActions[0].Label;
    }

    internal static string ModeKeyLabelToConfig(string? label)
    {
        string value = label?.Trim() ?? string.Empty;
        return ModeKeyActions.FirstOrDefault(a => a.Label == value).Config ?? ModeKeyActions[0].Config;
    }

    partial void OnSelectedModeKeyActionChanged(string value)
    {
        if (_disposed || _isRestoringSession) return;
        string action = ModeKeyLabelToConfig(value);
        try { ConfigurationService.Instance.Update(cfg => cfg.General.ModeKeyAction = action); }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    partial void OnModeKeyProgramPathChanged(string value)
    {
        if (_disposed || _isRestoringSession) return;
        try { ConfigurationService.Instance.Update(cfg => cfg.General.ModeKeyProgramPath = value); }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    [RelayCommand]
    public void ChooseModeKeyProgram()
    {
        App.SuppressAutoHide = true;
        try
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocalizationService.Translate("Select a program"),
                Filter = "Programs (*.exe;*.lnk)|*.exe;*.lnk",
                CheckFileExists = true,
                DereferenceLinks = false // Keep the arguments stored in a shortcut.
            };
            if (picker.ShowDialog() == true)
                ModeKeyProgramPath = picker.FileName;
        }
        finally { App.SuppressAutoHide = false; }
    }

    [RelayCommand]
    public void ClearModeKeyProgram() => ModeKeyProgramPath = string.Empty;

    /// <summary>Physical Mode / Turbo button.</summary>
    public void HandleModeKeyPressed() => _dispatcher.InvokeAsync(async () =>
    {
        if (_disposed) return;
        string action = ModeKeyLabelToConfig(SelectedModeKeyAction);
        if (action is "CycleModes" or "ToggleTurbo")
        {
            await SwitchModeFromKeyAsync(action);
            return;
        }

        long now = Environment.TickCount64;
        bool repeated = now - _lastModeKeyEventMs < ModeKeyToggleDebounceMs;
        _lastModeKeyEventMs = now;
        if (repeated) return;

        AppLogger.Log($"TurboKey: action={action}.");
        try { await RunModeKeyActionAsync(action); }
        catch (Exception ex) { AppLogger.Error($"TurboKey: action {action} failed: {ex.Message}"); }
    });

    /// <summary>Global Ctrl+Shift+F5 shortcut: always switches power modes, whatever the button is mapped to.</summary>
    public void HandleModeCycleHotkey() => _dispatcher.InvokeAsync(async () =>
    {
        if (_disposed) return;
        string action = ModeKeyLabelToConfig(SelectedModeKeyAction);
        await SwitchModeFromKeyAsync(action == "ToggleTurbo" ? action : "CycleModes");
    });

    private async Task SwitchModeFromKeyAsync(string action)
    {
        // Below zero means Windows set the clock back since the last press; that must not block the key.
        if ((DateTime.UtcNow - _lastPhysicalModeKeyUtc).TotalMilliseconds is >= 0 and < ModeKeySwitchDebounceMs)
            return;
        _lastPhysicalModeKeyUtc = DateTime.UtcNow;
        byte current = PeekPendingOrActiveMode();
        byte next = ResolveNextModeKeyTarget(current, action);
        AppLogger.Log($"TurboKey: mode 0x{next:X2} (was 0x{current:X2}, action={action}); applying.");
        await SetModeAsync(next);
    }

    private async Task RunModeKeyActionAsync(string action)
    {
        switch (action)
        {
            case "ToggleMaxFans":
                await ToggleMaxFansAsync();
                break;
            case "ToggleMicrophone":
                // The Fn watcher shows the on/off notice when Windows reports the change.
                if (!await Task.Run(ToggleMicrophoneHandler))
                    DiagnosticMessage = LocalizationService.Translate("Microphone could not be changed.");
                break;
            case "ToggleOverlay":
                ToggleOverlayHandler();
                break;
            case "ToggleKeyboardLight":
                ToggleKeyboardLightingOff();
                break;
            case "ToggleWindow":
                ToggleWindowHandler?.Invoke();
                break;
            case OpenProgramAction:
                if (!HasModeKeyProgram)
                    DiagnosticMessage = LocalizationService.Translate("Choose a program for the Mode button in Settings.");
                else if (!await OpenProgramHandler(ModeKeyProgramPath))
                    DiagnosticMessage = LocalizationService.Translate("The Mode button program could not be opened.");
                break;
        }
    }

    /// <summary>Sets the fans of the active mode to maximum, or back to the setting they had before.</summary>
    internal async Task ToggleMaxFansAsync()
    {
        if (_isTogglingMaxFans) return;
        _isTogglingMaxFans = true;
        try
        {
            byte mode = ActivePowerMode;
            string current = GetActiveFanControlModeLabel();
            string next = current != "Max" ? "Max" : _fanModeBeforeMax.GetValueOrDefault(mode, "Auto");
            if (current != "Max")
                _fanModeBeforeMax[mode] = current;

            bool applied = await ApplyQuickFanModeAsync(next);
            DiagnosticMessage = LocalizationService.Translate(!applied
                ? "Fan mode could not be changed."
                : next == "Max" ? "Fans set to maximum." : "Fans returned to the previous setting.");
        }
        finally { _isTogglingMaxFans = false; }
    }
}
