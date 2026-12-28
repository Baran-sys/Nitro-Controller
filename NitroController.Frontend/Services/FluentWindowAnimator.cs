using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NitroController.Frontend.Services;

/// <summary>
/// Shared Windows 11 Fluent enter/exit animation helper used by MediaFlyoutWindow,
/// ModeToastWindow (in lockstep with OsdCompositionBackdrop), and Main/Tool windows.
/// </summary>
internal static class FluentWindowAnimator
{
    private sealed class ActiveFrameAnimation
    {
        public EventHandler? Handler;
        public void Cancel()
        {
            if (Handler is not null)
            {
                CompositionTarget.Rendering -= Handler;
                Handler = null;
            }
        }
    }

    private static readonly Dictionary<object, ActiveFrameAnimation> ActiveAnimations = new();

    /// <summary>Windows has a setting to turn animations off; every window then jumps to its final state.</summary>
    private static double Duration(int milliseconds) => SystemParameters.ClientAreaAnimation ? milliseconds : 1.0;

    public static void Cancel(object key)
    {
        if (ActiveAnimations.Remove(key, out var anim))
            anim.Cancel();
    }

    /// <summary>
    /// Runs a display-synced ease-out entrance animation simultaneously on a WPF element
    /// (opacity + translate + scale) and its underlying <see cref="OsdCompositionBackdrop"/>.
    /// </summary>
    public static void AnimateOverlayEnter(
        FrameworkElement element,
        OsdCompositionBackdrop? backdrop,
        double dpiScale,
        double fromOffsetXDips,
        double fromOffsetYDips,
        double fromScale = 0.96,
        int durationMs = 210,
        Action? onCompleted = null)
    {
        Cancel(element);
        var (scaleTx, translateTx) = EnsureTransformGroup(element);
        element.BeginAnimation(UIElement.OpacityProperty, null);

        double duration = Duration(durationMs);
        var sw = Stopwatch.StartNew();
        var active = new ActiveFrameAnimation();
        ActiveAnimations[element] = active;

        void Apply(double eased)
        {
            double opacity = eased;
            double offsetX = fromOffsetXDips * (1.0 - eased);
            double offsetY = fromOffsetYDips * (1.0 - eased);
            double scale = fromScale + (1.0 - fromScale) * eased;

            element.Opacity = opacity;
            translateTx.X = offsetX;
            translateTx.Y = offsetY;
            scaleTx.ScaleX = scale;
            scaleTx.ScaleY = scale;

            backdrop?.SetPresentation(
                (float)opacity,
                (float)(offsetX * dpiScale),
                (float)(offsetY * dpiScale),
                (float)scale);
        }

        Apply(0.0);

        active.Handler = (_, _) =>
        {
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / duration, 0.0, 1.0);
            double eased = EaseOutCubic(t);
            Apply(eased);

            if (t >= 1.0)
            {
                Cancel(element);
                onCompleted?.Invoke();
            }
        };
        CompositionTarget.Rendering += active.Handler;
    }

    /// <summary>
    /// Runs a display-synced ease-in exit animation simultaneously on a WPF element
    /// and its underlying <see cref="OsdCompositionBackdrop"/>, then invokes <paramref name="onCompleted"/>.
    /// </summary>
    public static void AnimateOverlayExit(
        FrameworkElement element,
        OsdCompositionBackdrop? backdrop,
        double dpiScale,
        double toOffsetXDips,
        double toOffsetYDips,
        double toScale = 0.965,
        int durationMs = 165,
        Action? onCompleted = null)
    {
        Cancel(element);
        var (scaleTx, translateTx) = EnsureTransformGroup(element);
        element.BeginAnimation(UIElement.OpacityProperty, null);

        double startOpacity = Math.Clamp(element.Opacity, 0.0, 1.0);
        if (startOpacity <= 0.01)
        {
            backdrop?.SetPresentation(0f);
            onCompleted?.Invoke();
            return;
        }

        double duration = Duration(durationMs);
        var sw = Stopwatch.StartNew();
        var active = new ActiveFrameAnimation();
        ActiveAnimations[element] = active;

        active.Handler = (_, _) =>
        {
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / duration, 0.0, 1.0);
            double eased = EaseInCubic(t);
            double opacity = startOpacity * (1.0 - eased);
            double offsetX = toOffsetXDips * eased;
            double offsetY = toOffsetYDips * eased;
            double scale = 1.0 + (toScale - 1.0) * eased;

            element.Opacity = opacity;
            translateTx.X = offsetX;
            translateTx.Y = offsetY;
            scaleTx.ScaleX = scale;
            scaleTx.ScaleY = scale;

            backdrop?.SetPresentation(
                (float)opacity,
                (float)(offsetX * dpiScale),
                (float)(offsetY * dpiScale),
                (float)scale);

            if (t >= 1.0)
            {
                Cancel(element);
                onCompleted?.Invoke();
            }
        };
        CompositionTarget.Rendering += active.Handler;
    }

    /// <summary>
    /// Resets an overlay element and its DirectComposition backdrop to full resting state (no animation).
    /// </summary>
    public static void ResetOverlayToRest(FrameworkElement element, OsdCompositionBackdrop? backdrop)
    {
        Cancel(element);
        var (scaleTx, translateTx) = EnsureTransformGroup(element);
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1.0;
        translateTx.X = 0;
        translateTx.Y = 0;
        scaleTx.ScaleX = 1.0;
        scaleTx.ScaleY = 1.0;
        backdrop?.SetPresentation(1f, 0f, 0f, 1f);
    }

    /// <summary>
    /// Prepares a window's root content at opacity 0 + initial slide/scale BEFORE calling Show()
    /// so WPF never renders a 1-frame full-opacity flash before AnimateWindowEnter starts.
    /// </summary>
    public static void PrepareWindowEnter(Window window, double fromOffsetYDips = 14.0, double fromScale = 0.975)
    {
        Cancel(window);
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1.0;

        if (window.Content is FrameworkElement root)
        {
            root.BeginAnimation(UIElement.OpacityProperty, null);
            var (scaleTx, translateTx) = EnsureTransformGroup(root);
            translateTx.BeginAnimation(TranslateTransform.YProperty, null);
            scaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, null);

            root.Opacity = 0.0;
            translateTx.Y = fromOffsetYDips;
            scaleTx.ScaleX = fromScale;
            scaleTx.ScaleY = fromScale;
        }
    }

    /// <summary>
    /// Smooth Windows 11 Fluent entrance for MainWindow and secondary tool windows.
    /// Animates root content opacity + translate/scale WITHOUT modifying Window.Opacity on
    /// WindowChrome windows (avoiding WS_EX_LAYERED toggles that cause DWM to flash the accent border).
    /// </summary>
    public static void AnimateWindowEnter(Window window, double fromOffsetYDips = 14.0, double fromScale = 0.975, int durationMs = 200)
    {
        Cancel(window);
        WindowSystemShadow.SuppressBorderNow(window);
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1.0;

        if (window.Content is FrameworkElement root)
        {
            root.BeginAnimation(UIElement.OpacityProperty, null);
            var (scaleTx, translateTx) = EnsureTransformGroup(root);
            translateTx.BeginAnimation(TranslateTransform.YProperty, null);
            scaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, null);

            double duration = Duration(durationMs);
            var sw = Stopwatch.StartNew();
            var active = new ActiveFrameAnimation();
            ActiveAnimations[window] = active;

            root.Opacity = 0.0;
            translateTx.Y = fromOffsetYDips;
            scaleTx.ScaleX = fromScale;
            scaleTx.ScaleY = fromScale;

            active.Handler = (_, _) =>
            {
                WindowSystemShadow.SuppressBorderNow(window);
                double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / duration, 0.0, 1.0);
                double eased = EaseOutCubic(t);
                root.Opacity = eased;
                translateTx.Y = fromOffsetYDips * (1.0 - eased);
                double s = fromScale + (1.0 - fromScale) * eased;
                scaleTx.ScaleX = s;
                scaleTx.ScaleY = s;

                if (t >= 1.0)
                {
                    Cancel(window);
                    root.Opacity = 1.0;
                    translateTx.Y = 0;
                    scaleTx.ScaleX = 1.0;
                    scaleTx.ScaleY = 1.0;
                }
            };
            CompositionTarget.Rendering += active.Handler;
        }
    }

    /// <summary>
    /// Smooth Windows 11 Fluent exit for MainWindow / tool windows before hiding.
    /// Keeps Window.Opacity at 1.0 so DWM never toggles WS_EX_LAYERED or flashes a colored border.
    /// </summary>
    public static void AnimateWindowExit(Window window, Action onCompleted, double toOffsetYDips = 10.0, double toScale = 0.98, int durationMs = 140)
    {
        Cancel(window);
        if (!window.IsVisible)
        {
            onCompleted();
            return;
        }

        WindowSystemShadow.SuppressBorderNow(window);

        if (window.Content is not FrameworkElement root)
        {
            onCompleted();
            return;
        }

        double duration = Duration(durationMs);
        var sw = Stopwatch.StartNew();
        var active = new ActiveFrameAnimation();
        ActiveAnimations[window] = active;

        root.BeginAnimation(UIElement.OpacityProperty, null);
        double startOpacity = Math.Clamp(root.Opacity, 0.0, 1.0);
        if (startOpacity <= 0.01) startOpacity = 1.0;

        var (scaleTx, translateTx) = EnsureTransformGroup(root);
        translateTx.BeginAnimation(TranslateTransform.YProperty, null);
        scaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        active.Handler = (_, _) =>
        {
            WindowSystemShadow.SuppressBorderNow(window);
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / duration, 0.0, 1.0);
            double eased = EaseInCubic(t);
            root.Opacity = startOpacity * (1.0 - eased);
            translateTx.Y = toOffsetYDips * eased;
            double s = 1.0 + (toScale - 1.0) * eased;
            scaleTx.ScaleX = s;
            scaleTx.ScaleY = s;

            if (t >= 1.0)
            {
                Cancel(window);
                onCompleted();
                // Restore clean resting transforms for the next Show()
                root.Opacity = 1.0;
                translateTx.Y = 0;
                scaleTx.ScaleX = 1.0;
                scaleTx.ScaleY = 1.0;
            }
        };
        CompositionTarget.Rendering += active.Handler;
    }

    private static (ScaleTransform Scale, TranslateTransform Translate) EnsureTransformGroup(FrameworkElement element)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        if (element.RenderTransform is TransformGroup tg &&
            tg.Children.Count >= 2 &&
            tg.Children[0] is ScaleTransform existingScale &&
            tg.Children[1] is TranslateTransform existingTranslate)
        {
            return (existingScale, existingTranslate);
        }

        var scale = new ScaleTransform(1.0, 1.0);
        var translate = new TranslateTransform(0.0, 0.0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        element.RenderTransform = group;
        return (scale, translate);
    }

    private static double EaseOutCubic(double t)
    {
        double inv = 1.0 - t;
        return 1.0 - inv * inv * inv;
    }

    private static double EaseInCubic(double t) => t * t * t;
}
