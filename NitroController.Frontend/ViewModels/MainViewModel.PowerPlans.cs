using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

/// <summary>The Windows power plan paired with each performance mode. Without a choice the plan is left alone.</summary>
public partial class MainViewModel
{
    private static ModeTuningConfig TuningForMode(TuningConfig tuning, byte mode) => mode switch
    {
        0x06 => tuning.Eco,
        0x00 => tuning.Quiet,
        0x04 => tuning.Performance,
        0x05 => tuning.Turbo,
        _ => tuning.Balanced
    };

    internal static Guid? PowerPlanForMode(byte mode) =>
        TuningForMode(ConfigurationService.Instance.GetCurrent().Tuning, mode).WindowsPowerPlan;

    /// <summary>First "do not change", then every plan; equal names get a number so that each can be picked.</summary>
    internal static IReadOnlyList<string> PowerPlanChoices(IReadOnlyList<WindowsPowerPlan> plans, Guid? active)
    {
        string? now = plans.FirstOrDefault(p => p.Id == active)?.Name;
        var names = new List<string> { now is null ? LocalizationService.Translate(UiText.KeepPowerPlanEn) : LocalizationService.Format(UiText.KeepPowerPlanNowEn, now) };
        foreach (var plan in plans)
        {
            string name = plan.Name;
            for (int i = 2; names.Contains(name); i++) name = $"{plan.Name} ({i})";
            names.Add(name);
        }
        return names;
    }

    internal async Task SetPowerPlanForModeAsync(byte mode, Guid? plan)
    {
        ConfigurationService.Instance.Update(cfg => TuningForMode(cfg.Tuning, mode).WindowsPowerPlan = plan);
        if (ActivePowerMode != mode || plan is null) return;
        await ApplyPowerPlanForModeAsync(mode);
        // The boost setting is stored in the plan, so the new one needs it too.
        await ApplyCpuBoostForModeAsync(mode);
    }

    private static bool ApplyPowerPlanForMode(byte mode)
    {
        if (PowerPlanForMode(mode) is not { } plan) return true;
        bool applied = WindowsPowerPlans.Activate(plan);
        if (!applied) AppLogger.Log($"Windows power plan {plan} could not be selected; the active plan stays.");
        return applied;
    }

    private async Task ApplyPowerPlanForModeAsync(byte mode)
    {
        if (PowerPlanForMode(mode) is null) return;
        if (!await Task.Run(() => ApplyPowerPlanForMode(mode))) DiagnosticMessage = UiText.PowerPlanFailedEn;
    }
}
