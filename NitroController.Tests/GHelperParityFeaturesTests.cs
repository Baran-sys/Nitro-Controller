using System;
using System.Text.Json;
using NitroController.Core.Battery;
using NitroController.Core.Configuration;
using NitroController.Core.Input;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public sealed class GHelperParityFeaturesTests
{
    [TestMethod]
    public void BatteryHibernateService_NormalizesAndConvertsMinutes()
    {
        Assert.AreEqual(0, BatteryHibernateService.NormalizeMinutes(0));
        Assert.AreEqual(0, BatteryHibernateService.NormalizeMinutes(-15));
        Assert.AreEqual(5, BatteryHibernateService.NormalizeMinutes(2));
        Assert.AreEqual(30, BatteryHibernateService.NormalizeMinutes(30));
        Assert.AreEqual(240, BatteryHibernateService.NormalizeMinutes(999));
        Assert.AreEqual(1800u, BatteryHibernateService.MinutesToSeconds(30));
        Assert.AreEqual(0u, BatteryHibernateService.MinutesToSeconds(0));
    }

    [TestMethod]
    public void WindowsPowerPolicy_HonorsPerModeOverlayResolver_AndFallsBackToDefault()
    {
        var previous = WindowsPowerPolicy.PerModeOverlayResolver;
        try
        {
            WindowsPowerPolicy.PerModeOverlayResolver = mode => mode == 0x01 ? WindowsPowerPolicy.OverlayEfficiency : null;

            Assert.AreEqual(WindowsPowerPolicy.OverlayEfficiency, WindowsPowerPolicy.OverlaySchemeForMode(0x01));
            Assert.AreEqual(WindowsPowerPolicy.SchemePowerSaver, WindowsPowerPolicy.PowerSchemeForMode(0x01));
            // Unoverridden Turbo still uses Performance
            Assert.AreEqual(WindowsPowerPolicy.OverlayPerformance, WindowsPowerPolicy.OverlaySchemeForMode(0x05));
            Assert.AreEqual(WindowsPowerPolicy.SchemeHighPerformance, WindowsPowerPolicy.PowerSchemeForMode(0x05));
        }
        finally
        {
            WindowsPowerPolicy.PerModeOverlayResolver = previous;
        }
    }

    [TestMethod]
    public void KeyboardBacklightTimeout_ResolvesSeparateAcAndBatteryValues()
    {
        // -1 on battery inherits AC timeout
        Assert.AreEqual(45, KeyboardLightingConfig.ResolveEffectiveBacklightTimeoutSeconds(onBattery: true, acSeconds: 45, batterySeconds: -1));
        Assert.AreEqual(45, KeyboardLightingConfig.ResolveEffectiveBacklightTimeoutSeconds(onBattery: false, acSeconds: 45, batterySeconds: 15));
        // Explicit battery timeout overrides when on battery
        Assert.AreEqual(15, KeyboardLightingConfig.ResolveEffectiveBacklightTimeoutSeconds(onBattery: true, acSeconds: 60, batterySeconds: 15));
        Assert.AreEqual(0, KeyboardLightingConfig.ResolveEffectiveBacklightTimeoutSeconds(onBattery: true, acSeconds: 60, batterySeconds: 0));
    }

    [TestMethod]
    [DataRow(false, false, true, 80, 60)]  // On AC the battery options have no effect.
    [DataRow(true, false, false, 80, 15)]
    [DataRow(true, false, true, 0, 15)]
    [DataRow(false, true, false, 0, 60)]
    public void KeyboardLighting_ResolvesBrightnessAndTimeoutForPowerSource(
        bool onBattery, bool isOff, bool turnOffOnBattery, int expectedBrightness, int expectedTimeout)
    {
        var keyboard = new KeyboardLightingConfig
        {
            IsOff = isOff, TurnOffOnBattery = turnOffOnBattery,
            BacklightTimeoutSeconds = 60, BacklightTimeoutBatterySeconds = 15
        };
        Assert.AreEqual(((byte)expectedBrightness, expectedTimeout), keyboard.ResolveForPowerSource(onBattery, 80));
    }

    [TestMethod]
    public void NitroControllerConfig_RoundTripsGHelperParitySettings()
    {
        var cfg = new NitroControllerConfig();
        cfg.General.GlobalModeCycleHotkeyEnabled = false;
        cfg.Battery.HibernateAfterBatteryMinutes = 30;
        cfg.Tuning.Balanced.WindowsPowerModeOverride = WindowsPowerPolicy.OverlayEfficiency;
        cfg.Lighting.Keyboard.BacklightTimeoutBatterySeconds = 15;

        string json = JsonSerializer.Serialize(cfg);
        var restored = JsonSerializer.Deserialize<NitroControllerConfig>(json);

        Assert.IsNotNull(restored);
        Assert.IsFalse(restored.General.GlobalModeCycleHotkeyEnabled);
        Assert.AreEqual(30, restored.Battery.HibernateAfterBatteryMinutes);
        Assert.AreEqual(WindowsPowerPolicy.OverlayEfficiency, restored.Tuning.Balanced.WindowsPowerModeOverride);
        Assert.AreEqual(15, restored.Lighting.Keyboard.BacklightTimeoutBatterySeconds);
    }

    [TestMethod]
    public void FnFunctionStateWatcher_DeduplicatesRapidSameState_AndHandlesAcerWmiEvents()
    {
        using var watcher = new FnFunctionStateWatcher(startBackgroundWatchers: false);
        var events = new System.Collections.Generic.List<(FnFunctionKind Kind, bool Active)>();
        watcher.StateChanged += (k, a) => events.Add((k, a));

        // Acer WMI APGeEvent Category=0x01 ID=0x83 Param=0x0000 -> Touchpad Off
        Assert.IsTrue(watcher.NotifyAcerWmiHotKey(0x01, 0x83, 0x0000));
        // Duplicate Touchpad Off within 350ms is suppressed
        Assert.IsFalse(watcher.EmitIfNotDuplicate(FnFunctionKind.Touchpad, false, Environment.TickCount64));
        // Acer WMI APGeEvent Category=0x01 ID=0x83 Param=0x0002 -> Touchpad On
        Assert.IsTrue(watcher.NotifyAcerWmiHotKey(0x01, 0x83, 0x0002));
        // Independent Microphone mute event emits cleanly
        Assert.IsTrue(watcher.EmitIfNotDuplicate(FnFunctionKind.Microphone, false, Environment.TickCount64));

        Assert.HasCount(3, events);
        Assert.AreEqual((FnFunctionKind.Touchpad, false), events[0]);
        Assert.AreEqual((FnFunctionKind.Touchpad, true), events[1]);
        Assert.AreEqual((FnFunctionKind.Microphone, false), events[2]);
    }
}
