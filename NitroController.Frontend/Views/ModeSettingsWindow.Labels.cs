namespace NitroController.Frontend.Views;

public partial class ModeSettingsWindow : Services.ILocalizedLabels
{
    void Services.ILocalizedLabels.UpdateLabels()
    {
        if (!_drafts.ContainsKey(_selectedModeIndex)) return;
        if (Draft.TauSeconds.HasValue) LabelTau.Text = FormatTau(ReadTauSeconds());
        UpdateGpuThermalTargetLabel();
    }
}
