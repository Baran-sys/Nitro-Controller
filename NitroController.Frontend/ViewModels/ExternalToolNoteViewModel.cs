using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Core.Diagnostics;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

internal enum ExternalToolNoteState { None, Managed, NotAppliedYet, ManagedHere }

/// <summary>The note in the tuning window that says who sets a value while MSI Afterburner or ThrottleStop is used.</summary>
public sealed partial class ExternalToolNoteViewModel : ObservableObject
{
    internal ExternalToolNoteViewModel(ExternalTuningArea area) => Area = area;

    internal ExternalTuningArea Area { get; }
    internal ExternalToolNoteState State { get; private set; }

    /// <summary>Product name; never translated.</summary>
    internal string ToolName => Area == ExternalTuningArea.GpuClocks ? "MSI Afterburner" : "ThrottleStop";

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private string _values = string.Empty;
    [ObservableProperty] private bool _hasValues;
    [ObservableProperty] private string _openText = string.Empty;
    [ObservableProperty] private bool _canOpen;
    [ObservableProperty] private string _choiceText = string.Empty;

    public ICommand? OpenCommand { get; internal set; }
    public ICommand? ChoiceCommand { get; internal set; }

    internal static ExternalToolNoteState Resolve(bool running, bool overridden, bool skipped) =>
        running ? overridden ? skipped ? ExternalToolNoteState.NotAppliedYet : ExternalToolNoteState.ManagedHere : ExternalToolNoteState.Managed
        : skipped ? ExternalToolNoteState.NotAppliedYet : ExternalToolNoteState.None;

    internal void Show(ExternalToolNoteState state, string values, bool running = true, bool canStart = false)
    {
        State = state;
        bool gpu = Area == ExternalTuningArea.GpuClocks;
        Text = state switch
        {
            ExternalToolNoteState.Managed => LocalizationService.Format(!gpu ? UiText.CpuLimitsManagedEn : running ? UiText.GpuClocksManagedEn : UiText.GpuClocksScheduledEn, ToolName),
            ExternalToolNoteState.ManagedHere => LocalizationService.Format(running ? UiText.BothToolsManageEn : UiText.BothToolsScheduledEn, ToolName),
            ExternalToolNoteState.NotAppliedYet => LocalizationService.Format(UiText.ToolSettingsNotAppliedEn, ToolName),
            _ => string.Empty
        };
        Values = values;
        HasValues = values.Length > 0;
        CanOpen = (running || canStart) && state is ExternalToolNoteState.Managed or ExternalToolNoteState.ManagedHere;
        OpenText = LocalizationService.Format(UiText.OpenToolEn, ToolName);
        ChoiceText = state switch
        {
            ExternalToolNoteState.Managed => LocalizationService.Translate(UiText.ManageHereAnywayEn),
            ExternalToolNoteState.ManagedHere => LocalizationService.Format(UiText.LeaveToToolEn, ToolName),
            _ => LocalizationService.Translate(UiText.ApplyNowEn)
        };
        IsVisible = state != ExternalToolNoteState.None;
    }
}
