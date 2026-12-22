using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PreySense.Battery;
using PreySense.Core.Hardware;
using PreySense.Core.Services;
using PreySense.Frontend.Services;
using PreySense.Mode;
using PreySense.Overlay;

namespace PreySense.Tests;

[TestClass]
public class V351RemediationTests
{
    [TestMethod]
    public void UpdateCheckService_SanitizeFileToken_BlocksPathTraversal()
    {
        Assert.AreEqual("v3.5.1", UpdateCheckService.SanitizeFileToken("v3.5.1"));
        string evil = UpdateCheckService.SanitizeFileToken(@"..\..\Windows\System32\evil");
        Assert.DoesNotContain("\\", evil);
        Assert.DoesNotContain("/", evil);
        Assert.DoesNotStartWith(".", evil);
        Assert.AreEqual("update", UpdateCheckService.SanitizeFileToken("..."));
    }

    [TestMethod]
    public void UpdateCheckService_UrlValidation_RejectsUntrustedHosts()
    {
        Assert.IsTrue(UpdateCheckService.IsAllowedReleasePageUrl("https://github.com/Baran-sys/Nitro-Controller/releases/tag/v3.6.0"));
        Assert.IsFalse(UpdateCheckService.IsAllowedReleasePageUrl("http://github.com/Baran-sys/Nitro-Controller/releases"));
        Assert.IsFalse(UpdateCheckService.IsAllowedReleasePageUrl("https://evil.example.com/PreySense.exe"));
        Assert.IsTrue(UpdateCheckService.IsAllowedDownloadUrl("https://github.com/Baran-sys/Nitro-Controller/releases/download/v3.6.0/PreySense.exe"));
        Assert.IsTrue(UpdateCheckService.IsAllowedDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset-123/PreySense.exe"));
        Assert.IsFalse(UpdateCheckService.IsAllowedDownloadUrl("https://attacker.tld/PreySense.exe"));
    }

    [TestMethod]
    public void PawnIoSetupService_UrlValidationAndSignatureCheck()
    {
        Assert.IsTrue(PawnIoSetupService.IsAllowedPawnIoDownloadUrl("https://github.com/namazso/PawnIO.Setup/releases/download/v2.0/PawnIO_setup.exe"));
        Assert.IsFalse(PawnIoSetupService.IsAllowedPawnIoDownloadUrl("https://evil.example.com/PawnIO_setup.exe"));

        string tempFile = Path.Combine(Path.GetTempPath(), $"unsigned_test_{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(tempFile, [0x4D, 0x5A, 0x90, 0x00]);
        try
        {
            Assert.IsFalse(PawnIoSetupService.VerifyAuthenticodeSignature(tempFile, out _, out string err));
            Assert.IsFalse(string.IsNullOrWhiteSpace(err));
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [TestMethod]
    public async Task FanGuardClient_SleepPausePreventsFalseRecoveryUntilBye()
    {
        string pipeName = $"PreySense_Test_FanGuard_{Guid.NewGuid():N}";
        bool restored = false;

        using var server = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var clientTask = Task.Run(() => FanGuardClient.Run(
            parentPid: 0,
            pipeName: pipeName,
            restoreFansToAuto: () => restored = true,
            heartbeatTimeoutMs: 250));

        await server.WaitForConnectionAsync();
        byte[] pauseBytes = Encoding.ASCII.GetBytes("PAUSE\n");
        await server.WriteAsync(pauseBytes);
        await server.FlushAsync();

        // Wait longer than heartbeatTimeoutMs while paused — must NOT trigger recovery.
        await Task.Delay(500);
        Assert.IsFalse(restored, "PAUSE should suspend heartbeat expiration during sleep.");

        byte[] resumeBye = Encoding.ASCII.GetBytes("RESUME\nBYE\n");
        await server.WriteAsync(resumeBye);
        await server.FlushAsync();

        bool triggered = await clientTask;
        Assert.IsFalse(triggered);
        Assert.IsFalse(restored);
    }

    [TestMethod]
    public void EtwFpsMonitor_ComputeFrameStats_Calculates1PercentAnd01PercentLows()
    {
        // 99 frames at 10 ms (100 FPS) + 1 hitch at 50 ms (20 FPS)
        double[] deltas = new double[100];
        Array.Fill(deltas, 10.0);
        deltas[99] = 50.0;

        var stats = EtwFpsMonitor.ComputeFrameStats(deltas);
        Assert.IsTrue(double.IsFinite(stats.Fps) && stats.Fps > 90 && stats.Fps < 100);
        Assert.AreEqual(20.0, stats.OnePercentLowFps, 1.0);
        Assert.AreEqual(20.0, stats.PointOnePercentLowFps, 1.0);
    }

    [TestMethod]
    public void CompalEcProfileRegistry_ValidatesBoundsAndForcesLiveQualification()
    {
        const string json = """
        [
          {
            "profileId": "custom-an515-test",
            "modelToken": "AN515-99",
            "expectedBaseBoard": "TestBoard",
            "ecVersion": "1.00",
            "expectedMmioBaseHex": "0xFE0B0800",
            "maxDirectLevel": 79,
            "cpuFlagsXramHex": "0xF506",
            "cpuLevelXramHex": "0xF525",
            "gpuFlagsXramHex": "0xF52D",
            "gpuLevelXramHex": "0xF54C"
          },
          {
            "profileId": "evil-out-of-range",
            "modelToken": "AN515-99",
            "ecVersion": "1.00",
            "expectedMmioBaseHex": "0x00001000",
            "maxDirectLevel": 79,
            "cpuFlagsXramHex": "0xF506",
            "cpuLevelXramHex": "0xF525",
            "gpuFlagsXramHex": "0xF52D",
            "gpuLevelXramHex": "0xF54C"
          }
        ]
        """;

        var rejected = new List<string>();
        var profiles = CompalEcProfileRegistry.LoadExternalJson(json, rejected);
        Assert.HasCount(1, profiles);
        Assert.HasCount(1, rejected);
        Assert.IsTrue(profiles[0].RequiresLiveQualification, "External JSON profiles must always require live qualification.");
        Assert.AreEqual(0xFE0B0800UL, profiles[0].ExpectedMmioBase);
    }

    [TestMethod]
    public void CompalEcMmioReader_ChannelsSwapped_MapsCpuAndGpuRpmsCorrectly()
    {
        var fakeMem = new FakeByteMemory();
        ulong baseAddr = 0xFE0B0800UL;
        // Write Fan1 (OffsetCpuFanRpm=0x13) = 2100 RPM, Fan2 (OffsetGpuFanRpm=0x15) = 3400 RPM
        fakeMem.WriteU16(baseAddr + CompalEcMmioReader.OffsetCpuFanRpm, 2100);
        fakeMem.WriteU16(baseAddr + CompalEcMmioReader.OffsetGpuFanRpm, 3400);

        Assert.IsTrue(CompalEcMmioReader.TryProbe(fakeMem, baseAddr, 0x1000, out var normal, out _, probeExtendedRegion: false, channelsSwapped: false));
        Assert.AreEqual((ushort)2100, normal!.CpuFanRpm);
        Assert.AreEqual((ushort)3400, normal.GpuFanRpm);

        Assert.IsTrue(CompalEcMmioReader.TryProbe(fakeMem, baseAddr, 0x1000, out var swapped, out _, probeExtendedRegion: false, channelsSwapped: true));
        Assert.AreEqual((ushort)3400, swapped!.CpuFanRpm);
        Assert.AreEqual((ushort)2100, swapped.GpuFanRpm);
    }

    [TestMethod]
    public void AcerServiceDebloater_AllowlistExcludesProtectedAudioAndDriverServices()
    {
        var names = AcerServiceDebloater.GetAllAcerServiceNames();
        Assert.IsFalse(names.Contains("DtsApo4Service", StringComparer.OrdinalIgnoreCase));
        Assert.IsFalse(names.Contains("PreySense", StringComparer.OrdinalIgnoreCase));
        Assert.IsFalse(names.Contains("AcerApplicationBaseDriver_Device", StringComparer.OrdinalIgnoreCase));
        Assert.IsTrue(names.Contains("PredatorSenseService", StringComparer.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void KeepAwakeController_PowerCreateRequestLifecycle_WorksCleanly()
    {
        KeepAwakeController.ReleaseAll();
        Assert.IsFalse(KeepAwakeController.IsActive);

        Assert.IsTrue(KeepAwakeController.SetCalibrationWakeLock(true));
        Assert.IsTrue(KeepAwakeController.IsActive);

        Assert.IsTrue(KeepAwakeController.SetUserKeepAwake(true));
        Assert.IsTrue(KeepAwakeController.SetCalibrationWakeLock(false));
        Assert.IsTrue(KeepAwakeController.IsActive);

        KeepAwakeController.ReleaseAll();
        Assert.IsFalse(KeepAwakeController.IsActive);
    }

    [TestMethod]
    public void GameProfile_CopyPreservesExtendedFields()
    {
        var p = new GameProfile
        {
            ExecutablePath = @"C:\Games\Test.exe",
            DisplayName = "Test",
            PowerMode = 5,
            FanControlModeOverride = "Max",
            GpuThermalTargetCelsius = 80,
            KeyboardLightingOff = true,
            DtsPresetKey = "APO4-Game3"
        };

        var copy = p.Copy();
        Assert.AreEqual("Max", copy.FanControlModeOverride);
        Assert.AreEqual(80, copy.GpuThermalTargetCelsius);
        Assert.IsTrue(copy.KeyboardLightingOff);
        Assert.AreEqual("APO4-Game3", copy.DtsPresetKey);
    }

    [TestMethod]
    public void StartupTaskService_IsPathTrustedForSystemTask_BlocksUserWritablePortablePaths()
    {
        string userDesktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PreySense.exe");
        string tempPath = Path.Combine(Path.GetTempPath(), "PreySense.exe");
        Assert.IsFalse(StartupTaskService.IsPathTrustedForSystemTask(userDesktop));
        Assert.IsFalse(StartupTaskService.IsPathTrustedForSystemTask(tempPath));
        Assert.IsFalse(StartupTaskService.IsPathTrustedForSystemTask(null));
    }

    [TestMethod]
    public void AmdRyzenSmuController_WattsToMilliwatts_ClampsSafely()
    {
        Assert.AreEqual(5000u, AmdRyzenSmuController.WattsToMilliwatts(1));
        Assert.AreEqual(45000u, AmdRyzenSmuController.WattsToMilliwatts(45));
        Assert.AreEqual(150000u, AmdRyzenSmuController.WattsToMilliwatts(999));
    }

    [TestMethod]
    public void DeviceHelper_ClassifyDiscreteGpuVendor_DistinguishesDiscreteFromIntegrated()
    {
        Assert.AreEqual(PreySense.Helpers.DeviceHelper.DiscreteGpuVendor.Nvidia,
            PreySense.Helpers.DeviceHelper.ClassifyDiscreteGpuVendor(@"PCI\VEN_10DE&DEV_25A0", "NVIDIA GeForce RTX 3050 Ti Laptop GPU"));
        Assert.AreEqual(PreySense.Helpers.DeviceHelper.DiscreteGpuVendor.AmdRadeon,
            PreySense.Helpers.DeviceHelper.ClassifyDiscreteGpuVendor(@"PCI\VEN_1002&DEV_7480", "AMD Radeon RX 7600S"));
        Assert.AreEqual(PreySense.Helpers.DeviceHelper.DiscreteGpuVendor.None,
            PreySense.Helpers.DeviceHelper.ClassifyDiscreteGpuVendor(@"PCI\VEN_1002&DEV_15BF", "AMD Radeon 780M Graphics"));
        Assert.AreEqual(PreySense.Helpers.DeviceHelper.DiscreteGpuVendor.IntelArc,
            PreySense.Helpers.DeviceHelper.ClassifyDiscreteGpuVendor(@"PCI\VEN_8086&DEV_5690", "Intel(R) Arc(TM) A730M Graphics"));
        Assert.AreEqual(PreySense.Helpers.DeviceHelper.DiscreteGpuVendor.None,
            PreySense.Helpers.DeviceHelper.ClassifyDiscreteGpuVendor(@"PCI\VEN_8086&DEV_46A6", "Intel(R) Iris(R) Xe Graphics"));
    }

    [TestMethod]
    public void OpenRgbSdkClient_BuildPacketHeader_EncodesMagicAndLittleEndianFields()
    {
        byte[] hdr = PreySense.Core.Rgb.OpenRgbSdkClient.BuildPacketHeader(2, 50, 10);
        Assert.HasCount(16, hdr);
        Assert.AreEqual((byte)'O', hdr[0]);
        Assert.AreEqual((byte)'R', hdr[1]);
        Assert.AreEqual((byte)'G', hdr[2]);
        Assert.AreEqual((byte)'B', hdr[3]);
        Assert.AreEqual(2u, BitConverter.ToUInt32(hdr, 4));
        Assert.AreEqual(50u, BitConverter.ToUInt32(hdr, 8));
        Assert.AreEqual(10u, BitConverter.ToUInt32(hdr, 12));
    }

    private sealed class FakeByteMemory : IPhysicalMemoryByteAccess
    {
        private readonly Dictionary<ulong, byte> _mem = new();
        public void WriteU16(ulong addr, ushort val)
        {
            _mem[addr] = (byte)(val & 0xFF);
            _mem[addr + 1] = (byte)((val >> 8) & 0xFF);
        }
        public bool ReadPhysicalByte(ulong physicalAddress, out byte value)
        {
            _mem.TryGetValue(physicalAddress, out value);
            return true;
        }
        public bool WritePhysicalByte(ulong physicalAddress, byte value)
        {
            _mem[physicalAddress] = value;
            return true;
        }
        public void Dispose() { }
    }
}
