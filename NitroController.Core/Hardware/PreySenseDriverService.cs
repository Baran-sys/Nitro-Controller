using System;
using System.IO;
using System.Threading;

namespace NitroController.Core.Hardware;

public interface IPreySenseDriverService : IDisposable
{
    string ServiceName { get; }
    string DevicePath { get; }
    DriverServiceOwnership ServiceOwnership { get; }
    bool IsRunning { get; }
    bool EnsureServiceRunning(out string? errorMessage);
    bool StopServiceIfOwned(out string? errorMessage);

    /// <summary>
    /// Takes over a running service that a killed Nitro-Controller left behind, so it is stopped again later.
    /// Returns false when it belongs to another program or another instance still uses it.
    /// </summary>
    bool TryAdoptRunningService() => false;
}

public class PreySenseDriverService : IPreySenseDriverService
{
    public const string DefaultServiceName = "PreySenseDriver";
    public const string DefaultDisplayName = "PreySense Driver";
    /// <summary>Off in the FanGuard helper: it only borrows the driver, and a restarted app may already use it.</summary>
    public static bool CanAdoptRunningService { get; set; } = true;

    private readonly string _serviceName;
    private readonly string _devicePath;
    private readonly IPreySenseDriverDeviceOperations _deviceOps;
    private readonly IPreySenseDriverExtractor _extractor;
    private readonly object _lock = new();

    private DriverServiceOwnership _serviceOwnership = DriverServiceOwnership.Unknown;
    private Mutex? _instanceMutex;
    private bool _hasInstanceOwnership;
    private bool _disposed;

    public string ServiceName => _serviceName;
    public string DevicePath => _devicePath;
    public DriverServiceOwnership ServiceOwnership => _serviceOwnership;

    public bool IsRunning => _deviceOps.IsServiceRunning(_serviceName, out _);

    public PreySenseDriverService(
        string serviceName = DefaultServiceName,
        IPreySenseDriverDeviceOperations? deviceOps = null,
        IPreySenseDriverExtractor? extractor = null)
    {
        _serviceName = string.IsNullOrWhiteSpace(serviceName) ? DefaultServiceName : serviceName;
        if (_serviceName.StartsWith(@"\\.\"))
        {
            _devicePath = _serviceName;
            _serviceName = _serviceName.Substring(4);
        }
        else
        {
            _devicePath = @"\\.\" + _serviceName;
        }

        _deviceOps = deviceOps ?? new Win32PreySenseDriverDeviceOperations();
        _extractor = extractor ?? new PreySenseDriverExtractor();
    }

    private void EnsureInstanceRegistration()
    {
        if (_instanceMutex != null)
            return;

        try
        {
            string mutexName = SharedLockNames.For("PreySense_DriverService_") + _serviceName;
            _instanceMutex = new Mutex(initiallyOwned: false, name: mutexName, out bool createdNew);
            _hasInstanceOwnership = createdNew;
        }
        catch
        {
            try
            {
                string localMutexName = @"PreySense_DriverService_" + _serviceName;
                _instanceMutex = new Mutex(initiallyOwned: false, name: localMutexName, out bool createdNew);
                _hasInstanceOwnership = createdNew;
            }
            catch
            {
                _hasInstanceOwnership = false;
            }
        }
    }

    public bool TryAdoptRunningService()
    {
        lock (_lock)
        {
            if (_disposed)
                return false;

            EnsureInstanceRegistration();
            return AdoptRunningServiceLocked();
        }
    }

    private bool AdoptRunningServiceLocked()
    {
        if (_serviceOwnership != DriverServiceOwnership.Unknown)
            return _serviceOwnership == DriverServiceOwnership.NitroControllerOwned;

        // Another program may ship the same driver under the same name; only our own file is ours to stop.
        bool ours = CanAdoptRunningService
            && _hasInstanceOwnership
            && _deviceOps.IsServiceRunning(_serviceName, out _)
            && _extractor.DriverFilePath is { Length: > 0 } ownPath
            && string.Equals(_deviceOps.QueryServiceBinaryPath(_serviceName), ownPath, StringComparison.OrdinalIgnoreCase);
        _serviceOwnership = ours ? DriverServiceOwnership.NitroControllerOwned : DriverServiceOwnership.ExternalAttached;
        return ours;
    }

    public bool EnsureServiceRunning(out string? errorMessage)
    {
        errorMessage = null;

        lock (_lock)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PreySenseDriverService));

            EnsureInstanceRegistration();

            if (_deviceOps.IsServiceRunning(_serviceName, out _))
            {
                AdoptRunningServiceLocked();
                return true;
            }

            if (!_extractor.EnsureDriverExtracted(out string? extractedPath, out string? extractError))
            {
                errorMessage = "Failed to extract bundled driver: " + extractError;
                return false;
            }

            if (!_deviceOps.ServiceExists(_serviceName))
            {
                if (!_deviceOps.TryCreateService(_serviceName, DefaultDisplayName, extractedPath!, out string? createError))
                {
                    errorMessage = $"Failed to register driver service '{_serviceName}': {createError}";
                    return false;
                }
            }
            else
            {
                string? registeredPath = _deviceOps.QueryServiceBinaryPath(_serviceName);
                if (!string.IsNullOrWhiteSpace(registeredPath) &&
                    !string.Equals(registeredPath, extractedPath, StringComparison.OrdinalIgnoreCase))
                {
                    _deviceOps.TryStopService(_serviceName, out _);
                    _deviceOps.TryDeleteService(_serviceName, out _);
                    if (!_deviceOps.TryCreateService(_serviceName, DefaultDisplayName, extractedPath!, out string? recreateError))
                    {
                        errorMessage = $"Failed to update driver service '{_serviceName}': {recreateError}";
                        return false;
                    }
                }
            }

            if (!_deviceOps.TryStartService(_serviceName, out string? startError))
            {
                errorMessage = $"Failed to start driver service '{_serviceName}': {startError}";
                return false;
            }

            _serviceOwnership = DriverServiceOwnership.NitroControllerOwned;
            return true;
        }
    }

    public bool StopServiceIfOwned(out string? errorMessage)
    {
        errorMessage = null;

        lock (_lock)
        {
            if (_serviceOwnership != DriverServiceOwnership.NitroControllerOwned)
            {
                return true;
            }

            bool stopped = _deviceOps.TryStopService(_serviceName, out string? stopErr);
            if (!stopped)
            {
                errorMessage = stopErr;
                return false;
            }

            return true;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (!_disposed)
            {
                try
                {
                    StopServiceIfOwned(out _);
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }

                if (_instanceMutex != null)
                {
                    try
                    {
                        _instanceMutex.Dispose();
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    _instanceMutex = null;
                }

                _disposed = true;
            }
        }
    }
}
