using System.Globalization;

namespace NitroController.Core.Automation;

public sealed class AutomationRuleEngine
{
    private readonly object _sync = new();
    private readonly HashSet<string> _activeRuleIds = new(StringComparer.Ordinal);

    public IReadOnlyList<AutomationRule> Evaluate(
        IEnumerable<AutomationRule> rules,
        AutomationContext context,
        bool forceReevaluate = false)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(context);

        List<(AutomationRule Rule, int Index)> triggered = [];

        lock (_sync)
        {
            int index = 0;
            foreach (AutomationRule rule in rules)
            {
                if (rule is null)
                {
                    index++;
                    continue;
                }

                string key = GetRuleKey(rule);

                if (!rule.Enabled)
                {
                    _activeRuleIds.Remove(key);
                    index++;
                    continue;
                }

                bool isMatch = MatchesTrigger(rule, context);
                if (isMatch)
                {
                    bool newlyActive = _activeRuleIds.Add(key);
                    if (forceReevaluate || newlyActive)
                    {
                        triggered.Add((rule, index));
                    }
                }
                else
                {
                    _activeRuleIds.Remove(key);
                }

                index++;
            }
        }

        if (triggered.Count <= 1)
        {
            return triggered.Count == 1 ? [triggered[0].Rule] : [];
        }

        triggered.Sort(static (a, b) =>
        {
            int priorityCompare = b.Rule.Priority.CompareTo(a.Rule.Priority);
            return priorityCompare != 0 ? priorityCompare : a.Index.CompareTo(b.Index);
        });

        AutomationRule[] result = new AutomationRule[triggered.Count];
        for (int i = 0; i < triggered.Count; i++)
        {
            result[i] = triggered[i].Rule;
        }

        return result;
    }

    /// <summary>
    /// Leaves out rules that a rule of higher priority overrules: one that applies right now and changes the same thing.
    /// Without this the rule applied last would win, which is the one with the lowest priority.
    /// Power modes come first, because the fan mode of another rule is saved for the mode that is active then.
    /// </summary>
    public static IReadOnlyList<AutomationRule> WithoutOverruled(
        IReadOnlyList<AutomationRule> triggered, IEnumerable<AutomationRule> rules, AutomationContext context)
    {
        ArgumentNullException.ThrowIfNull(triggered);
        ArgumentNullException.ThrowIfNull(rules);
        if (triggered.Count == 0) return triggered;

        var applying = rules.Where(r => r is { Enabled: true } && MatchesTrigger(r, context)).ToList();
        return triggered.Where(t => !applying.Any(r => r.Action == t.Action && r.Priority > t.Priority))
            .OrderBy(t => t.Action == AutomationActionType.SetPowerMode ? 0 : 1).ToList();
    }

    public void ResetState()
    {
        lock (_sync)
        {
            _activeRuleIds.Clear();
        }
    }

    public static bool MatchesTrigger(AutomationRule rule, AutomationContext context)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(context);

        return rule.Trigger switch
        {
            AutomationTriggerType.AcConnected => context.IsOnAcPower,
            AutomationTriggerType.BatteryPower => !context.IsOnAcPower,
            AutomationTriggerType.ExternalMonitorConnected => context.HasExternalMonitor,
            AutomationTriggerType.TimeWindow => MatchesTimeWindow(rule.TriggerParameter, context.LocalTime),
            AutomationTriggerType.ProcessRunning => MatchesProcessRunning(rule.TriggerParameter, context.RunningProcesses),
            _ => false
        };
    }

    private static bool MatchesTimeWindow(string? parameter, TimeOnly localTime)
    {
        if (string.IsNullOrWhiteSpace(parameter))
        {
            return false;
        }

        string[] parts = parameter.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        if (!TimeOnly.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly start) ||
            !TimeOnly.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly end))
        {
            return false;
        }

        if (start == end)
        {
            return false;
        }

        if (start < end)
        {
            return localTime >= start && localTime < end;
        }

        // Overnight wrap (e.g., 22:00-07:00)
        return localTime >= start || localTime < end;
    }

    private static bool MatchesProcessRunning(string? parameter, IReadOnlyCollection<string>? runningProcesses)
    {
        if (string.IsNullOrWhiteSpace(parameter) || runningProcesses is null || runningProcesses.Count == 0)
        {
            return false;
        }

        string[] targets = parameter.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (targets.Length == 0)
        {
            return false;
        }

        foreach (string rawTarget in targets)
        {
            string normalizedTarget = NormalizeProcessName(rawTarget);
            if (normalizedTarget.Length == 0)
            {
                continue;
            }

            foreach (string process in runningProcesses)
            {
                if (string.IsNullOrWhiteSpace(process))
                {
                    continue;
                }

                string normalizedProcess = NormalizeProcessName(process);
                if (string.Equals(normalizedTarget, normalizedProcess, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeProcessName(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return trimmed;
    }

    private static string GetRuleKey(AutomationRule rule)
    {
        return string.IsNullOrWhiteSpace(rule.Id)
            ? $"{rule.Name}|{rule.Trigger}|{rule.TriggerParameter}|{rule.Action}|{rule.ActionParameter}"
            : rule.Id;
    }
}
