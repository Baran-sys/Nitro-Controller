using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Configuration;
using NitroController.Core.Diagnostics;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Gpu;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class V35ThermalAndBugFixTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NitroController_V35_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        ExternalMonitorDetector.ProcessNameProvider = null;
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
        catch { }
    }

    [TestMethod]
    public void TempSpikeFilter_Warm77To86Jump_BypassesSameSample_WhileSmallOscillationSmoothes()
    {
        var filter = new TempSpikeFilter();

        // Warm baseline 77°C
        filter.Step(77, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        filter.Step(77, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);

        // Sudden +9°C jump from warm 0-RPM idle (77 -> 86°C): must bypass EMA/median lag on the exact same sample.
        int eval = filter.Step(86, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100, allowInstantJumpBypass: true);
        Assert.IsTrue(filter.LastBypassed, "77 -> 86°C warm jump must bypass EMA lag immediately.");
        Assert.AreEqual(86, eval);
        Assert.AreEqual(86.0, filter.FilteredTemp, 0.01);

        // Sustained load jump (60 -> 82 -> 83°C) without instant bypass: tick 1 filtered, tick 2 bypasses EMA immediately.
        var loadFilter = new TempSpikeFilter();
        loadFilter.Step(60, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        loadFilter.Step(60, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        loadFilter.Step(82, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        Assert.IsFalse(loadFilter.LastBypassed, "Single-tick idle spike must stay guarded.");
        int evalTick2 = loadFilter.Step(83, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        Assert.IsTrue(loadFilter.LastBypassed, "Confirmed 2nd tick of real load must bypass EMA immediately.");
        Assert.AreEqual(83, evalTick2);
        Assert.AreEqual(83.0, loadFilter.FilteredTemp, 0.01);

        // Sudden +29°C surge from cool 0-RPM idle (56 -> 85°C): must bypass immediately so fans never stay at 0 RPM at 85°C.
        var coldSurgeFilter = new TempSpikeFilter();
        coldSurgeFilter.Step(56, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        coldSurgeFilter.Step(56, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        int evalColdSurge = coldSurgeFilter.Step(85, 3.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100, allowInstantJumpBypass: true, fanIsStopped: true);
        Assert.IsTrue(coldSurgeFilter.LastBypassed, "56 -> 85°C surge from 0-RPM idle must bypass median lag immediately.");
        Assert.AreEqual(85, evalColdSurge);
        Assert.AreEqual(85.0, coldSurgeFilter.FilteredTemp, 0.01);

        // Small ±3°C oscillation at moderate temps must stay smoothed (not bypassed).
        var idleFilter = new TempSpikeFilter();
        idleFilter.Step(58, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        idleFilter.Step(58, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        int evalSmall = idleFilter.Step(61, 1.0, useSpikeFilter: true, hardOverrideTempC: 93, criticalTempC: 100);
        Assert.IsFalse(idleFilter.LastBypassed, "+3°C oscillation at 58->61°C must not bypass filter.");
        Assert.AreEqual(58, evalSmall);
        Assert.AreEqual(58.0, idleFilter.FilteredTemp, 0.5);
    }

    [TestMethod]
    public void ThermalLimits_ConfigurableHardOverride_AndProchotOffClearsCustomCpuFloor()
    {
        // Default GPU hard override is 86°C for RTX 4060 (87°C limit) instead of 84°C.
        Assert.AreEqual(86, AntiThrottlePolicy.ComputeHardOverrideGpuTemp(87));
        Assert.AreEqual(85, AntiThrottlePolicy.ComputeHardOverrideGpuTemp(87, userThresholdC: 85));
        Assert.AreEqual(87, AntiThrottlePolicy.ComputeHardOverrideGpuTemp(87, userThresholdC: 92)); // clamped to limit

        // Configurable CPU hard override
        Assert.AreEqual(93, AntiThrottlePolicy.ComputeHardOverrideCpuTemp(100));
        Assert.AreEqual(95, AntiThrottlePolicy.ComputeHardOverrideCpuTemp(100, userThresholdC: 95));

        var limits = new ThermalLimits(100, 87, HardOverrideCpuTempC: 94, HardOverrideGpuTempC: 86);
        Assert.AreEqual(94, limits.EffectiveHardOverrideCpuTempC);
        Assert.AreEqual(86, limits.EffectiveHardOverrideGpuTempC);

        // When ApplyProchotOffset is false, no invisible CPU RPM floor is injected over custom curves.
        Assert.AreEqual(0, AntiThrottlePolicy.ComputeCustomCpuTargetRpmFloor(93, 92, 4500, 7500, applyProchotOffset: false));
        Assert.IsGreaterThan(0, AntiThrottlePolicy.ComputeCustomCpuTargetRpmFloor(93, 92, 4500, 7500, applyProchotOffset: true));
    }

    [TestMethod]
    public void FanCurveFollower_ZeroRpmSuddenCpuJump77To86_ExitsMixedAutoImmediately_AndColdStartRampsWithin4s()
    {
        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 2,
            RampDownSeconds = 4,
            CooldownDwellSeconds = 2,
            HysteresisCelsius = 2,
            MinRpmFloor = 1800,
            UseEcAutoBelowMin = true,
            CpuPoints = [new(50, 0), new(77, 0), new(80, 3500), new(86, 4600), new(95, 6200)],
            GpuPoints = [new(50, 0), new(70, 3000), new(85, 5800)]
        };

        // Warm idle at 77°C in MixedAuto (0 RPM)
        var (d0, _, _) = follower.EvaluateClosedLoop(77, 0, 0, 0, profile, calibration: null, nowMs: 1000);
        Assert.AreEqual(0, d0);
        Assert.IsTrue(follower.LastCpuEcAuto);

        // Sudden load jump 77 -> 86°C: must exit MixedAuto on the exact same tick (zero 2-3s delay).
        var (dJump, _, _) = follower.EvaluateClosedLoop(86, 0, 0, 0, profile, calibration: null, nowMs: 2000);
        Assert.IsGreaterThan(0, dJump, "CPU 77->86°C sudden jump must exit MixedAuto immediately.");
        Assert.IsFalse(follower.LastCpuEcAuto);

        // Cold-start ramp test: 1694 -> 4000 RPM with RampUpSeconds=2 completes within 4 seconds.
        var coldFollower = new FanCurveFollower();
        var coldProfile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 2,
            RampDownSeconds = 4,
            HysteresisCelsius = 2,
            MinRpmFloor = 1600,
            UseEcAutoBelowMin = false,
            CpuPoints = [new(40, 1694), new(82, 4100), new(95, 6200)],
            GpuPoints = [new(40, 1694), new(82, 4100)]
        };
        coldFollower.EvaluateClosedLoop(50, 45, 1694, 1694, coldProfile, calibration: null, nowMs: 1000);
        for (int s = 2; s <= 6; s++)
        {
            coldFollower.EvaluateClosedLoop(83, 45, (int)coldFollower.LastTargetCpuRpm, 1694, coldProfile, calibration: null, nowMs: s * 1000L);
        }
        Assert.IsGreaterThanOrEqualTo(3950.0, coldFollower.LastTargetCpuRpm,
            $"Cold start 1694->4100 RPM with RampUpSeconds=2 should reach ~4000 RPM within 4s of sustained load (got {coldFollower.LastTargetCpuRpm:F0}).");
    }

    [TestMethod]
    public void FanCurveFollower_DirectEcEstimatedLinearCalibration_ConvergesWhenRealRpmIs1000Higher()
    {
        var cal = CompalDirectEcFanController.CreateLinearCalibration();
        Assert.IsTrue(cal.Cpu.IsEstimatedLinear);

        var follower = new FanCurveFollower();
        var profile = new FanCurveProfile
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            MinRpmFloor = 1200,
            UseEcAutoBelowMin = false,
            UseDirectEcFanControl = true,
            CpuPoints = [new(40, 3000), new(80, 3000), new(95, 6500)],
            GpuPoints = [new(40, 3000), new(80, 3000)]
        };

        // Simulate a real fan whose curve runs +1000 RPM faster than the linear table (~3000 target -> 4000 actual at linear duty).
        int lastDuty = 35;
        int measuredRpm = 4000;
        for (int s = 1; s <= 25; s++)
        {
            var (duty, _, _) = follower.EvaluateClosedLoop(65, 50, measuredRpm, 3000, profile, cal, nowMs: s * 1000L);
            lastDuty = duty;
            // Physical fan model: duty * 110 RPM (so at duty 36 -> ~3960 RPM; to hit 3000 RPM it needs ~27% duty).
            measuredRpm = (int)Math.Round(lastDuty * 110.0);
        }

        Assert.IsLessThanOrEqualTo(150, Math.Abs(measuredRpm - 3000),
            $"Estimated linear Direct-EC calibration must have enough PI authority to converge from 4000 to 3000 RPM (ended at {measuredRpm} RPM, duty={lastDuty}%).");
    }

    [TestMethod]
    public void GpuMuxGuard_Anv1541WithActiveGpuMuxMode1_HidesDgpuOnlyAndBlocksStaging()
    {
        var hw = new NoMuxStubHardware { FirmwareMuxMode = 1, DdsSupportedFlag = true };
        var vm = new MainViewModel(hw)
        {
            SystemModelProvider = () => "Nitro ANV15-41"
        };
        vm.ActiveGpuMuxMode = 1; // Even if WMI/DDS reports Auto (1)

        Assert.IsFalse(vm.IsDgpuOnlySupported, "ANV15-41 must NEVER offer dGPU Only even when ActiveGpuMuxMode=1.");
        Assert.IsFalse(vm.CanStageBiosDiscreteGpu(out string reason));
        Assert.Contains("hardware display MUX", reason);
    }

    [TestMethod]
    public void FanDiagnosticLogger_WritesExtendedColumnsAndDirectEcRawValues()
    {
        string logPath = Path.Combine(_tempDir, "fanlog.csv");
        var logger = new FanDiagnosticLogger(logPath, enabled: true);

        logger.Log(
            powerMode: "Performance",
            controlMode: "Custom",
            cpuTempC: 84,
            gpuTempC: 76,
            cpuTargetRpm: 4200,
            gpuTargetRpm: 3900,
            sentCpuDuty: 55,
            sentGpuDuty: 50,
            measuredCpuRpm: 4180,
            measuredGpuRpm: 3910,
            ecState: "DirectEC",
            emergencyActive: false,
            timestampUtc: new DateTime(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc),
            overrideReason: nameof(FanOverrideReason.HardOverride),
            sentCpuEcRaw: 44,
            sentGpuEcRaw: 40,
            cpuPowerW: 48.5f,
            gpuPowerW: 92.3f,
            cpuClockMhz: 4250,
            pl1W: 55,
            pl2W: 90,
            onAc: true,
            batteryPct: 80f,
            ecLatencyMs: 24,
            externalTools: "HWiNFO64");

        string[] lines = File.ReadAllLines(logPath);
        Assert.HasCount(2, lines);
        Assert.Contains("TimestampLocal", lines[0]);
        Assert.Contains("OverrideReason", lines[0]);
        Assert.Contains("SentCpuEcRaw,SentGpuEcRaw", lines[0]);
        Assert.Contains(",55,50,44,40,4180,3910,DirectEC,false,HardOverride,48.5,92.3,4250,55,90,true,80,24,HWiNFO64", lines[1]);
    }

    [TestMethod]
    public void DiagnosticBundleBuilder_CreatesZipWithAllDiagnosticArtifacts()
    {
        string fanLog = Path.Combine(_tempDir, "fanlog.csv");
        string debugLog = Path.Combine(_tempDir, "debug.log");
        string configFile = Path.Combine(_tempDir, "nitro-controller.json");
        string zipPath = Path.Combine(_tempDir, "bundle.zip");

        File.WriteAllText(fanLog, FanDiagnosticLogger.CsvHeader + "\n");
        File.WriteAllText(debugLog, "[INFO] sample debug log");
        File.WriteAllText(configFile, "{\"SchemaVersion\":2}");

        var result = DiagnosticBundleBuilder.CreateBundle(
            zipPath,
            hardwareReport: "Model: Nitro AN515-58",
            fanLogPath: fanLog,
            debugLogPath: debugLog,
            configPath: configFile,
            externalTools: ["HWiNFO64"]);

        Assert.IsTrue(File.Exists(result.ZipPath));
        using var archive = ZipFile.OpenRead(result.ZipPath);
        var names = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("summary.txt", names);
        Assert.Contains("hardware-report.txt", names);
        Assert.Contains("fanlog.csv", names);
        Assert.Contains("debug.log", names);
        Assert.Contains("nitro-controller.json", names);
    }

    [TestMethod]
    public void WmiController_ConsecutiveSlowEcReads_RaisesExternalEcContentionEvent()
    {
        var wmi = new WmiController();
        double? reportedLatency = null;
        wmi.ExternalEcContentionDetected += (_, ms) => reportedLatency = ms;

        wmi.RecordSensorLatency(0x01, 1800.0);
        Assert.IsFalse(wmi.IsEcContentionActive);
        Assert.IsNull(reportedLatency);

        wmi.RecordSensorLatency(0x01, 5200.0);
        Assert.IsTrue(wmi.IsEcContentionActive);
        Assert.AreEqual(5200.0, reportedLatency);

        // Normal read clears contention state
        wmi.RecordSensorLatency(0x01, 25.0);
        Assert.IsFalse(wmi.IsEcContentionActive);
    }

    [TestMethod]
    public void CpuPowerLimitController_MissingRegistersMessage_MentionsThrottleStopWhenRunning()
    {
        ExternalMonitorDetector.ProcessNameProvider = () => ["explorer", "ThrottleStop"];
        string msg = CpuPowerLimitController.FormatMissingRegistersMessage();
        Assert.Contains("ThrottleStop", msg);

        ExternalMonitorDetector.ProcessNameProvider = () => ["explorer"];
        string msgNoTs = CpuPowerLimitController.FormatMissingRegistersMessage();
        Assert.Contains("Could not find CPU power registers", msgNoTs);
    }

    [TestMethod]
    public void BootLighting_FirstWritesAColorThatDiffersByOneStep()
    {
        System.Drawing.Color[] saved = [System.Drawing.Color.FromArgb(0x4A, 0, 0xFF), System.Drawing.Color.FromArgb(255, 0, 0)];
        var nudged = NitroController.Frontend.App.NudgedColors(saved);
        Assert.AreEqual(System.Drawing.Color.FromArgb(0x4A, 0, 0xFE), nudged[0]);
        Assert.AreEqual(System.Drawing.Color.FromArgb(255, 0, 1), nudged[1]);
        Assert.IsLessThan(NitroController.Frontend.App.BootLightingPassesMs.Length, NitroController.Frontend.App.BootLightingRelightPass);
    }

    [TestMethod]
    public void StartupTaskService_BuildBootLightingTaskXml_UsesBootTriggerSystemAndApplyLightingArg()
    {
        string xml = StartupTaskService.BuildBootLightingTaskXml(@"C:\Program Files\NitroController\NitroController.exe");
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        Assert.AreEqual("S-1-5-18", doc.Root!.Element(ns + "Principals")!.Element(ns + "Principal")!.Element(ns + "UserId")!.Value);
        Assert.IsNotNull(doc.Root.Element(ns + "Triggers")!.Element(ns + "BootTrigger"));
        // The task must not be stopped before its last write; waiting for the hardware takes up to 10 s.
        var limit = System.Xml.XmlConvert.ToTimeSpan(doc.Root.Element(ns + "Settings")!.Element(ns + "ExecutionTimeLimit")!.Value);
        Assert.IsGreaterThan(10_000 + NitroController.Frontend.App.BootLightingPassesMs[^1] + 30_000, limit.TotalMilliseconds);
        Assert.IsTrue(AppLogger.ShouldPersist("[BootLighting] Started 12s after Windows."));
        // Fast Startup only: other resumes leave the app running, and it restores the lighting itself.
        var query = XDocument.Parse(doc.Root.Element(ns + "Triggers")!.Element(ns + "EventTrigger")!.Element(ns + "Subscription")!.Value);
        Assert.AreEqual(StartupTaskService.FastStartupEventFilter, query.Root!.Element("Query")!.Element("Select")!.Value);
        Assert.Contains("[@Name='BootType']=1", StartupTaskService.FastStartupEventFilter);
        var exec = doc.Root.Element(ns + "Actions")!.Element(ns + "Exec")!;
        Assert.AreEqual(Path.Combine(Environment.SystemDirectory, "cmd.exe"), exec.Element(ns + "Command")!.Value);
        Assert.AreEqual(BootRuntimeCache.BuildCommandLine(@"C:\Program Files\NitroController\NitroController.exe", "--apply-lighting"),
            exec.Element(ns + "Arguments")!.Value);
    }

    [TestMethod]
    public async Task PowerMode_SilentTurboRevertByEc_UpdatesActiveModeAndDiagnosticMessage()
    {
        var hw = new TurboRevertingHardware();
        var vm = new MainViewModel(hw)
        {
            ModeReadbackDelaysMs = [10]
        };

        await vm.ApplyModeSwitchAsync(0x05);
        await Eventually.WaitAsync(() => vm.ActivePowerMode == 0x01 && vm.DiagnosticMessage.Contains("reverted", StringComparison.OrdinalIgnoreCase));

        Assert.AreEqual((byte)0x01, vm.ActivePowerMode, "Silent EC revert from Turbo to Balanced must sync ActivePowerMode.");
        Assert.Contains("reverted", vm.DiagnosticMessage, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class NoMuxStubHardware : MockHardwareService, IHardwareService
    {
        public int? FirmwareMuxMode { get; set; }
        public bool DdsSupportedFlag { get; set; }
        public new bool IsDdsAvailable => DdsSupportedFlag;
        public new bool IsDdsSupported() => DdsSupportedFlag;
        public new DdsStatus? GetDdsStatus() => DdsSupportedFlag ? new DdsStatus(true, true, default, 0, 0) : null;
        public new int? GetGpuMuxMode() => FirmwareMuxMode;
    }

    private sealed class TurboRevertingHardware : MockHardwareService, IHardwareService
    {
        private byte _mode = 0x01;
        private bool _revertedOnce;

        public new byte CurrentPowerMode => _mode;

        public new bool SetPowerMode(byte mode)
        {
            _mode = mode;
            return true;
        }

        public bool TryGetPowerMode(out byte mode)
        {
            if (_mode == 0x05 && !_revertedOnce)
            {
                _revertedOnce = true;
                _mode = 0x01; // EC silently reverts Turbo -> Balanced
            }
            mode = _mode;
            return true;
        }
    }
}
