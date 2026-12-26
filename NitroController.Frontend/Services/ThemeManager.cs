using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using NitroController.Core.Configuration;

namespace NitroController.Frontend.Services;

public static class ThemeManager
{
    public static bool IsLightTheme { get; private set; }
    public static bool IsGlassEffectEnabled { get; private set; }
    public static GlassBackdropMode GlassBackdropMode { get; private set; } = GlassBackdropMode.Acrylic;
    public const int FixedGlassOpacityPercent = 5;
    public static int GlassOpacityPercent { get; private set; } = FixedGlassOpacityPercent;
    private static bool _systemAccentHooked;

    public static GlassBackdropMode ParseGlassBackdropMode(string? value) =>
        value?.Trim() switch
        {
            "Mica" => GlassBackdropMode.Mica,
            "MicaAlt" or "Mica Alt" => GlassBackdropMode.MicaAlt,
            "BlurBehind" or "Blur" or "Aero Blur" => GlassBackdropMode.BlurBehind,
            _ => GlassBackdropMode.Acrylic
        };

    public static string FormatGlassBackdropMode(GlassBackdropMode mode) =>
        mode switch
        {
            GlassBackdropMode.Mica => "Mica",
            GlassBackdropMode.MicaAlt => "MicaAlt",
            GlassBackdropMode.BlurBehind => "BlurBehind",
            _ => "Acrylic"
        };

    private static readonly IReadOnlyDictionary<string, (Color Dark, Color Light)> Palette =
        new Dictionary<string, (Color, Color)>
        {
            ["WindowBgColor"] = (Parse("#1C1C1C"), Parse("#F5F6F8")),
            ["CardBgColor"] = (Parse("#1C1C1C"), Parse("#FFFFFF")),
            ["ButtonMainColor"] = (Parse("#2E2E2E"), Parse("#FFFFFF")),
            ["ButtonSecondColor"] = (Parse("#242424"), Parse("#EEF0F3")),
            ["ButtonHoverColor"] = (Parse("#383838"), Parse("#E2E6EB")),
            ["BorderMainColor"] = (Parse("#373737"), Parse("#B9C0C9")),
            ["BorderSecondColor"] = (Parse("#2A2A2A"), Parse("#D8DDE3")),
            ["TextPrimaryColor"] = (Parse("#F0F0F0"), Parse("#17191C")),
            ["IconForegroundColor"] = (Parse("#FFFFFF"), Parse("#000000")),
            ["TextSecondaryColor"] = (Parse("#A8A8A8"), Parse("#535B66")),
            ["TextMutedColor"] = (Parse("#787878"), Parse("#747E8A")),
            ["TextOnAccentColor"] = (Parse("#FFFFFF"), Parse("#17191C")),
            ["ControlTrackColor"] = (Parse("#282B32"), Parse("#DDE1E6")),
            ["DisabledControlColor"] = (Parse("#3A3A3A"), Parse("#C5CAD1")),
            ["ControlTrackFillColor"] = (Parse("#4A5260"), Parse("#98A3B0")),
            ["ControlThumbColor"] = (Parse("#5C6576"), Parse("#FFFFFF")),
            ["ControlThumbHoverColor"] = (Parse("#758197"), Parse("#F7F9FB")),
            ["ControlThumbPressedColor"] = (Parse("#8B97AF"), Parse("#E9EDF2")),
            ["ControlSelectedColor"] = (Parse("#333742"), Parse("#DCEEFF")),
            ["ControlSelectedBorderColor"] = (Parse("#505766"), Parse("#78BDF0")),
            ["ControlFocusedBorderColor"] = (Parse("#4E5564"), Parse("#65ADE5")),
            ["ControlActiveColor"] = (Parse("#3E4450"), Parse("#D7E9F7")),
            ["ControlThumbBorderColor"] = (Parse("#EAEFF5"), Parse("#66717E")),
            ["ToastSurfaceColor"] = (Parse("#F01D1D1F"), Parse("#F2F9F9FA")),
            ["ToastBorderColor"] = (Parse("#1AFFFFFF"), Parse("#16000000")),
            ["ToastTrackColor"] = (Parse("#34FFFFFF"), Parse("#22000000")),
            ["PopupSurfaceColor"] = (Parse("#1C1C1C"), Parse("#F5F6F8")),
            ["PopupItemHoverColor"] = (Parse("#383838"), Parse("#E2E6EB")),
            ["PopupItemSelectedColor"] = (Parse("#333742"), Parse("#DCEEFF")),
            ["WarningSurfaceColor"] = (Parse("#2A1810"), Parse("#FFF4E8")),
            ["WarningSurfaceSubtleColor"] = (Parse("#251A10"), Parse("#FFF8EF")),
            ["WarningTextColor"] = (Parse("#F5B041"), Parse("#8A4500")),
            ["SuccessSurfaceColor"] = (Parse("#142618"), Parse("#EAF8EF")),
            ["SuccessTextColor"] = (Parse("#82E0AA"), Parse("#176B38")),
            ["PlaceholderTextColor"] = (Parse("#8F8F8F"), Parse("#69727D"))
        };

    public static bool LoadAndApply()
    {
        var isLight = false;
        var glass = false;
        var backdropMode = GlassBackdropMode.Acrylic;
        try
        {
            var gen = ConfigurationService.Instance.GetCurrent().General;
            isLight = gen.LightTheme;
            glass = gen.GlassEffect;
            backdropMode = ParseGlassBackdropMode(gen.GlassBackdropStyle);
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        IsGlassEffectEnabled = glass;
        GlassBackdropMode = backdropMode;
        GlassOpacityPercent = FixedGlassOpacityPercent;
        EnsureSystemAccentHook();
        Apply(isLight, persist: false);
        return isLight;
    }

    private static void EnsureSystemAccentHook()
    {
        if (_systemAccentHooked) return;
        _systemAccentHooked = true;
        try
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
                {
                    Application.Current?.Dispatcher?.BeginInvoke(RefreshWindowsAccent);
                }
            };
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    /// <summary>
    /// Reads the live Windows system accent color (AccentPalette Light2 for Dark mode, Dark1 for Light mode)
    /// and applies it to toasts, selected buttons, and other highlighted controls.
    /// </summary>
    public static void RefreshWindowsAccent()
    {
        if (Application.Current is null) return;
        var accent = ReadWindowsAccentColor(IsLightTheme);
        var fg = GetContrastingForeground(accent);
        Application.Current.Resources["WindowsAccentColor"] = accent;
        Application.Current.Resources["WindowsAccentForegroundColor"] = fg;
        SetBrush("WindowsAccentBrush", accent);
        SetBrush("WindowsAccentForegroundBrush", fg);

        var subtle = Color.FromArgb(0x20, accent.R, accent.G, accent.B);
        Application.Current.Resources["AccentColor"] = accent;
        Application.Current.Resources["AccentSubtleColor"] = subtle;
        SetBrush("AccentBrush", accent);
        SetBrush("AccentSubtleBrush", subtle);

        // Dark theme selections are neutral gray; light theme and glass selections carry an accent tint.
        if (IsLightTheme)
        {
            SetBrush("ControlSelectedBrush", TintWhite(accent, 0.18));
            SetBrush("ControlSelectedBorderBrush", TintWhite(accent, 0.55));
            SetBrush("ControlFocusedBorderBrush", TintWhite(accent, 0.70));
            SetBrush("ControlActiveBrush", TintWhite(accent, 0.20));
        }
        if (IsGlassEffectEnabled)
        {
            SetBrush("PopupItemSelectedBrush", Color.FromArgb(0x45, accent.R, accent.G, accent.B));
            SetBrush("SelectedTileGradientBrush", BuildGlassSelectedTileBrush(
                IsLightTheme ? accent : ReadWindowsAccentColor(IsLightTheme, paletteIndex: 3), IsLightTheme));
        }
        else if (IsLightTheme)
        {
            SetBrush("PopupItemSelectedBrush", TintWhite(accent, 0.18));
            SetBrush("SelectedTileGradientBrush", TintWhite(accent, 0.12));
        }
    }

    /// <summary>Fill of a selected button in glass mode: the accent colour, darker towards the bottom.</summary>
    internal static Brush BuildGlassSelectedTileBrush(Color accent, bool isLight)
    {
        Color Shade(byte alpha, double factor) => Color.FromArgb(
            alpha, (byte)(accent.R * factor), (byte)(accent.G * factor), (byte)(accent.B * factor));
        return new LinearGradientBrush(
            isLight ? Shade(70, 1.0) : Shade(130, 0.9),
            isLight ? Shade(100, 1.0) : Shade(120, 0.55),
            new Point(0, 0), new Point(0, 1));
    }

    private static Color TintWhite(Color color, double amount) => Color.FromRgb(
        (byte)Math.Round(255 + (color.R - 255) * amount),
        (byte)Math.Round(255 + (color.G - 255) * amount),
        (byte)Math.Round(255 + (color.B - 255) * amount));

    /// <summary>Current Windows accent palette; tests replace it to simulate another Windows color.</summary>
    internal static Func<byte[]?> AccentPaletteReader { get; set; } = () =>
    {
        using var accentKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
        return accentKey?.GetValue("AccentPalette") as byte[];
    };

    private static Color ReadWindowsAccentColor(bool isLight, int? paletteIndex = null)
    {
        try
        {
            if (AccentPaletteReader() is { Length: >= 28 } palette)
            {
                // WinUI 3 AccentPalette layout (4 bytes RGBA each):
                // [0]=Light3, [1]=Light2 (Win11 Dark accent), [2]=Light1, [3]=Base, [4]=Dark1 (Win11 Light accent), [5]=Dark2
                int idx = paletteIndex ?? (isLight ? 4 : 1);
                int offset = idx * 4;
                return Color.FromArgb(255, palette[offset], palette[offset + 1], palette[offset + 2]);
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        try
        {
            using var dwmKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (dwmKey?.GetValue("AccentColor") is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return AdjustAccentForTheme(Color.FromRgb(r, g, b), isLight);
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        try
        {
            return AdjustAccentForTheme(SystemParameters.WindowGlassColor, isLight);
        }
        catch
        {
            return isLight ? Parse("#005FB8") : Parse("#60CDFF");
        }
    }

    private static Color AdjustAccentForTheme(Color baseColor, bool isLight)
    {
        double lum = (0.299 * baseColor.R + 0.587 * baseColor.G + 0.114 * baseColor.B) / 255.0;
        if (!isLight && lum < 0.42)
        {
            // Lighten dark accents so they stay crisp on dark OSD surfaces (just like WinUI 3 Light2).
            double lift = 0.35;
            return Color.FromRgb(
                (byte)Math.Clamp(baseColor.R + (255 - baseColor.R) * lift, 0, 255),
                (byte)Math.Clamp(baseColor.G + (255 - baseColor.G) * lift, 0, 255),
                (byte)Math.Clamp(baseColor.B + (255 - baseColor.B) * lift, 0, 255));
        }
        if (isLight && lum > 0.65)
        {
            // Darken very bright accents so they stay crisp on light OSD surfaces.
            double factor = 0.72;
            return Color.FromRgb(
                (byte)Math.Clamp(baseColor.R * factor, 0, 255),
                (byte)Math.Clamp(baseColor.G * factor, 0, 255),
                (byte)Math.Clamp(baseColor.B * factor, 0, 255));
        }
        return Color.FromRgb(baseColor.R, baseColor.G, baseColor.B);
    }

    private static Color GetContrastingForeground(Color bg)
    {
        double lum = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return lum > 0.55 ? Color.FromRgb(0x14, 0x14, 0x14) : Color.FromRgb(0xFF, 0xFF, 0xFF);
    }

    public static void ApplyGlassEffect(bool enabled, bool persist = true)
    {
        IsGlassEffectEnabled = enabled;
        Apply(IsLightTheme, persist: false);

        if (persist)
        {
            try
            {
                ConfigurationService.Instance.Update(cfg => cfg.General.GlassEffect = enabled);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }

    public static void ApplyGlassBackdropMode(GlassBackdropMode mode, bool persist = true)
    {
        GlassBackdropMode = mode;
        if (IsGlassEffectEnabled)
            Apply(IsLightTheme, persist: false);

        if (persist)
        {
            try
            {
                string serialized = FormatGlassBackdropMode(mode);
                ConfigurationService.Instance.Update(cfg => cfg.General.GlassBackdropStyle = serialized);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }

    public static void ApplyGlassOpacityPercent(int opacityPercent, bool persist = true)
    {
        _ = opacityPercent;
        GlassOpacityPercent = FixedGlassOpacityPercent;
        if (IsGlassEffectEnabled)
            Apply(IsLightTheme, persist: false);

        if (persist)
        {
            try
            {
                ConfigurationService.Instance.Update(cfg => cfg.General.GlassOpacityPercent = FixedGlassOpacityPercent);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }

    public static void Apply(bool isLight, bool persist = true)
    {
        IsLightTheme = isLight;
        TrayIconManager.ApplyMenuTheme(isLight);
        if (Application.Current is not null)
        {
            foreach (var (key, colors) in Palette)
            {
                var color = isLight ? colors.Light : colors.Dark;
                Application.Current.Resources[key] = color;
                SetBrush(key.Replace("Color", "Brush", StringComparison.Ordinal), color);
            }

            if (IsGlassEffectEnabled)
            {
                // Scale surface alpha proportionally to user's GlassOpacityPercent (default 35 -> scale 1.0).
                double opacityScale = Math.Clamp(GlassOpacityPercent / 35.0, 0.25, 2.2);
                byte ScaleAlpha(byte baseAlpha, byte min = 0x0A, byte max = 0xD8) =>
                    (byte)Math.Clamp((int)Math.Round(baseAlpha * opacityScale), min, max);

                // Deep dark obsidian smoked glass for Dark Mode; rich frosted translucent for Light Mode.
                // Low opacity on the window background lets the DWM blur shine through strongly
                // without washing out into milky white/gray.
                var glassWindowBg = isLight
                    ? Color.FromArgb(ScaleAlpha(0x20, 0x08, 0x80), 0xF5, 0xF6, 0xF8)
                    : Color.FromArgb(0x00, 0x00, 0x00, 0x00);
                var glassCardBg = isLight
                    ? Color.FromArgb(ScaleAlpha(0x38, 0x14, 0xA8), 0xFF, 0xFF, 0xFF)
                    : Color.FromArgb(ScaleAlpha(0x22, 0x0C, 0x90), 0x08, 0x09, 0x0C);

                Application.Current.Resources["WindowBgColor"] = glassWindowBg;
                SetBrush("WindowBgBrush", glassWindowBg);

                Application.Current.Resources["CardBgColor"] = glassCardBg;
                SetBrush("CardBgBrush", glassCardBg);

                Brush glassWindowBorder = Brushes.Transparent;

                // Polished smoked glass buttons with top specular sheen and dark crystal depth
                Brush glassButtonRaised = isLight
                    ? new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(160, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(110, 240, 242, 246), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1))
                    : new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(40, 36, 40, 50), 0.0), // Top specular frosted reflection
                            new GradientStop(Color.FromArgb(50, 12, 13, 18), 1.0)  // Deep dark obsidian glass body
                        },
                        new Point(0, 0), new Point(0, 1));

                Brush glassButtonRaisedBorder = isLight
                    ? new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(90, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(40, 0, 0, 0), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1))
                    : new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(85, 255, 255, 255), 0.0), // Glass bevel top highlight
                            new GradientStop(Color.FromArgb(20, 255, 255, 255), 1.0)  // Glass bevel bottom reflection
                        },
                        new Point(0, 0), new Point(0, 1));

                Brush glassButtonHover = isLight
                    ? new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(220, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(170, 245, 247, 250), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1))
                    : new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(85, 50, 56, 70), 0.0),
                            new GradientStop(Color.FromArgb(90, 18, 20, 26), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1));

                var glassButtonSecond = isLight ? Parse("#55FFFFFF") : Parse("#300A0B10");
                var glassButtonMain = isLight ? Parse("#70FFFFFF") : Parse("#2414151C");

                Application.Current.Resources["ButtonMainColor"] = glassButtonMain;
                SetBrush("ButtonMainBrush", glassButtonMain);

                Application.Current.Resources["ButtonSecondColor"] = glassButtonSecond;
                SetBrush("ButtonSecondBrush", glassButtonSecond);

                var glassBorderMain = isLight ? Parse("#30000000") : Parse("#24FFFFFF");
                var glassBorderSecond = isLight ? Parse("#18000000") : Parse("#14FFFFFF");

                Application.Current.Resources["BorderMainColor"] = glassBorderMain;
                SetBrush("BorderMainBrush", glassBorderMain);

                Application.Current.Resources["BorderSecondColor"] = glassBorderSecond;
                SetBrush("BorderSecondBrush", glassBorderSecond);

                var glassPopupSurface = isLight
                    ? Color.FromArgb(ScaleAlpha(0x38, 0x16, 0xA8), 0xF5, 0xF6, 0xF8)
                    : Color.FromArgb(ScaleAlpha(0x24, 0x0E, 0x90), 0x08, 0x09, 0x0C);
                var glassPopupItemHover = isLight ? Parse("#30000000") : Parse("#24FFFFFF");
                Brush glassToastSurface = isLight
                    ? new SolidColorBrush(Color.FromArgb(ScaleAlpha(0x28, 0x10, 0x70), 0xF5, 0xF6, 0xF8))
                    : new SolidColorBrush(Color.FromArgb(ScaleAlpha(0x18, 0x08, 0x58), 0x10, 0x10, 0x14));
                Brush glassToastBorder = isLight
                    ? new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(140, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(40, 0, 0, 0), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1))
                    : new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(72, 255, 255, 255), 0.0),
                            new GradientStop(Color.FromArgb(22, 255, 255, 255), 1.0)
                        },
                        new Point(0, 0), new Point(0, 1));

                Application.Current.Resources["PopupSurfaceColor"] = glassPopupSurface;
                SetBrush("PopupSurfaceBrush", glassPopupSurface);
                SetBrush("PopupItemHoverBrush", glassPopupItemHover);

                Application.Current.Resources["ToastSurfaceColor"] = isLight ? Parse("#E4F7F9FC") : Parse("#D014161D");
                SetBrush("ToastSurfaceBrush", glassToastSurface);
                SetBrush("ToastBorderBrush", glassToastBorder);
                SetBrush("ToastTrackBrush", isLight ? Parse("#28000000") : Parse("#32FFFFFF"));

                SetBrush("ButtonHoverBrush", glassButtonHover);
                SetBrush("ButtonRaisedBgBrush", glassButtonRaised);
                SetBrush("ButtonRaisedBorderBrush", glassButtonRaisedBorder);
                SetBrush("WindowBorderBrush", glassWindowBorder);
            }
            else
            {
                var opaqueBorder = isLight ? Parse("#F5F6F8") : Parse("#1C1C1C");
                Application.Current.Resources["WindowBorderColor"] = opaqueBorder;
                SetBrush("WindowBorderBrush", opaqueBorder);

                var opaqueBorderMain = isLight ? Palette["BorderMainColor"].Light : Palette["BorderMainColor"].Dark;
                Application.Current.Resources["BorderMainColor"] = opaqueBorderMain;
                SetBrush("BorderMainBrush", opaqueBorderMain);

                var opaqueBorderSecond = isLight ? Palette["BorderSecondColor"].Light : Palette["BorderSecondColor"].Dark;
                Application.Current.Resources["BorderSecondColor"] = opaqueBorderSecond;
                SetBrush("BorderSecondBrush", opaqueBorderSecond);

                var opaqueButtonMain = isLight ? Palette["ButtonMainColor"].Light : Palette["ButtonMainColor"].Dark;
                Application.Current.Resources["ButtonMainColor"] = opaqueButtonMain;
                SetBrush("ButtonMainBrush", opaqueButtonMain);

                var opaqueButtonSecond = isLight ? Palette["ButtonSecondColor"].Light : Palette["ButtonSecondColor"].Dark;
                Application.Current.Resources["ButtonSecondColor"] = opaqueButtonSecond;
                SetBrush("ButtonSecondBrush", opaqueButtonSecond);

                SetBrush("SelectedTileGradientBrush", Parse("#2E2E2E")); // Light theme: RefreshWindowsAccent.
                SetBrush("ButtonRaisedBgBrush", isLight ? Parse("#FFFFFF") : Parse("#2E2E2E"));
                SetBrush("ButtonRaisedBorderBrush", isLight ? Parse("#C8CED6") : Parse("#424242"));
            }

            RefreshWindowsAccent();
            PopupGlassBackdrop.RefreshTheme();
            Views.ModeToastWindow.RefreshTheme();
            Views.MediaFlyoutWindow.RefreshTheme();

            foreach (Window window in Application.Current.Windows)
            {
                WindowSystemShadow.UpdateGlassEffect(window, IsGlassEffectEnabled, isLight);
                window.InvalidateVisual();
            }
        }

        if (!persist)
            return;

        try
        {
            ConfigurationService.Instance.Update(cfg => cfg.General.LightTheme = isLight);
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static void SetBrush(string key, Brush brush)
    {
        Application.Current.Resources[key] = brush;
    }

    private static void SetBrush(string key, Color color)
    {
        if (Application.Current.TryFindResource(key) is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        Application.Current.Resources[key] = new SolidColorBrush(color);
    }
}
