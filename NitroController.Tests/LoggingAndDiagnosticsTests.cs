using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using NitroController.Core.Diagnostics;
using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public class LoggingAndDiagnosticsTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "NitroControllerLogDiag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [TestMethod]
    public void AppLogger_PersistsDiagnosticTaggedAndWarningMessages_AndFiltersUntaggedChatter()
    {
        string logPath = Path.Combine(_tempDir, "debug.log");
        string prevLogPath = Path.Combine(_tempDir, "debug.prev.log");

        string[] expectedPersisted =
        [
            "[DeviceVerify] Startup check: Nitro AN515-58 verified",
            "TurboKey: APGeEvent fired mode=Performance",
            "[FanControl] Applied curve target 3200 RPM",
            "[SafeQuietIdle] Entering quiet idle floor",
            "[FanWatchdog] Health check recovered",
            "[SetPowerMode-Diag] Transition Balanced -> Turbo",
            "[DirectEC] Restored EC Auto mode",
            "[PowerMode] Switched to Balanced",
            "[Startup] Initialized hardware service",
            "[Warning] EC latency spike detected",
            "WARN: Fallback path used",
            "Unexpected error while querying WMI"
        ];

        string[] expectedFiltered =
        [
            "Routine UI tick 42",
            "Refreshing dashboard labels",
            "   "
        ];

        foreach (string msg in expectedPersisted)
            AppLogger.LogToPath(logPath, prevLogPath, msg);

        foreach (string msg in expectedFiltered)
            AppLogger.LogToPath(logPath, prevLogPath, msg);

        Assert.IsTrue(File.Exists(logPath));
        string content = File.ReadAllText(logPath);

        foreach (string msg in expectedPersisted)
            Assert.Contains(msg, content);

        foreach (string msg in expectedFiltered.Where(s => !string.IsNullOrWhiteSpace(s)))
            Assert.DoesNotContain(msg, content);
    }

    [TestMethod]
    public void AppLogger_Log_WritesDiagnosticTagToDefaultDebugLog()
    {
        string marker = "[DeviceVerify] UnitTest-" + Guid.NewGuid().ToString("N");
        AppLogger.Log(marker);

        using var stream = new FileStream(AppLogger.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        string log = reader.ReadToEnd();

        Assert.Contains(marker, log);
        Assert.AreEqual("debug.prev.log", Path.GetFileName(AppLogger.PreviousLogPath));
        Assert.AreEqual(Path.GetDirectoryName(AppLogger.LogPath), Path.GetDirectoryName(AppLogger.PreviousLogPath));
    }

    [TestMethod]
    public void AppLogger_RotatesToPreviousLog_WhenExceedingMaxBytes()
    {
        string logPath = Path.Combine(_tempDir, "debug.log");
        string prevLogPath = Path.Combine(_tempDir, "debug.prev.log");

        string firstLine = "[FanControl] First entry payload " + new string('A', 120);
        string secondLine = "[FanControl] Second entry triggers rotation " + new string('B', 120);

        AppLogger.LogToPath(logPath, prevLogPath, firstLine, maxFileSizeBytes: 200);
        Assert.IsTrue(File.Exists(logPath));
        Assert.IsFalse(File.Exists(prevLogPath));

        AppLogger.LogToPath(logPath, prevLogPath, secondLine, maxFileSizeBytes: 200);
        Assert.IsTrue(File.Exists(prevLogPath), "Expected debug.log to rotate to debug.prev.log");
        Assert.IsTrue(File.Exists(logPath), "Expected fresh debug.log after rotation");

        string prevContent = File.ReadAllText(prevLogPath);
        string activeContent = File.ReadAllText(logPath);

        Assert.Contains(firstLine, prevContent);
        Assert.DoesNotContain(secondLine, prevContent);
        Assert.Contains(secondLine, activeContent);
        Assert.DoesNotContain(firstLine, activeContent);
    }

    [TestMethod]
    public void AppLogger_ConcurrentWritesWithRotation_AreThreadSafe()
    {
        string logPath = Path.Combine(_tempDir, "concurrent.log");
        string prevLogPath = Path.Combine(_tempDir, "concurrent.prev.log");

        Parallel.For(0, 40, i =>
        {
            AppLogger.LogToPath(logPath, prevLogPath, $"[DirectEC] Parallel write {i:D2} " + new string('X', 60), maxFileSizeBytes: 512);
        });

        Assert.IsTrue(File.Exists(logPath));
        Assert.IsTrue(File.Exists(prevLogPath));
    }

    [TestMethod]
    public void DiagnosticBundleBuilder_IncludesDeviceVerificationAndPreviousDebugLog()
    {
        string fanLog = Path.Combine(_tempDir, "fanlog.csv");
        string debugLog = Path.Combine(_tempDir, "debug.log");
        string prevDebugLog = Path.Combine(_tempDir, "debug.prev.log");
        string configFile = Path.Combine(_tempDir, "nitro-controller.json");
        string zipPath = Path.Combine(_tempDir, "bundle.zip");

        File.WriteAllText(fanLog, FanDiagnosticLogger.CsvHeader + "\n");
        File.WriteAllText(debugLog, "[DeviceVerify] active debug log");
        File.WriteAllText(prevDebugLog, "[FanControl] rotated previous debug log");
        File.WriteAllText(configFile, "{\"SchemaVersion\":2}");

        var verification = new DeviceVerificationResult(
            HardwareFingerprint: "Nitro AN515-58|Scala_ADH|V2.10|V1.08",
            ModelName: "Nitro AN515-58",
            FirmwareProfileName: "AN515-58 (FixedDuty)",
            IsFirstRunOrHardwareChanged: true,
            Checks:
            [
                new DeviceFeatureCheck("PowerModes", VerificationCheckStatus.Ok, "4 modes supported, active=Balanced"),
                new DeviceFeatureCheck("ModeKey", VerificationCheckStatus.Warning, "No HID listener active"),
                new DeviceFeatureCheck("FanControl", VerificationCheckStatus.Ok, "Direct-EC + WMI, calibrated")
            ],
            SummaryLine: "Nitro AN515-58 verified with 1 warning(s) (2/3 features active, profile: AN515-58 (FixedDuty))",
            DetailedLogReport: "[DeviceVerify] detailed");

        var result = DiagnosticBundleBuilder.CreateBundle(
            zipPath,
            hardwareReport: "Model: Nitro AN515-58",
            fanLogPath: fanLog,
            debugLogPath: debugLog,
            configPath: configFile,
            externalTools: ["HWiNFO64"],
            deviceVerification: verification);

        Assert.IsTrue(File.Exists(result.ZipPath));
        Assert.Contains("device-verification.txt", result.IncludedEntries);
        Assert.Contains("debug.prev.log", result.IncludedEntries);

        using var archive = ZipFile.OpenRead(result.ZipPath);
        var names = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("summary.txt", names);
        Assert.Contains("hardware-report.txt", names);
        Assert.Contains("device-verification.txt", names);
        Assert.Contains("debug.log", names);
        Assert.Contains("debug.prev.log", names);

        string verifyEntry = ReadZipEntry(archive, "device-verification.txt");
        Assert.Contains("Nitro AN515-58", verifyEntry);
        Assert.Contains("Nitro AN515-58|Scala_ADH|V2.10|V1.08", verifyEntry);
        Assert.Contains("PowerModes: Ok", verifyEntry);
        Assert.Contains("ModeKey: Warning", verifyEntry);
        Assert.Contains("FanControl: Ok", verifyEntry);

        string summaryEntry = ReadZipEntry(archive, "summary.txt");
        Assert.Contains("Nitro AN515-58|Scala_ADH|V2.10|V1.08", summaryEntry);
        Assert.Contains("PrevDebugLog Path:", summaryEntry);

        string prevDebugEntry = ReadZipEntry(archive, "debug.prev.log");
        Assert.Contains("rotated previous debug log", prevDebugEntry);
    }

    [TestMethod]
    public void DiagnosticBundleBuilder_OmitsPreviousDebugLogAndDeviceVerification_WhenAbsent()
    {
        string debugLog = Path.Combine(_tempDir, "debug.log");
        string zipPath = Path.Combine(_tempDir, "minimal-bundle.zip");
        File.WriteAllText(debugLog, "[Startup] only active debug log");

        var result = DiagnosticBundleBuilder.CreateBundle(
            zipPath,
            debugLogPath: debugLog,
            fanLogPath: Path.Combine(_tempDir, "missing-fanlog.csv"),
            previousFanLogPath: Path.Combine(_tempDir, "missing-fanlog.prev.csv"),
            configPath: Path.Combine(_tempDir, "missing-config.json"),
            externalTools: []);

        Assert.DoesNotContain("debug.prev.log", result.IncludedEntries);
        Assert.DoesNotContain("device-verification.txt", result.IncludedEntries);
    }

    private static string ReadZipEntry(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName);
        Assert.IsNotNull(entry, $"Missing ZIP entry: {entryName}");
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}
