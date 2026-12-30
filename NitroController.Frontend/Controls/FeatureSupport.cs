using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.Controls;

/// <summary>
/// The one look for a feature the laptop does not have: visible, dimmed, not clickable, and with a tooltip that says
/// why. Bind <c>IsSupported</c> on the control, and <c>Reason</c> when there is more to say than "not supported".
/// </summary>
public static class FeatureSupport
{
    public const string DefaultReason = "This laptop does not support this feature.";

    public static readonly DependencyProperty IsSupportedProperty = DependencyProperty.RegisterAttached(
        "IsSupported", typeof(bool), typeof(FeatureSupport), new PropertyMetadata(true, OnChanged));
    public static readonly DependencyProperty ReasonProperty = DependencyProperty.RegisterAttached(
        "Reason", typeof(string), typeof(FeatureSupport), new PropertyMetadata(null, OnChanged));

    /// <summary>Set to 1 on a control whose own style already dims it when it is disabled.</summary>
    public static readonly DependencyProperty DimmedOpacityProperty = DependencyProperty.RegisterAttached(
        "DimmedOpacity", typeof(double), typeof(FeatureSupport), new PropertyMetadata(0.5));

    // The tooltip of the feature itself, in English, while the reason is shown in its place.
    private static readonly DependencyProperty OwnToolTipProperty = DependencyProperty.RegisterAttached(
        "OwnToolTip", typeof(object), typeof(FeatureSupport), new PropertyMetadata(null));
    private static readonly DependencyProperty IsDimmedProperty = DependencyProperty.RegisterAttached(
        "IsDimmed", typeof(bool), typeof(FeatureSupport), new PropertyMetadata(false));

    public static bool GetIsSupported(DependencyObject element) => (bool)element.GetValue(IsSupportedProperty);
    public static void SetIsSupported(DependencyObject element, bool value) => element.SetValue(IsSupportedProperty, value);
    public static string? GetReason(DependencyObject element) => (string?)element.GetValue(ReasonProperty);
    public static void SetReason(DependencyObject element, string? value) => element.SetValue(ReasonProperty, value);

    public static double GetDimmedOpacity(DependencyObject element) => (double)element.GetValue(DimmedOpacityProperty);
    public static void SetDimmedOpacity(DependencyObject element, double value) => element.SetValue(DimmedOpacityProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not FrameworkElement element) return;
        // The tooltip attribute can come after this one in the XAML, so wait until the element is complete.
        if (element.IsInitialized) Update(element);
        else
        {
            element.Initialized -= Element_Initialized;
            element.Initialized += Element_Initialized;
        }
    }

    private static void Element_Initialized(object? sender, EventArgs e)
    {
        var element = (FrameworkElement)sender!;
        element.Initialized -= Element_Initialized;
        Update(element);
    }

    private static void Update(FrameworkElement element)
    {
        bool dimmed = (bool)element.GetValue(IsDimmedProperty);
        // A control with its own IsEnabled binding covers support there; a local value would remove that binding.
        bool ownsIsEnabled = !BindingOperations.IsDataBound(element, UIElement.IsEnabledProperty);
        if (GetIsSupported(element))
        {
            if (!dimmed) return;
            element.SetValue(IsDimmedProperty, false);
            element.ToolTip = element.GetValue(OwnToolTipProperty);
            element.ClearValue(OwnToolTipProperty);
            element.ClearValue(UIElement.OpacityProperty);
            if (ownsIsEnabled) element.ClearValue(UIElement.IsEnabledProperty);
            LocalizationService.LocalizeToolTip(element);
            return;
        }

        if (!dimmed)
        {
            element.SetValue(IsDimmedProperty, true);
            element.SetValue(OwnToolTipProperty, LocalizationService.Original(element, FrameworkElement.ToolTipProperty));
            element.Opacity = GetDimmedOpacity(element);
            if (ownsIsEnabled) element.IsEnabled = false;
            ToolTipService.SetShowOnDisabled(element, true);
        }
        element.ToolTip = GetReason(element) ?? DefaultReason;
        LocalizationService.LocalizeToolTip(element);
    }
}
