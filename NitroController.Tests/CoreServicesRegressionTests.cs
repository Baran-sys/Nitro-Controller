using System.IO.Compression;
using System.IO.Pipes;
using System.Text.Json;
using NitroController.Core.Configuration;
using NitroController.Core.Diagnostics;
using NitroController.Core.Games;
using NitroController.Core.Services;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public sealed class CoreServicesRegressionTests
{
    private string _dir = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "NitroCore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        TelemetryCoordinator.Reset();
    }

    [TestCleanup]
    public void Cleanup()
    {
        TelemetryCoordinator.Reset();
        Directory.Delete(_dir, recursive: true);
    }

    [TestMethod]
    public void SettingsWithTheRemovedSensorLink_StillLoad()
    {
        string path = Path.Combine(_dir, "old.json");
        File.WriteAllText(path, "{\"SchemaVersion\":2,\"Fans\":{\"Turbo\":{\"ControlMode\":2,\"RampUpSeconds\":7,\"UseMaxCpuGpuSensor\":true}}}");
        Assert.AreEqual(7, new ConfigurationService(path).GetCurrent().Fans.Turbo.RampUpSeconds);
    }

    [TestMethod]
    public void HardwareReport_AsksNothingOfASleepingGpu()
    {
        var hw = new SleepingGpuHardware();
        string report = HardwareDiagnosticsReportBuilder.BuildSanitizedReport(hw, TelemetrySnapshot.Empty);
        Assert.AreEqual(0, hw.NvidiaQueries);
        Assert.Contains("Not queried (dGPU asleep or off)", report);
    }

    private sealed class SleepingGpuHardware : MockHardwareService, IHardwareService
    {
        public int NvidiaQueries;
        bool IHardwareService.IsNvidiaGpuAwake() => false;
        bool IHardwareService.IsDdsAvailable { get { NvidiaQueries++; return true; } }
        bool IHardwareService.IsDdsSupported() { NvidiaQueries++; return true; }
        NitroController.Gpu.DdsStatus? IHardwareService.GetDdsStatus() { NvidiaQueries++; return null; }
        bool IHardwareService.HasDdsBlockers() { NvidiaQueries++; return false; }
    }

    [TestMethod]
    public void DiagnosticBundle_ContainsNoUserNames()
    {
        const string name = "Ayşe Yılmaz";
        string profile = $@"C:\Users\{name}";
        string config = Path.Combine(_dir, "config.json");
        string log = Path.Combine(_dir, "debug.log");
        File.WriteAllText(config, JsonSerializer.Serialize(new
        {
            SchemaVersion = 2,
            General = new { ModeKeyProgramPath = profile + @"\Desktop\tool.exe" },
            Games = new { Profiles = new[] { new { ExecutablePath = profile + @"\Games\play.exe" } } }
        }));
        File.WriteAllText(log, $"[Startup] failed to open {profile}\\AppData\\x.json\n[FanControl] kept");

        var result = DiagnosticBundleBuilder.CreateBundle(Path.Combine(_dir, "b.zip"),
            hardwareReport: $"Path {profile}\\a", fanLogPath: Path.Combine(_dir, "none.csv"),
            debugLogPath: log, configPath: config, externalTools: []);

        using var zip = ZipFile.OpenRead(result.ZipPath);
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            string text = reader.ReadToEnd();
            Assert.DoesNotContain("Yılmaz", text, entry.FullName);
            Assert.DoesNotContain("lmaz", text, entry.FullName);
            if (entry.FullName == "debug.log") Assert.Contains("[FanControl] kept", text);
            if (entry.FullName == "nitro-controller.json")
            {
                using var json = JsonDocument.Parse(text);
                Assert.AreEqual(2, json.RootElement.GetProperty("SchemaVersion").GetInt32());
                Assert.EndsWith(@"\Games\play.exe", json.RootElement.GetProperty("Games").GetProperty("Profiles")[0].GetProperty("ExecutablePath").GetString()!);
            }
        }
    }

    [TestMethod]
    public void Sanitizer_HidesNamesInAnyCase_OnTurkishWindows()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("tr-TR");
            string text = DiagnosticReportSanitizer.Sanitize(
                @"user MISIRLI on NITRO-PC, D:\DATA\MISIRLI\x, API_KEY=abc123, SERIAL: XK12345",
                userName: "Misirli", machineName: "Nitro-pc", userProfilePath: @"D:\Data\Misirli");
            foreach (string secret in new[] { "MISIRLI", "NITRO-PC", "abc123", "XK12345" })
                Assert.DoesNotContain(secret, text);
            StringAssert.Contains(text, @"%USERPROFILE%\x");
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    [TestMethod]
    public void Sanitizer_KeepsTheModel_WhenThePcIsNamedAfterIt()
    {
        string text = DiagnosticReportSanitizer.Sanitize(
            @"Nitro-Controller on Nitro AN515-58, C:\Users\acer\file", userName: "acer", machineName: "NITRO");
        StringAssert.StartsWith(text, "Nitro-Controller on Nitro AN515-58, ");
        Assert.DoesNotContain("acer", text);
    }

    [TestMethod]
    public void Import_OfAnUnrelatedJsonFile_KeepsTheCurrentSettings()
    {
        var service = new ConfigurationService(Path.Combine(_dir, "nitro-controller.json"));
        service.Update(c => c.General.Language = "fr-FR");
        string other = Path.Combine(_dir, "package.json");
        File.WriteAllText(other, "{\"name\":\"something-else\"}");

        Assert.Throws<InvalidDataException>(() => service.ImportFromFile(other));
        Assert.AreEqual("fr-FR", service.GetCurrent().General.Language);

        File.WriteAllText(other, "{\"SchemaVersion\":2,\"Tuning\":null,\"General\":{\"Language\":\"es-ES\"}}");
        Assert.AreEqual("es-ES", service.ImportFromFile(other).General.Language);
    }

    [TestMethod]
    public void Import_KeepsWhatWasMeasuredOnThisLaptop()
    {
        static Dictionary<string, ModeTuningConfig> Factory(int watts) =>
            new[] { "Eco", "Quiet", "Balanced", "Performance", "Turbo" }.ToDictionary(name => name,
                _ => new ModeTuningConfig { CpuPl1Watts = watts, CpuPl2Watts = watts + 10, TauSeconds = 28 });
        var other = new ConfigurationService(Path.Combine(_dir, "other.json"));
        other.Update(c =>
        {
            c.Tuning.FactoryDefaults = Factory(150);
            c.Tuning.FactoryStaticCpuPl1Watts = 150;
            c.Tuning.FactoryStaticCpuPl2Watts = 160;
            c.Tuning.GpuBasePowerWatts = 175;
            c.Tuning.Quiet.CpuPl1Watts = 33;
        });
        var fresh = new ConfigurationService(Path.Combine(_dir, "fresh.json"));
        var tuning = fresh.ImportFromFile(Path.Combine(_dir, "other.json")).Tuning;
        Assert.AreEqual(150, tuning.FactoryStaticCpuPl1Watts, "Nothing was measured here yet.");

        var service = new ConfigurationService(Path.Combine(_dir, "nitro-controller.json"));
        service.Update(c =>
        {
            c.Tuning.FactoryDefaults = Factory(45);
            c.Tuning.FactoryStaticCpuPl1Watts = 45;
            c.Tuning.FactoryStaticCpuPl2Watts = 55;
            c.Tuning.GpuBasePowerWatts = 85;
        });
        service.ImportFromFile(Path.Combine(_dir, "other.json"));
        tuning = service.Reload().Tuning;
        Assert.AreEqual(45, tuning.FactoryDefaults["Turbo"].CpuPl1Watts);
        Assert.AreEqual(45, tuning.FactoryStaticCpuPl1Watts);
        Assert.AreEqual(85, tuning.GpuBasePowerWatts);
        Assert.AreEqual(33, tuning.Quiet.CpuPl1Watts, "The preferences come from the file.");
    }

    [TestMethod]
    public void GpuThermalTarget_IsTriedAgain_WhenTheDriverIsNotReadyAfterWaking()
    {
        var notReady = new NitroController.Gpu.GpuThermalTargetResult(false, "not ready");
        NitroController.Gpu.GpuThermalTargetController.Flush(75, _ => notReady);
        Assert.IsTrue(NitroController.Gpu.GpuThermalTargetController.HasPendingTarget, "One failed try must not lose the limit.");

        NitroController.Gpu.GpuThermalTargetController.Flush(75, _ => new(true, "ok", 75));
        Assert.IsFalse(NitroController.Gpu.GpuThermalTargetController.HasPendingTarget);

        // A GPU without this setting must not be asked forever. Apply clears the pending target before each try.
        for (int i = 0; i < 4; i++) NitroController.Gpu.GpuThermalTargetController.Flush(75, _ => notReady);
        Assert.IsTrue(NitroController.Gpu.GpuThermalTargetController.HasPendingTarget);
        NitroController.Gpu.GpuThermalTargetController.Flush(75, _ => new(true, "ok", 75));
    }

    [TestMethod]
    public void SettingsFile_IsSaved_WhenWindowsDeniesAccessForAMoment()
    {
        string dir = Directory.CreateTempSubdirectory("nitro-denied").FullName;
        string path = Path.Combine(dir, "settings.json");
        try
        {
            File.WriteAllText(path, "old");
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var unlock = Task.Run(async () =>
            {
                await Task.Delay(60);
                File.SetAttributes(path, FileAttributes.Normal);
            });

            NitroController.Core.Configuration.AtomicJsonDocumentStore.WriteAtomic(path, "new", "settings.json");
            unlock.Wait();

            Assert.AreEqual("new", File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public async Task Save_WaitsForAnotherProgramToReleaseTheFile()
    {
        string path = Path.Combine(_dir, "nitro-controller.json");
        var service = new ConfigurationService(path);
        service.Update(c => c.General.Language = "fr-FR");

        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => { await Task.Delay(60); reader.Dispose(); });
        service.Update(c => c.General.Language = "es-ES");
        await release;
        Assert.AreEqual("es-ES", new ConfigurationService(path).GetCurrent().General.Language);
    }

    [TestMethod]
    public async Task CliServer_ServesTheNextClient_WhenOneConnectsAndStalls()
    {
        string pipe = "NitroTest-" + Guid.NewGuid().ToString("N");
        using var service = new CliIpcService(pipe, TimeSpan.FromMilliseconds(200));
        service.StartServer(_ => Task.FromResult("OK"));
        using var stalled = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await stalled.ConnectAsync(3000);

        var (connected, response) = await CliIpcService.SendCommandAsync(new CliCommand(CliCommandKind.Status), pipe, 5000);
        Assert.IsTrue(connected);
        Assert.AreEqual("OK", response);
    }

    [TestMethod]
    public void OverlayHeartbeatFault_DoesNotStopSensorReadings()
    {
        int reads = 0;
        TelemetryCoordinator.ConfigureSampler(() =>
        {
            Interlocked.Increment(ref reads);
            return TelemetrySnapshot.Empty with { IsValid = true, TimestampTicks = 1 };
        });
        TelemetryCoordinator.Heartbeat += () => throw new InvalidOperationException("overlay");
        TelemetryCoordinator.SetDemand(TelemetryDemand.FanController, true);
        TelemetryCoordinator.RunMasterCycle();
        Assert.AreEqual(1, reads);
    }

    [TestMethod]
    public void Logs_KeepRecording_WhileThePreviousFileIsOpenElsewhere()
    {
        string log = Path.Combine(_dir, "debug.log"), previous = Path.Combine(_dir, "debug.prev.log");
        string csv = Path.Combine(_dir, "fan.csv"), previousCsv = Path.Combine(_dir, "fan.prev.csv");
        File.WriteAllText(log, new string('x', 300));
        File.WriteAllText(csv, new string('x', 300));
        File.WriteAllText(previous, "old");
        File.WriteAllText(previousCsv, "old");
        using (new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (new FileStream(previousCsv, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AppLogger.LogToPath(log, previous, "[FanControl] still here", maxFileSizeBytes: 200);
            new FanDiagnosticLogger(csv, maxFileSizeBytes: 200, enabled: true)
                .Log("Turbo", "Custom", 60, 50, 0, 0, 0, 0, 0, 0, "ok", false);
        }
        Assert.Contains("still here", File.ReadAllText(log));
        Assert.Contains("Turbo", File.ReadAllText(csv));
    }

    [TestMethod]
    public void DebugLog_KeepsLinesWrittenByAHelperProcess()
    {
        string id = Guid.NewGuid().ToString("N");
        AppLogger.Error("before " + id);
        using (var other = new FileStream(AppLogger.LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        using (var writer = new StreamWriter(other))
            writer.WriteLine("helper " + id);
        AppLogger.Error("after " + id);

        using var stream = new FileStream(AppLogger.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        string text = reader.ReadToEnd();
        Assert.Contains("helper " + id, text);
        Assert.Contains("after " + id, text);
    }

    [TestMethod]
    public void SteamScan_SkipsOnlyTheManifestSteamIsWriting()
    {
        string apps = Path.Combine(_dir, "steamapps");
        foreach (string game in new[] { "Alpha", "Beta" })
        {
            Directory.CreateDirectory(Path.Combine(apps, "common", game));
            File.WriteAllText(Path.Combine(apps, "common", game, game + ".exe"), "x");
            File.WriteAllText(Path.Combine(apps, $"appmanifest_{game}.acf"),
                $"\"appid\" \"1\" \"name\" \"{game}\" \"installdir\" \"{game}\"");
        }
        using var busy = new FileStream(Path.Combine(apps, "appmanifest_Alpha.acf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.AreEqual("Beta", AutoGameScanner.ScanSteam(_dir).Single().DisplayName);
    }
}
