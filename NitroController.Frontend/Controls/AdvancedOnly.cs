using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace NitroController.Frontend.Controls;

/// <summary>Whether "Show Advanced Settings" is on. Open windows follow a change at once.</summary>
public sealed class AdvancedSettings : INotifyPropertyChanged
{
    public static AdvancedSettings Current { get; } = new();

    private bool _show = Core.Configuration.ConfigurationService.Instance.GetCurrent().General.ShowAdvancedSettings;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Show
    {
        get => _show;
        set
        {
            if (_show == value) return;
            _show = value;
            var config = Core.Configuration.ConfigurationService.Instance;
            if (config.GetCurrent().General.ShowAdvancedSettings != value)
                config.Update(cfg => cfg.General.ShowAdvancedSettings = value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public Visibility Visibility => _show ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HintVisibility => _show ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// Holds settings listed only while "Show Advanced Settings" is on. Being a separate host, it leaves the
/// visibility the setting itself uses for "not supported here" alone; hidden settings keep working.
/// </summary>
public sealed class AdvancedOnly : Decorator
{
    public AdvancedOnly() =>
        SetBinding(VisibilityProperty, new Binding(nameof(AdvancedSettings.Visibility)) { Source = AdvancedSettings.Current, Mode = BindingMode.OneWay });
}
