using System.Windows;

namespace NitroController.Frontend.Views;

public partial class LightingSettingsWindow : Window
{
    public LightingSettingsWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 32;
    }
}
