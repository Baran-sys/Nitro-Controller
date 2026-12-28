using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Core.Hardware;

namespace NitroController.Tests;

[TestClass]
public class PreySenseDriverLifecycleTests
{
    private sealed class MockExtractor : IPreySenseDriverExtractor
    {
        public string DriverFilePath { get; set; } = @"C:\TestPath\PreySenseDriver.sys";
        public bool ExtractionResult { get; set; } = true;
        public string? ExtractionErrorMessage { get; set; }
        public int ExtractionCallCount { get; private set; }

        public bool EnsureDriverExtracted(out string? extractedPath, out string? errorMessage)
        {
            ExtractionCallCount++;
            extractedPath = ExtractionResult ? DriverFilePath : null;
            errorMessage = ExtractionErrorMessage;
            return ExtractionResult;
        }
    }

    private sealed class MockDeviceOps : IPreySenseDriverDeviceOperations
    {
        public bool IsOpen { get; set; }
        public string? OpenedPath { get; private set; }
        public int CloseDeviceCallCount { get; private set; }
        public int DisposeCallCount { get; private set; }

        public bool ServiceExistsResult { get; set; } = false;
        public int ServiceExistsCallCount { get; private set; }
        public bool ServiceIsRunning { get; set; } = false;
        public string? ServiceStatusDetail { get; set; } = "Service is STOPPED";

        public bool CreateServiceShouldSucceed { get; set; } = true;
        public string? CreateServiceErrorDetail { get; set; }
        public int CreateServiceCallCount { get; private set; }

        public bool StartServiceShouldSucceed { get; set; } = true;
        public string? StartServiceErrorDetail { get; set; }
        public int StartServiceCallCount { get; private set; }

        public bool StopServiceShouldSucceed { get; set; } = true;
        public string? StopServiceErrorDetail { get; set; }
        public int StopServiceCallCount { get; private set; }

        public bool DeleteServiceShouldSucceed { get; set; } = true;
        public int DeleteServiceCallCount { get; private set; }

        public string? ServiceBinaryPath { get; set; }

        public void OpenDevice(string devicePath)
        {
            OpenedPath = devicePath;
            IsOpen = true;
        }

        public void CloseDevice()
        {
            CloseDeviceCallCount++;
            IsOpen = false;
        }

        public bool DeviceIoControl(uint ioctlCode, ReadOnlySpan<byte> inBuffer, Span<byte> outBuffer, out uint bytesReturned)
        {
            bytesReturned = 0;
            return true;
        }

        public bool ServiceExists(string serviceName)
        {
            ServiceExistsCallCount++;
            return ServiceExistsResult;
        }

        public bool IsServiceRunning(string serviceName, out string? statusDetail)
        {
            statusDetail = ServiceStatusDetail;
            return ServiceIsRunning;
        }

        public bool TryCreateService(string serviceName, string displayName, string binaryPath, out string? errorDetail)
        {
            CreateServiceCallCount++;
            errorDetail = CreateServiceErrorDetail;
            if (CreateServiceShouldSucceed)
            {
                ServiceExistsResult = true;
                ServiceBinaryPath = binaryPath;
                return true;
            }
            return false;
        }

        public bool TryStartService(string serviceName, out string? errorDetail)
        {
            StartServiceCallCount++;
            errorDetail = StartServiceErrorDetail;
            if (StartServiceShouldSucceed)
            {
                ServiceIsRunning = true;
                return true;
            }
            return false;
        }

        public bool TryStopService(string serviceName, out string? errorDetail)
        {
            StopServiceCallCount++;
            errorDetail = StopServiceErrorDetail;
            if (StopServiceShouldSucceed)
            {
                ServiceIsRunning = false;
                return true;
            }
            return false;
        }

        public bool TryDeleteService(string serviceName, out string? errorDetail)
        {
            DeleteServiceCallCount++;
            errorDetail = null;
            if (DeleteServiceShouldSucceed)
            {
                ServiceExistsResult = false;
                return true;
            }
            return false;
        }

        public string? QueryServiceBinaryPath(string serviceName) => ServiceBinaryPath;

        public void Dispose()
        {
            DisposeCallCount++;
            CloseDevice();
        }
    }

    [TestMethod]
    public void Extractor_BundledResource_CanBeExtractedToSafeDirectory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "NitroControllerTestDriver_" + Guid.NewGuid().ToString("N"));
        try
        {
            var extractor = new PreySenseDriverExtractor(
                tempDir,
                "IntelMSR.bin",
                typeof(PreySenseDriverExtractor).Assembly,
                "NitroController.Core.Resources.PawnIO.IntelMSR.bin");
            bool extracted = extractor.EnsureDriverExtracted(out string? path, out string? err);

            Assert.IsTrue(extracted, $"Failed extraction: {err}");
            Assert.IsNotNull(path);
            Assert.IsTrue(File.Exists(path));
            Assert.IsGreaterThan(1000, new FileInfo(path).Length, "Embedded module file should not be empty");

            bool secondCall = extractor.EnsureDriverExtracted(out string? secondPath, out string? secondErr);
            Assert.IsTrue(secondCall);
            Assert.AreEqual(path, secondPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    [TestMethod]
    public void Extractor_MissingResource_ReturnsExplicitErrorMessage()
    {
        var extractor = new PreySenseDriverExtractor(
            targetDirectory: Path.GetTempPath(),
            resourceAssembly: typeof(PreySenseDriverLifecycleTests).Assembly,
            resourceName: "NonExistentResource");

        bool extracted = extractor.EnsureDriverExtracted(out string? path, out string? err);
        Assert.IsFalse(extracted);
        Assert.IsNull(path);
        StringAssert.Contains(err, "NonExistentResource");
    }

    [TestMethod]
    public void ServiceManager_RegistersAndStarts_WhenServiceDoesNotExist()
    {
        var mockOps = new MockDeviceOps
        {
            ServiceExistsResult = false,
            ServiceIsRunning = false
        };
        var mockExt = new MockExtractor();

        using var svc = new PreySenseDriverService("PreySenseDriver", mockOps, mockExt);

        bool started = svc.EnsureServiceRunning(out string? err);
        Assert.IsTrue(started, err);
        Assert.AreEqual(1, mockExt.ExtractionCallCount);
        Assert.AreEqual(1, mockOps.CreateServiceCallCount);
        Assert.AreEqual(1, mockOps.StartServiceCallCount);
        Assert.AreEqual(DriverServiceOwnership.NitroControllerOwned, svc.ServiceOwnership);
    }

    [TestMethod]
    public void ServiceManager_SecondInstance_ReusesRunningService_AndNeverStopsIt()
    {
        // Ownership is decided by a system-wide mutex, so use a name that a running copy of the app cannot hold.
        string serviceName = "PreySenseDriver_Test_" + Guid.NewGuid().ToString("N");
        var firstOps = new MockDeviceOps { ServiceExistsResult = true, ServiceIsRunning = true, ServiceBinaryPath = @"C:\TestPath\PreySenseDriver.sys" };
        var secondOps = new MockDeviceOps { ServiceExistsResult = true, ServiceIsRunning = true, ServiceBinaryPath = @"C:\TestPath\PreySenseDriver.sys" };
        var secondExt = new MockExtractor();

        using (var first = new PreySenseDriverService(serviceName, firstOps, new MockExtractor()))
        {
            Assert.IsTrue(first.EnsureServiceRunning(out string? firstError), firstError);
            Assert.AreEqual(DriverServiceOwnership.NitroControllerOwned, first.ServiceOwnership);

            using (var second = new PreySenseDriverService(serviceName, secondOps, secondExt))
            {
                Assert.IsTrue(second.EnsureServiceRunning(out string? secondError), secondError);
                Assert.AreEqual(0, secondExt.ExtractionCallCount, "Should not extract if service already running");
                Assert.AreEqual(0, secondOps.CreateServiceCallCount);
                Assert.AreEqual(0, secondOps.StartServiceCallCount);
                Assert.AreEqual(DriverServiceOwnership.ExternalAttached, second.ServiceOwnership);
            }

            Assert.AreEqual(0, secondOps.StopServiceCallCount, "The second instance must leave the service running.");
            Assert.AreEqual(0, firstOps.StopServiceCallCount);
        }

        Assert.AreEqual(1, firstOps.StopServiceCallCount, "The owning instance stops the service when it closes.");
    }

    [TestMethod]
    [DataRow(@"C:\TestPath\PreySenseDriver.sys", true, true, DisplayName = "Left behind by a killed Nitro-Controller")]
    [DataRow(@"C:\Other\PreySenseDriver.sys", true, false, DisplayName = "Another program's copy")]
    [DataRow(@"C:\TestPath\PreySenseDriver.sys", false, false, DisplayName = "FanGuard helper")]
    public void RunningService_IsStoppedOnDispose_OnlyWhenItIsOurLeftover(string registeredPath, bool canAdopt, bool expectStop)
    {
        // A name of its own, because the installed app may hold the real one while the tests run.
        string name = "NitroTest" + Guid.NewGuid().ToString("N");
        var ops = new MockDeviceOps { ServiceExistsResult = true, ServiceIsRunning = true, ServiceBinaryPath = registeredPath };
        try
        {
            PreySenseDriverService.CanAdoptRunningService = canAdopt;
            using var service = new PreySenseDriverService(name, ops, new MockExtractor());
            using (var backend = new PreySenseDriverBackend(name, ops, service))
                Assert.IsTrue(backend.Initialize(out string? error), error);
        }
        finally { PreySenseDriverService.CanAdoptRunningService = true; }

        Assert.AreEqual(expectStop, ops.StopServiceCallCount > 0);
    }

    [TestMethod]
    public void RunningService_StaysLoaded_WhileAnotherInstanceUsesIt()
    {
        string name = "NitroTest" + Guid.NewGuid().ToString("N");
        var ops = new MockDeviceOps { ServiceExistsResult = true, ServiceIsRunning = true, ServiceBinaryPath = @"C:\TestPath\PreySenseDriver.sys" };
        using var first = new PreySenseDriverService(name, ops, new MockExtractor());
        using var second = new PreySenseDriverService(name, ops, new MockExtractor());

        Assert.IsTrue(first.TryAdoptRunningService());
        Assert.IsFalse(second.TryAdoptRunningService());
    }

    [TestMethod]
    public void SafeMode_LetsNothingOpenPawnIo()
    {
        bool before = HardwareSecurityPolicy.IsAntiCheatSafeMode;
        try
        {
            HardwareSecurityPolicy.IsAntiCheatSafeMode = true;
            Assert.IsNull(PawnIoModule.TryOpen("IntelMSR", out string? error));
            StringAssert.Contains(error, "Safe Mode");

            using var temperature = new HybridCpuTemperatureProvider();
            Assert.IsNull(temperature.ReadPackageTemperature());
            Assert.AreEqual("EC WMI Fallback", temperature.ActiveSourceName);
        }
        finally { HardwareSecurityPolicy.IsAntiCheatSafeMode = before; }
    }

    [TestMethod]
    public void ServiceManager_AccessDenied_ReturnsElevationGuidance()
    {
        var mockOps = new MockDeviceOps
        {
            ServiceExistsResult = false,
            ServiceIsRunning = false,
            CreateServiceShouldSucceed = false,
            CreateServiceErrorDetail = "CreateService('PreySenseDriver') failed with Win32 Error 5 (ERROR_ACCESS_DENIED). Run Nitro-Controller as Administrator."
        };
        var mockExt = new MockExtractor();

        using var svc = new PreySenseDriverService("PreySenseDriver", mockOps, mockExt);

        bool started = svc.EnsureServiceRunning(out string? err);
        Assert.IsFalse(started);
        StringAssert.Contains(err, "ERROR_ACCESS_DENIED");
        StringAssert.Contains(err, "Administrator");
    }

    [TestMethod]
    public void ServiceManager_SignatureBlock_ReturnsClearSignatureError()
    {
        var mockOps = new MockDeviceOps
        {
            ServiceExistsResult = true,
            ServiceIsRunning = false,
            StartServiceShouldSucceed = false,
            StartServiceErrorDetail = "StartService('PreySenseDriver') failed with Win32 Error 577 (ERROR_INVALID_IMAGE_HASH). Windows signature verification failed for this driver."
        };
        var mockExt = new MockExtractor();

        using var svc = new PreySenseDriverService("PreySenseDriver", mockOps, mockExt);

        bool started = svc.EnsureServiceRunning(out string? err);
        Assert.IsFalse(started);
        StringAssert.Contains(err, "ERROR_INVALID_IMAGE_HASH");
    }

    [TestMethod]
    public void ServiceManager_AppUpgrade_UpdatesRegisteredBinaryPath()
    {
        var mockOps = new MockDeviceOps
        {
            ServiceExistsResult = true,
            ServiceIsRunning = false,
            ServiceBinaryPath = @"C:\OldPath\OldDriver.sys"
        };
        var mockExt = new MockExtractor { DriverFilePath = @"C:\NewPath\PreySenseDriver.sys" };

        using var svc = new PreySenseDriverService("PreySenseDriver", mockOps, mockExt);

        bool started = svc.EnsureServiceRunning(out string? err);
        Assert.IsTrue(started, err);
        Assert.AreEqual(1, mockOps.DeleteServiceCallCount, "Should delete obsolete service registration");
        Assert.AreEqual(1, mockOps.CreateServiceCallCount, "Should recreate with updated binary path");
        Assert.AreEqual(@"C:\NewPath\PreySenseDriver.sys", mockOps.ServiceBinaryPath);
    }

    [TestMethod]
    public void Backend_WithPreySenseDriverService_CoordinatesLifecycleAndTeardown()
    {
        var mockOps = new MockDeviceOps
        {
            ServiceExistsResult = false,
            ServiceIsRunning = false
        };
        var mockExt = new MockExtractor();
        var svc = new PreySenseDriverService("PreySenseDriver", mockOps, mockExt);

        using (var backend = new PreySenseDriverBackend("PreySenseDriver", mockOps, svc))
        {
            bool ok = backend.Initialize(out string? err, attemptStartService: true);
            Assert.IsTrue(ok, err);
            Assert.AreEqual(DriverServiceOwnership.NitroControllerOwned, backend.ServiceOwnership);
            Assert.IsTrue(backend.IsInitialized);
            Assert.AreEqual(1, mockOps.StartServiceCallCount);
        }

        Assert.AreEqual(1, mockOps.StopServiceCallCount);
    }
}
