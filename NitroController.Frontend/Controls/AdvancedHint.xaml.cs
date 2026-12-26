using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace NitroController.Frontend.Controls;

/// <summary>Tells that a window has hidden settings and shows them on request; gone once they are shown.</summary>
public partial class AdvancedHint : UserControl
{
    public AdvancedHint()
    {
        InitializeComponent();
        SetBinding(VisibilityProperty, new Binding(nameof(AdvancedSettings.HintVisibility)) { Source = AdvancedSettings.Current, Mode = BindingMode.OneWay });
    }

    private void Show_Click(object sender, RoutedEventArgs e) => AdvancedSettings.Current.Show = true;
}
