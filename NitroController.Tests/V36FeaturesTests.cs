using System;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Battery;
using NitroController.Core.Audio;
using NitroController.Core.Services;
using NitroController.Frontend;
using NitroController.Frontend.Services;
using NitroController.Helpers;
using NitroController.Rgb;

namespace NitroController.Tests;

[TestClass]
public class V36FeaturesTests
{
    [TestMethod]
    public void BatteryControl_ApplyWithVerification_RetriesUntilReadbackMatches()
    {
        int writes = 0;
        int reads = 0;
        bool ok = BatteryControl.ApplyBatteryLimitWithVerification(
            setter: _ => { writes++; return true; },
            getter: () => { reads++; return reads >= 2 ? 1 : 0; },
            mode: 1,
            maxAttempts: 3,
            retryDelayMs: 0);

        Assert.IsTrue(ok);
        Assert.AreEqual(2, writes);
        Assert.AreEqual(2, reads);
    }

    [TestMethod]
    public void BatteryControl_ApplyWithVerification_ReturnsFalseWhenFirmwareKeepsRejecting()
    {
        int writes = 0;
        bool ok = BatteryControl.ApplyBatteryLimitWithVerification(
            setter: _ => { writes++; return true; },
            getter: () => 0,
            mode: 1,
            maxAttempts: 3,
            retryDelayMs: 0);

        Assert.IsFalse(ok);
        Assert.AreEqual(3, writes);
    }

    [TestMethod]
    public void BatteryHealthReader_ComputesHealthAndWearCorrectly()
    {
        var snap = BatteryHealthReader.Compute(designedCapacityMwh: 57500, fullChargedCapacityMwh: 46000, cycleCount: 142);
        Assert.IsTrue(snap.HasBattery);
        Assert.AreEqual(80.0, snap.HealthPercent);
        Assert.AreEqual(20.0, snap.WearPercent);
        Assert.AreEqual(142u, snap.CycleCount);
        StringAssert.Contains(snap.FormatSummary(), "80.0%");
        StringAssert.Contains(snap.FormatSummary(), "142 cycles");
    }

    [TestMethod]
    public void HybridDrainMonitor_AlertsOnlyAfterSustainedDischargeOnAc()
    {
        var monitor = new HybridDrainMonitor(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5));
        var t0 = DateTimeOffset.UtcNow;
        var draining = new BatteryPowerReading(-12.5, -12500, IsAcConnected: true, BatteryPercent: 78f, BatteryPowerState.DischargingOnAc, HasBattery: true);

        Assert.IsNull(monitor.Update(draining, t0));
        Assert.IsNull(monitor.Update(draining, t0.AddSeconds(5)));

        string? alert = monitor.Update(draining, t0.AddSeconds(11));
        Assert.IsNotNull(alert);
        StringAssert.Contains(alert, "12.5 W");

        // Cooldown suppresses repeated alerts.
        Assert.IsNull(monitor.Update(draining, t0.AddSeconds(30)));

        // Returning to idle clears active drain state.
        var idle = new BatteryPowerReading(0, 0, IsAcConnected: true, BatteryPercent: 78f, BatteryPowerState.Idle, HasBattery: true);
        Assert.IsNull(monitor.Update(idle, t0.AddSeconds(35)));
        Assert.IsFalse(monitor.IsActivelyDrainingOnAc);
    }

    [TestMethod]
    public void BatteryCalibrationEtaEstimator_ProducesFiniteEta()
    {
        var estimator = new BatteryCalibrationEtaEstimator(alpha: 0.5);
        var t0 = DateTimeOffset.UtcNow;
        Assert.IsNull(estimator.Update(80.0, 100.0, t0));
        var eta = estimator.Update(82.0, 100.0, t0.AddMinutes(2)); // 1%/min -> 18 min remaining
        Assert.IsNotNull(eta);
        Assert.AreEqual(18.0, eta.Value.TotalMinutes, 0.5);
    }

    [TestMethod]
    public void DisplayPowerStateCache_CachesWithinTtlAndInvalidates()
    {
        int calls = 0;
        var cache = new DisplayPowerStateCache(_ => { calls++; return 4; }, ttl: TimeSpan.FromSeconds(10));
        Assert.AreEqual(4, cache.Read("VEN_10DE"));
        Assert.AreEqual(4, cache.Read("VEN_10DE"));
        Assert.AreEqual(1, calls);

        cache.Invalidate();
        Assert.AreEqual(4, cache.Read("VEN_10DE"));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public void DisplayManager_ParseEdidDescriptorName_ExtractsMonitorName()
    {
        byte[] edid = new byte[128];
        // Descriptor block at offset 54 with 0xFC monitor name tag.
        edid[54] = 0; edid[55] = 0; edid[56] = 0; edid[57] = 0xFC; edid[58] = 0;
        byte[] name = Encoding.ASCII.GetBytes("NE156FHM-NX6\n");
        Array.Copy(name, 0, edid, 59, name.Length);

        Assert.AreEqual("NE156FHM-NX6", DisplayManager.ParseEdidDescriptorName(edid));
    }

    [TestMethod]
    public void DtsTrueHarmonyController_ParsesModeNamesAndLabels()
    {
        Assert.IsTrue(DtsTrueHarmonyController.TryParseModeName("0:APO4-Game3/APO4-Internal Stereo", out string baseName, out string suffix));
        Assert.AreEqual("APO4-Game3", baseName);
        Assert.AreEqual("APO4-Internal Stereo", suffix);
        Assert.AreEqual("Shooter", DtsTrueHarmonyController.LabelFor(baseName));
        Assert.AreEqual("Automatic", DtsTrueHarmonyController.LabelFor("APO4-Automatic"));
    }

    [TestMethod]
    public void ScreenAmbientSampler_ComputesDistinctFourZoneColors()
    {
        // 8x2 BGRA image: 4 vertical strips (Red, Green, Blue, White)
        int w = 8, h = 2;
        byte[] bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                if (x < 2) { bgra[idx + 2] = 255; }                         // Zone 0: Red
                else if (x < 4) { bgra[idx + 1] = 255; }                    // Zone 1: Green
                else if (x < 6) { bgra[idx + 0] = 255; }                    // Zone 2: Blue
                else { bgra[idx] = bgra[idx + 1] = bgra[idx + 2] = 255; }   // Zone 3: White
            }
        }

        Color[] zones = new Color[4];
        ScreenAmbientSampler.ComputeZoneColorsFromBgra(bgra, w, h, zones, saturationBoost: 1.0);
        Assert.AreEqual(Color.FromArgb(255, 0, 0), zones[0]);
        Assert.AreEqual(Color.FromArgb(0, 255, 0), zones[1]);
        Assert.AreEqual(Color.FromArgb(0, 0, 255), zones[2]);
        Assert.AreEqual(Color.FromArgb(255, 255, 255), zones[3]);
    }

    [TestMethod]
    public async Task FanGuardClient_GracefulByeDoesNotTriggerRestore_DroppedPipeDoes()
    {
        string pipeBye = $"NitroController_Test_FG_Bye_{Guid.NewGuid():N}";
        int restoresBye = 0;
        using (var server = new NamedPipeServerStream(pipeBye, PipeDirection.Out))
        {
            var clientTask = Task.Run(() => FanGuardClient.Run(0, pipeBye, () => restoresBye++, heartbeatTimeoutMs: 1500));
            await server.WaitForConnectionAsync();
            byte[] bye = Encoding.ASCII.GetBytes("BYE\n");
            await server.WriteAsync(bye);
            await server.FlushAsync();
            bool triggered = await clientTask;
            Assert.IsFalse(triggered);
            Assert.AreEqual(0, restoresBye);
        }

        string pipeCrash = $"NitroController_Test_FG_Crash_{Guid.NewGuid():N}";
        int restoresCrash = 0;
        using (var server = new NamedPipeServerStream(pipeCrash, PipeDirection.Out))
        {
            var clientTask = Task.Run(() => FanGuardClient.Run(0, pipeCrash, () => restoresCrash++, heartbeatTimeoutMs: 1500));
            await server.WaitForConnectionAsync();
            server.Dispose(); // Simulate abrupt parent crash without BYE.
            bool triggered = await clientTask;
            Assert.IsTrue(triggered);
            Assert.AreEqual(1, restoresCrash);
        }
    }

    [TestMethod]
    public void AcerServiceDebloater_BackupSnapshotRoundTrip()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"nitro_svc_backup_{Guid.NewGuid():N}.json");
        try
        {
            var snap = new AcerServicesBackupSnapshot
            {
                Services =
                [
                    new ServiceBackupEntry { ServiceName = "AASSvc", OriginalStartDword = 2, DelayedAutostart = 1, WasRunning = true }
                ],
                DisabledTaskPaths = [@"\Acer\PredatorSenseLauncher"]
            };

            AcerServiceDebloater.SaveBackupSnapshot(snap, tempFile);
            var loaded = AcerServiceDebloater.LoadBackupSnapshot(tempFile);

            Assert.IsNotNull(loaded);
            Assert.HasCount(1, loaded.Services);
            Assert.AreEqual("AASSvc", loaded.Services[0].ServiceName);
            Assert.AreEqual(2, loaded.Services[0].OriginalStartDword);
            Assert.AreEqual(1, loaded.Services[0].DelayedAutostart);
            Assert.IsTrue(loaded.Services[0].WasRunning);
            Assert.AreEqual(@"\Acer\PredatorSenseLauncher", loaded.DisabledTaskPaths[0]);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }
    }

    [TestMethod]
    public void UpdateCheckService_ValidatesPeAndSha256AndAppliesReplacement()
    {
        string hex = new string('a', 64);
        Assert.AreEqual(hex, UpdateCheckService.ParseExpectedSha256($"sha256:{hex.ToUpperInvariant()}"));
        Assert.AreEqual(hex, UpdateCheckService.ParseExpectedSha256($"{hex}  NitroController.exe\n"));
        Assert.IsNull(UpdateCheckService.ParseExpectedSha256("not-a-valid-hash"));

        string dir = Path.Combine(Path.GetTempPath(), $"nitro_upd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            // Minimal valid DOS MZ + PE\0\0 binary image.
            byte[] peBytes = new byte[256];
            peBytes[0] = (byte)'M'; peBytes[1] = (byte)'Z';
            BitConverter.TryWriteBytes(peBytes.AsSpan(60, 4), 128);
            peBytes[128] = (byte)'P'; peBytes[129] = (byte)'E'; peBytes[130] = 0; peBytes[131] = 0;

            string staged = Path.Combine(dir, "NitroController.new.exe");
            string current = Path.Combine(dir, "NitroController.exe");
            File.WriteAllBytes(staged, peBytes);
            File.WriteAllBytes(current, new byte[64]);

            string sha = Convert.ToHexString(SHA256.HashData(peBytes)).ToLowerInvariant();
            var valid = UpdateCheckService.ValidateDownloadedExecutable(staged, sha, minBytesOverride: 64);
            Assert.IsTrue(valid.Valid, valid.Reason);

            var badSha = UpdateCheckService.ValidateDownloadedExecutable(staged, new string('0', 64), minBytesOverride: 64);
            Assert.IsFalse(badSha.Valid);

            Assert.IsTrue(UpdateCheckService.ApplyVerifiedReplacement(current, staged, out string err), err);
            Assert.IsTrue(File.Exists(current));
            Assert.IsTrue(File.Exists(current + ".old"));
            Assert.AreEqual(256, new FileInfo(current).Length);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void App_TryParseModeCliArg_ParsesAllModes()
    {
        Assert.IsTrue(App.TryParseModeCliArg("quiet", out byte m0) && m0 == 0);
        Assert.IsTrue(App.TryParseModeCliArg("balanced", out byte m1) && m1 == 1);
        Assert.IsTrue(App.TryParseModeCliArg("performance", out byte m4) && m4 == 4);
        Assert.IsTrue(App.TryParseModeCliArg("turbo", out byte m5) && m5 == 5);
        Assert.IsTrue(App.TryParseModeCliArg("eco", out byte m6) && m6 == 6);
        Assert.IsFalse(App.TryParseModeCliArg("unknown", out _));
    }

    [TestMethod]
    public void ScreenAmbientSampler_OverlappingZonesAndPerKeyColumns_BlendSmoothly()
    {
        int w = 24, h = 4;
        byte[] bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                // Left half red, right half blue -> middle zones should smoothly blend purple rather than hard split.
                if (x < 12) bgra[idx + 2] = 255;
                else bgra[idx + 0] = 255;
            }
        }

        Color[] zones = new Color[4];
        ScreenAmbientSampler.ComputeOverlappingZoneColorsFromBgra(bgra, w, h, zones, saturationBoost: 1.0);
        Assert.IsGreaterThan(200, zones[0].R);
        Assert.IsGreaterThan(200, zones[3].B);
        // Zone 1 (center 0.375) blends with right half (blue > 0); Zone 2 (center 0.625) blends with left half (red > 0).
        Assert.IsGreaterThan(0, zones[1].B);
        Assert.IsGreaterThan(0, zones[2].R);

        // Per-key 16-column sampling.
        Color[] perKeyCols = new Color[16];
        ScreenAmbientSampler.ComputeColumnColorsFromBgra(bgra, w, h, perKeyCols, saturationBoost: 1.0);
        Assert.AreEqual(255, perKeyCols[0].R);
        Assert.AreEqual(255, perKeyCols[15].B);
    }

    [TestMethod]
    public void TelemetryCoordinator_AdaptiveIdlePolling_Follows1s3s5sPolicy()
    {
        try
        {
            TelemetryCoordinator.Reset();
            TelemetryCoordinator.AdaptiveIdlePollingEnabled = true;

            long fakeTicks = 1000L * System.Diagnostics.Stopwatch.Frequency;
            int cpuTemp = 48;
            TelemetryCoordinator.ConfigureSampler(
                fullSampler: () => TelemetrySnapshot.Empty with { CpuTemp = cpuTemp, GpuTemp = 40, IsValid = true, TimestampTicks = fakeTicks, ThermalTimestampTicks = fakeTicks },
                fanOnlySampler: () => TelemetrySnapshot.Empty with { CpuTemp = cpuTemp, GpuTemp = 40, IsValid = true, IsFanOnly = true, TimestampTicks = fakeTicks, ThermalTimestampTicks = fakeTicks },
                timestampProvider: () => fakeTicks);

            // Window open -> 1s
            TelemetryCoordinator.SetDemand(TelemetryDemand.MainWindow | TelemetryDemand.FanController, true);
            Assert.AreEqual(1000.0, TelemetryCoordinator.CurrentPollIntervalMs);

            // Window hidden (normal) -> 3s
            TelemetryCoordinator.SetDemand(TelemetryDemand.MainWindow, false);
            Assert.AreEqual(3000.0, TelemetryCoordinator.CurrentPollIntervalMs);

            // Cool & stable (<70C) for >= 30s -> 5s
            TelemetryCoordinator.Poll();
            fakeTicks += 3L * System.Diagnostics.Stopwatch.Frequency;
            TelemetryCoordinator.Poll(); // starts stable timer
            fakeTicks += 31L * System.Diagnostics.Stopwatch.Frequency;
            TelemetryCoordinator.Poll();
            TelemetryCoordinator.SetDemand(TelemetryDemand.SmartBoost, true); // triggers schedule refresh
            Assert.AreEqual(5000.0, TelemetryCoordinator.CurrentPollIntervalMs);

            // Sudden heat spike (>=70C) -> immediately snaps back to 1s
            cpuTemp = 78;
            fakeTicks += 5L * System.Diagnostics.Stopwatch.Frequency;
            TelemetryCoordinator.Poll();
            TelemetryCoordinator.SetDemand(TelemetryDemand.SmartBoost, false);
            Assert.AreEqual(1000.0, TelemetryCoordinator.CurrentPollIntervalMs);
        }
        finally
        {
            TelemetryCoordinator.Reset();
        }
    }

    [TestMethod]
    public async Task TelemetryCoordinator_InTheBackground_ReadsAgainSoonAfterAMissedTemperature()
    {
        try
        {
            TelemetryCoordinator.Reset();
            TelemetryCoordinator.AdaptiveIdlePollingEnabled = true;
            long now = 1000L * System.Diagnostics.Stopwatch.Frequency;
            int cpuTemp = 48;
            void Pass(int seconds)
            {
                now += seconds * System.Diagnostics.Stopwatch.Frequency;
                TelemetryCoordinator.RunMasterCycle();
            }
            TelemetryCoordinator.ConfigureSampler(
                () => TelemetrySnapshot.Empty with { CpuTemp = cpuTemp, GpuTemp = 40, IsValid = cpuTemp > 0, IsFanOnly = true, TimestampTicks = now, ThermalTimestampTicks = now },
                timestampProvider: () => now);
            TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, true);
            Pass(0);
            Assert.AreEqual(3000.0, TelemetryCoordinator.CurrentPollIntervalMs);

            // Another hardware operation keeps the sensors busy: the fans have no temperature until the next reading.
            using (await HardwareOperationGate.EnterDisplaySwitchAsync())
            {
                Pass(4);
                Assert.AreEqual(1000.0, TelemetryCoordinator.CurrentPollIntervalMs);
            }
            Pass(1);
            Assert.AreEqual(48, TelemetryCoordinator.CurrentSnapshot.CpuTemp);
            Assert.AreEqual(3000.0, TelemetryCoordinator.CurrentPollIntervalMs);

            // The sensor itself does not answer. A laptop that never answers must not be polled fast forever.
            cpuTemp = -1;
            Pass(3);
            Assert.AreEqual(1000.0, TelemetryCoordinator.CurrentPollIntervalMs);
            for (int i = 0; i < 5; i++) Pass(1);
            Assert.AreEqual(3000.0, TelemetryCoordinator.CurrentPollIntervalMs);
        }
        finally
        {
            TelemetryCoordinator.Reset();
        }
    }

    private class SupportedModesHwProxy : System.Reflection.DispatchProxy
    {
        public System.Collections.Generic.IReadOnlyList<byte> Modes { get; set; } = new byte[] { 0x00, 0x01, 0x04, 0x05 };

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IHardwareService.GetSupportedPowerModes))
                return Modes;
            if (targetMethod is null || targetMethod.ReturnType == typeof(void))
                return null;
            return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
        }
    }

    [TestMethod]
    public void MainViewModel_HidesUnsupportedPowerModesEverywhere_WhenEcoNotSupported()
    {
        var proxy = System.Reflection.DispatchProxy.Create<IHardwareService, SupportedModesHwProxy>();
        ((SupportedModesHwProxy)(object)proxy).Modes = new byte[] { 0x00, 0x01, 0x04, 0x05 }; // AN515-58 mask 0x33 (no Eco 0x06)

        var vm = (NitroController.Frontend.ViewModels.MainViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
            typeof(NitroController.Frontend.ViewModels.MainViewModel));
        typeof(NitroController.Frontend.ViewModels.MainViewModel)
            .GetField("_hw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(vm, proxy);
        typeof(NitroController.Frontend.ViewModels.MainViewModel)
            .GetField("<KeyboardModeColorEditors>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(vm, new System.Collections.ObjectModel.ObservableCollection<NitroController.Frontend.ViewModels.ModePowerModeColorEditor>());

        Assert.IsFalse(vm.IsEcoModeSupported);
        Assert.IsTrue(vm.IsQuietModeSupported);
        Assert.IsTrue(vm.IsBalancedModeSupported);
        Assert.IsTrue(vm.IsPerformanceModeSupported);
        Assert.IsTrue(vm.IsTurboModeSupported);
        Assert.AreEqual(4, vm.SupportedModeTileColumns);

        string[] expected = ["Quiet", "Balanced", "Performance", "Turbo"];
        CollectionAssert.AreEqual(expected, new System.Collections.Generic.List<string>(vm.AvailableSourceProfileNames));
        CollectionAssert.AreEqual(expected, vm.FanCurveModeNames);
        CollectionAssert.AreEqual(expected, new System.Collections.Generic.List<string>(vm.GameModeNames));

        // Cycling from Turbo (0x05) must wrap directly to Quiet (0x00), skipping unsupported Eco (0x06).
        Assert.AreEqual((byte)0x00, vm.CyclePerformanceMode(0x05));
        Assert.AreEqual((byte)0x01, vm.CyclePerformanceMode(0x00));
        // Battery fallback from unsupported Eco (0x06) resolves to Quiet (0x00).
        Assert.AreEqual((byte)0x00, vm.ResolveSupportedPowerMode(0x06, preferLowest: true));
        Assert.AreEqual((byte)0x01, vm.ResolveSupportedPowerMode(0x06, preferLowest: false));

        // Lighting mode color editors must also exclude unsupported Eco.
        typeof(NitroController.Frontend.ViewModels.MainViewModel)
            .GetMethod("LoadKeyboardModeColors", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(vm, [new System.Collections.Generic.Dictionary<string, string>()]);
        Assert.HasCount(4, vm.KeyboardModeColorEditors);
        Assert.IsFalse(System.Linq.Enumerable.Any(vm.KeyboardModeColorEditors, e => e.PowerMode == 0x06));
    }

    [TestMethod]
    public void SystemAudioPeakMeter_ComputeBeatEnvelope_RisesFastAndDecaysSmoothly()
    {
        // Silent floor stays at minFloor.
        double silent = NitroController.Audio.SystemAudioPeakMeter.ComputeBeatEnvelope(0.0, 0.0f, 30.0, minFloor: 0.34);
        Assert.AreEqual(0.34, silent, 0.001);

        // Loud transient rises quickly on attack.
        double attack = NitroController.Audio.SystemAudioPeakMeter.ComputeBeatEnvelope(0.0, 1.0f, 40.0, minFloor: 0.34);
        Assert.IsGreaterThan(0.75, attack, $"Expected fast attack above 0.75, got {attack:F3}");

        // Decay back toward floor is noticeably slower than attack.
        double decay = NitroController.Audio.SystemAudioPeakMeter.ComputeBeatEnvelope(1.0, 0.0f, 40.0, minFloor: 0.34);
        Assert.IsGreaterThan(0.80, decay, $"Expected smooth release above 0.80 after 40ms, got {decay:F3}");
    }

    [TestMethod]
    public void ModeToast_PositionAndDurationMapping_RoundTripsAndNormalizes()
    {
        Assert.AreEqual("TopRight", NitroController.Frontend.Views.ModeToastWindow.NormalizePosition("TopRight"));
        Assert.AreEqual("Off", NitroController.Frontend.Views.ModeToastWindow.NormalizePosition("Off"));
        Assert.AreEqual("BottomCenter", NitroController.Frontend.Views.ModeToastWindow.NormalizePosition("Unknown"));

        Assert.AreEqual("Top Center", NitroController.Frontend.ViewModels.MainViewModel.ModeToastPositionToLabel("TopCenter"));
        Assert.AreEqual("TopCenter", NitroController.Frontend.ViewModels.MainViewModel.ModeToastLabelToConfig("Top Center"));
        Assert.AreEqual("2.5 s", NitroController.Frontend.ViewModels.MainViewModel.ModeToastDurationToLabel(2500));
        Assert.AreEqual(2500, NitroController.Frontend.ViewModels.MainViewModel.ModeToastDurationLabelToMs("2.5 s"));
    }

    [TestMethod]
    public void WmiRgbLatencyWarning_ShownOnlyWhenDirectHidUnavailable()
    {
        var proxy = System.Reflection.DispatchProxy.Create<IHardwareService, SupportedModesHwProxy>();
        var vm = (NitroController.Frontend.ViewModels.MainViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
            typeof(NitroController.Frontend.ViewModels.MainViewModel));
        typeof(NitroController.Frontend.ViewModels.MainViewModel)
            .GetField("_hw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(vm, proxy);

        // Proxy returns default(bool) == false for IsDirectHidRgbAvailable -> WMI warning visible.
        Assert.IsTrue(vm.IsWmiRgbLatencyWarningVisible);
    }

    [TestMethod]
    public void KeyboardLightingConfig_BuildEffectiveZoneColors_AppliesPerZoneBrightnessWhenNotSynced()
    {
        var cfg = new NitroController.Core.Configuration.KeyboardLightingConfig
        {
            SyncZones = false,
            Zone1ColorHex = "#FF0000",
            Zone2ColorHex = "#00FF00",
            Zone3ColorHex = "#0000FF",
            Zone4ColorHex = "#FFFFFF",
            Zone1Brightness = 100,
            Zone2Brightness = 50,
            Zone3Brightness = 0,
            Zone4Brightness = 25
        };

        Color[] scaled = cfg.BuildEffectiveZoneColors();
        Assert.AreEqual(255, scaled[0].R);
        Assert.AreEqual(128, scaled[1].G);
        Assert.AreEqual(0, scaled[2].B);
        Assert.AreEqual(64, scaled[3].R);

        // When SyncZones is true, per-zone brightness is ignored (uniform 100%).
        cfg.SyncZones = true;
        Color[] unsynced = cfg.BuildEffectiveZoneColors();
        Assert.AreEqual(255, unsynced[2].B);
    }

    [TestMethod]
    public void KeyboardActivity_MapVkCodeToZone_CoversAllFourZones()
    {
        Assert.AreEqual(0, NitroController.Helpers.KeyboardActivity.MapVkCodeToZone(0x51)); // Q -> Zone 0
        Assert.AreEqual(1, NitroController.Helpers.KeyboardActivity.MapVkCodeToZone(0x20)); // Space -> Zone 1
        Assert.AreEqual(2, NitroController.Helpers.KeyboardActivity.MapVkCodeToZone(0x4B)); // K -> Zone 2
        Assert.AreEqual(3, NitroController.Helpers.KeyboardActivity.MapVkCodeToZone(0x0D)); // Enter -> Zone 3
    }

    [TestMethod]
    public void CompalDirectEcFanController_ExpandedProfiles_MatchExpectedModelsAndStayGated()
    {
        // Verified AN515-58 EC 2.12 stays immediately qualified.
        var verified = NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile("Nitro AN515-58", "Jimny_ADH", "2.12");
        Assert.IsNotNull(verified);
        Assert.IsFalse(verified.RequiresLiveQualification);

        // Newly added sibling/Predator candidates match strictly and require live qualification.
        var phn16 = NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile("Predator PHN16-71", "AnyBoard", "1.15");
        Assert.IsNotNull(phn16);
        Assert.IsTrue(phn16.RequiresLiveQualification);
        Assert.AreEqual((byte)99, phn16.MaxDirectLevel);

        var an515Ec214 = NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile("Nitro AN515-58", "Jimny_ADH", "2.14");
        Assert.IsNotNull(an515Ec214);
        Assert.IsTrue(an515Ec214.RequiresLiveQualification);

        // Unsupported / mismatched EC versions still stay blocked.
        Assert.IsNull(NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile("Nitro AN515-46", "AnyBoard", "1.10"));
        Assert.IsNull(NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile("Predator PHN16-71", "AnyBoard", "9.99"));
    }
}
