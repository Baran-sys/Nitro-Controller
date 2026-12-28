using System;
using System.Linq;
using System.Text.Json;
using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Frontend.Views;

public partial class FanCurveWindow : IUnsavedEdits
{
    private (int Cpu, int Gpu, bool SyncAll) _savedGeneralSettings;

    // A hidden window is closed after a minute to save memory. Closing this one also cancels a running calibration.
    bool IUnsavedEdits.HasUnsavedEdits =>
        _calibrationCts != null || _testCurveActive || _applying
        || (IsLoaded && Vm != null && GeneralSettings() != _savedGeneralSettings)
        || _drafts.Any(draft => DiffersFromSaved(draft.Value, Vm?.LoadFanProfile(draft.Key)
            ?? FanCurveProfile.CreateDefault(draft.Key)));

    private (int Cpu, int Gpu, bool SyncAll) GeneralSettings() =>
        ((int)Math.Round(HardOverrideCpuRow.Value), (int)Math.Round(HardOverrideGpuRow.Value), SyncAllModesRow.IsChecked == true);

    private void MarkGeneralSettingsSaved() => _savedGeneralSettings = GeneralSettings();

    /// <summary>The lowest speed is filled in from the calibration when a draft is made, so alone it is no edit.</summary>
    internal static bool DiffersFromSaved(FanCurveProfile draft, FanCurveProfile saved)
    {
        FanCurveProfile compared = draft.Copy();
        compared.MinRpmFloor = saved.MinRpmFloor;
        return JsonSerializer.Serialize(compared) != JsonSerializer.Serialize(saved);
    }
}
