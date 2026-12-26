using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    public string[] AvailableGlassBackdropStyles { get; } = ["Acrylic", "Mica", "Mica Alt", "Aero Blur"];

    [ObservableProperty]
    private bool _isLightTheme;

    [ObservableProperty]
    private bool _isGlassEffectEnabled;

    [ObservableProperty]
    private string _selectedGlassBackdropStyle = "Acrylic";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GlassOpacityText))]
    private int _glassOpacityPercent = ThemeManager.FixedGlassOpacityPercent;

    public string GlassOpacityText => $"{GlassOpacityPercent}%";

    internal static string GlassBackdropModeToLabel(GlassBackdropMode mode) =>
        mode switch
        {
            GlassBackdropMode.Mica => "Mica",
            GlassBackdropMode.MicaAlt => "Mica Alt",
            GlassBackdropMode.BlurBehind => "Aero Blur",
            _ => "Acrylic"
        };

    partial void OnIsLightThemeChanged(bool value)
    {
        ThemeManager.Apply(value);
        DiagnosticMessage = value ? "Theme: Light" : "Theme: Dark";
    }

    partial void OnIsGlassEffectEnabledChanged(bool value)
    {
        ThemeManager.ApplyGlassEffect(value);
        DiagnosticMessage = value ? "Blur: Enabled" : "Blur: Disabled";
    }

    partial void OnSelectedGlassBackdropStyleChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        var mode = ThemeManager.ParseGlassBackdropMode(value);
        ThemeManager.ApplyGlassBackdropMode(mode);
        DiagnosticMessage = $"Blur Style: {GlassBackdropModeToLabel(mode)}";
    }

    partial void OnGlassOpacityPercentChanged(int value)
    {
        _ = value;
        ThemeManager.ApplyGlassOpacityPercent(ThemeManager.FixedGlassOpacityPercent);
    }
}
