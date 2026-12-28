using System;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Effects;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class PopupGlassBackdropTests
{
    [TestMethod]
    public void PreferredBackdrop_UsesAcrylicOnlyInGlassMode()
    {
        Assert.AreEqual(PopupGlassBackdrop.BackdropKind.Acrylic, PopupGlassBackdrop.PreferredBackdrop(true));
        Assert.AreEqual(PopupGlassBackdrop.BackdropKind.None, PopupGlassBackdrop.PreferredBackdrop(false));
    }

    [TestMethod]
    public void GlassBackdropMode_ParsesAndFormatsSupportedStyles()
    {
        Assert.AreEqual(GlassBackdropMode.Acrylic, ThemeManager.ParseGlassBackdropMode("Acrylic"));
        Assert.AreEqual(GlassBackdropMode.Mica, ThemeManager.ParseGlassBackdropMode("Mica"));
        Assert.AreEqual(GlassBackdropMode.MicaAlt, ThemeManager.ParseGlassBackdropMode("Mica Alt"));
        Assert.AreEqual(GlassBackdropMode.MicaAlt, ThemeManager.ParseGlassBackdropMode("MicaAlt"));
        Assert.AreEqual(GlassBackdropMode.BlurBehind, ThemeManager.ParseGlassBackdropMode("Aero Blur"));
        Assert.AreEqual(GlassBackdropMode.BlurBehind, ThemeManager.ParseGlassBackdropMode("BlurBehind"));
        Assert.AreEqual(GlassBackdropMode.Acrylic, ThemeManager.ParseGlassBackdropMode("unknown"));

        Assert.AreEqual("MicaAlt", ThemeManager.FormatGlassBackdropMode(GlassBackdropMode.MicaAlt));
        Assert.AreEqual("BlurBehind", ThemeManager.FormatGlassBackdropMode(GlassBackdropMode.BlurBehind));
    }

    [TestMethod]
    public void CalculateAccentGradientColor_ClampsOpacityAndUsesThemeTint()
    {
        uint lowDark = WindowSystemShadow.CalculateAccentGradientColor(isLight: false, opacityPercent: 0);
        uint midDark = WindowSystemShadow.CalculateAccentGradientColor(isLight: false, opacityPercent: 35);
        uint highLight = WindowSystemShadow.CalculateAccentGradientColor(isLight: true, opacityPercent: 100);

        Assert.AreEqual(0x00080605u, lowDark & 0x00FFFFFFu);
        Assert.AreEqual(0x00FAF6F4u, highLight & 0x00FFFFFFu);
        Assert.IsGreaterThanOrEqualTo(0x0Du, lowDark >> 24);
        Assert.IsGreaterThan(lowDark >> 24, midDark >> 24);
        Assert.IsLessThanOrEqualTo(0xD9u, highLight >> 24);
    }

    [TestMethod]
    public void ExistingClosedPopup_UsesTheNewGlassSettingBeforeItsFirstOpening()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            bool previousGlass = ThemeManager.IsGlassEffectEnabled;
            bool previousLight = ThemeManager.IsLightTheme;
            var shadow = new DropShadowEffect();
            var host = new Border { Effect = shadow };
            var popup = new Popup { Child = host };
            try
            {
                ThemeManager.ApplyGlassEffect(false, persist: false);
                PopupGlassBackdrop.SetEnable(popup, true);
                Assert.IsTrue(popup.AllowsTransparency);
                Assert.AreSame(shadow, host.Effect);

                ThemeManager.ApplyGlassEffect(true, persist: false);
                PopupGlassBackdrop.RefreshTheme();
                Assert.IsFalse(popup.AllowsTransparency, "The first Glass opening must create a non-layered HWND.");
                Assert.IsNull(host.Effect);

                ThemeManager.ApplyGlassEffect(false, persist: false);
                PopupGlassBackdrop.RefreshTheme();
                Assert.IsTrue(popup.AllowsTransparency);
                Assert.AreSame(shadow, host.Effect);

                PopupGlassBackdrop.SetEnable(popup, false);
                ThemeManager.ApplyGlassEffect(true, persist: false);
                PopupGlassBackdrop.RefreshTheme();
                Assert.IsTrue(popup.AllowsTransparency, "Disabled attached behavior must stop changing the popup.");
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                PopupGlassBackdrop.SetEnable(popup, false);
                ThemeManager.ApplyGlassEffect(previousGlass, persist: false);
                ThemeManager.Apply(previousLight, persist: false);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(90)));
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
