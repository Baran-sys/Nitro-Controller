using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NitroController.Frontend.Services;

/// <summary>
/// A closed WPF dropdown that still has the focus changes its selection when the wheel turns, so
/// scrolling the page after a choice silently changed hardware settings. The page scrolls instead.
/// </summary>
internal static class DropdownWheelGuard
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnWheel));
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox { IsDropDownOpen: false } dropdown) return;
        e.Handled = true;
        if (VisualTreeHelper.GetParent(dropdown) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = dropdown });
    }
}
