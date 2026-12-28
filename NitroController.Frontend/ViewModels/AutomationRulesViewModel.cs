using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Automation;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

/// <summary>The list of automation rules and the form that adds one. Every change is saved at once.</summary>
public sealed partial class AutomationRulesViewModel : ObservableObject
{
    private static readonly (AutomationTriggerType Type, string Name)[] Triggers =
    [
        (AutomationTriggerType.AcConnected, "Plugged in"),
        (AutomationTriggerType.BatteryPower, "On battery"),
        (AutomationTriggerType.ExternalMonitorConnected, "External display connected"),
        (AutomationTriggerType.TimeWindow, "Time of day"),
        (AutomationTriggerType.ProcessRunning, "App running")
    ];

    private static readonly (AutomationActionType Type, string Name)[] Actions =
    [
        (AutomationActionType.SetPowerMode, "Performance Mode"),
        (AutomationActionType.SetFanMode, "Fans"),
        (AutomationActionType.SetRefreshRate, "Refresh Rate"),
        (AutomationActionType.SetRgbEnabled, "Keyboard light"),
        (AutomationActionType.SetRgbBrightness, "Keyboard brightness")
    ];

    private readonly Action _changed;
    private readonly IReadOnlyList<string> _modes;
    private readonly IReadOnlyList<string> _refreshRates;

    public AutomationRulesViewModel(IReadOnlyList<string> modes, IReadOnlyList<string> refreshRates, Action changed)
    {
        _modes = modes;
        _refreshRates = refreshRates;
        _changed = changed;
        // A choice without values, such as the refresh rate of an unknown display, cannot make a rule.
        ActionNames = Actions.Where(a => ValuesFor(a.Type).Count > 0).Select(a => a.Name).ToArray();
        _selectedAction = ActionNames[0];
        _selectedValue = ActionValues[0];
        Reload();
    }

    public ObservableCollection<AutomationRuleRow> Rules { get; } = [];
    public bool HasNoRules => Rules.Count == 0;

    public IReadOnlyList<string> TriggerNames { get; } = Triggers.Select(t => t.Name).ToArray();
    public IReadOnlyList<string> ActionNames { get; }
    public IReadOnlyList<string> ActionValues => ValuesFor(ActionType);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsTime))]
    [NotifyPropertyChangedFor(nameof(NeedsApp))]
    private string _selectedTrigger = Triggers[0].Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionValues))]
    private string _selectedAction;

    [ObservableProperty] private string? _selectedValue;
    [ObservableProperty] private string _timeFrom = "22:00";
    [ObservableProperty] private string _timeTo = "07:00";
    [ObservableProperty] private string _appName = string.Empty;
    [ObservableProperty] private string _message = string.Empty;

    public bool NeedsTime => TriggerType == AutomationTriggerType.TimeWindow;
    public bool NeedsApp => TriggerType == AutomationTriggerType.ProcessRunning;

    private AutomationTriggerType TriggerType => Triggers.First(t => t.Name == SelectedTrigger).Type;
    private AutomationActionType ActionType => Actions.First(a => a.Name == SelectedAction).Type;

    partial void OnSelectedTriggerChanged(string value) => Message = string.Empty;
    partial void OnSelectedActionChanged(string value) => SelectedValue = ActionValues[0];

    private IReadOnlyList<string> ValuesFor(AutomationActionType action) => action switch
    {
        AutomationActionType.SetPowerMode => _modes,
        AutomationActionType.SetFanMode => ["Auto", "Max", "Custom"],
        AutomationActionType.SetRefreshRate => _refreshRates,
        AutomationActionType.SetRgbEnabled => ["Off", "On"],
        _ => ["100%", "75%", "50%", "25%"]
    };

    [RelayCommand]
    private void Add()
    {
        if (BuildRule() is not { } rule) return;
        if (Rules.Any(r => r.IsSameAs(rule)))
        {
            Message = LocalizationService.Translate("This rule is already in the list.");
            return;
        }
        if (Save(list => list.Add(rule))) AppName = string.Empty;
    }

    [RelayCommand]
    private void Remove(AutomationRuleRow? row)
    {
        if (row is not null) Save(list => list.RemoveAll(r => r?.Id == row.Id));
    }

    internal void SetEnabled(AutomationRuleRow row, bool enabled) => Save(list =>
    {
        foreach (var rule in list.Where(r => r?.Id == row.Id)) rule.Enabled = enabled;
    });

    private AutomationRule? BuildRule()
    {
        string? parameter = null;
        if (NeedsTime)
        {
            if (!TryTime(TimeFrom, out var from) || !TryTime(TimeTo, out var to) || from == to)
            {
                Message = LocalizationService.Translate("Enter two different times, such as 22:00 and 07:00.");
                return null;
            }
            parameter = string.Create(CultureInfo.InvariantCulture, $"{from:HH\\:mm}-{to:HH\\:mm}");
        }
        else if (NeedsApp)
        {
            parameter = AppName.Trim().Trim('"');
            if (parameter.Length == 0)
            {
                Message = LocalizationService.Translate("Enter the app's file name, such as game.exe.");
                return null;
            }
            parameter = System.IO.Path.GetFileName(parameter);
        }
        if (string.IsNullOrEmpty(SelectedValue)) return null;

        return new AutomationRule
        {
            Name = $"{SelectedTrigger} - {SelectedAction}",
            Trigger = TriggerType,
            TriggerParameter = parameter,
            Action = ActionType,
            ActionParameter = ActionType switch
            {
                AutomationActionType.SetRefreshRate => SelectedValue.Replace(" Hz", string.Empty, StringComparison.Ordinal),
                AutomationActionType.SetRgbBrightness => SelectedValue.TrimEnd('%'),
                AutomationActionType.SetFanMode => SelectedValue,
                _ => SelectedValue.ToLowerInvariant()
            }
        };
    }

    private static bool TryTime(string? text, out TimeOnly time) => TimeOnly.TryParseExact(
        text?.Trim().Replace('.', ':'), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private bool Save(Action<List<AutomationRule>> change)
    {
        bool saved = false;
        try
        {
            ConfigurationService.Instance.Update(cfg => change(cfg.General.AutomationRules ??= []));
            saved = true;
            Message = string.Empty;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"[Automation] Saving the rules failed: {ex.Message}");
            Message = LocalizationService.Translate("The rule could not be saved. The settings file cannot be written.");
        }
        Reload();
        _changed();
        return saved;
    }

    private void Reload()
    {
        Rules.Clear();
        foreach (var rule in ConfigurationService.Instance.GetCurrent().General.AutomationRules ?? [])
            if (rule is not null) Rules.Add(new AutomationRuleRow(this, rule));
        OnPropertyChanged(nameof(HasNoRules));
    }

    internal static string Describe(AutomationRule rule)
    {
        string trigger = LocalizationService.Translate(Triggers.FirstOrDefault(t => t.Type == rule.Trigger).Name ?? rule.Trigger.ToString());
        if (!string.IsNullOrWhiteSpace(rule.TriggerParameter)) trigger += $" ({rule.TriggerParameter})";
        if (rule.Action == AutomationActionType.SleepDgpu)
            return $"{trigger} → {LocalizationService.Translate("Turn off the NVIDIA GPU")}";

        string action = LocalizationService.Translate(Actions.FirstOrDefault(a => a.Type == rule.Action).Name ?? rule.Action.ToString());
        string parameter = rule.ActionParameter ?? string.Empty;
        string value = rule.Action switch
        {
            AutomationActionType.SetRefreshRate => parameter + " Hz",
            AutomationActionType.SetRgbBrightness => parameter + "%",
            _ when parameter.Length > 0 => LocalizationService.Translate(char.ToUpperInvariant(parameter[0]) + parameter[1..]),
            _ => parameter
        };
        return $"{trigger} → {action}: {value}";
    }
}

public sealed class AutomationRuleRow(AutomationRulesViewModel owner, AutomationRule rule)
{
    public string Id { get; } = rule.Id;
    public string Text { get; } = AutomationRulesViewModel.Describe(rule);

    public bool IsEnabled
    {
        get => rule.Enabled;
        set { if (value != rule.Enabled) owner.SetEnabled(this, value); }
    }

    internal bool IsSameAs(AutomationRule other) =>
        rule.Trigger == other.Trigger && rule.Action == other.Action
        && string.Equals(rule.TriggerParameter ?? "", other.TriggerParameter ?? "", StringComparison.OrdinalIgnoreCase)
        && string.Equals(rule.ActionParameter, other.ActionParameter, StringComparison.OrdinalIgnoreCase);
}
