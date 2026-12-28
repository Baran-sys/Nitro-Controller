namespace NitroController.Core.Hardware;

/// <summary>Owns the application's single PawnIO CPU driver connection.</summary>
public static class CpuDriverRuntime
{
    private static readonly object Gate = new();
    private static PawnIoCpuDriverBackend? _backend;
    private static PreySenseDriverBackend? _directEcMmio;
    private static bool _directEcMmioAttempted;
    private static long _lastFailedMmioAttemptTick;
    private static CpuTelemetryReader? _telemetry;
    private static CpuPowerLimitController? _powerLimits;
    private static readonly Lazy<HybridCpuTemperatureProvider> _temperatureProvider = new(() => new HybridCpuTemperatureProvider(), true);
    // Survives a driver restart (Safe Mode on and off): the register keeps its value while the driver is closed.
    private static bool _customMsrLimitsLeft;
    private static bool _attempted;
    private static bool _disposed;
    private static long _lastFailedAttemptTick;
    private const long RetryCooldownMs = 5000;
    public static string Status { get; private set; } = "PawnIO driver has not been initialized.";

    public static CpuTelemetryReader? Telemetry { get { Initialize(); return _telemetry; } }
    public static CpuPowerLimitController? PowerLimits { get { Initialize(); return _powerLimits; } }
    /// <summary>The controller only if the driver is already open. Never loads the driver.</summary>
    public static CpuPowerLimitController? PowerLimitsIfInitialized { get { lock (Gate) return _powerLimits; } }
    public static PawnIoCpuDriverBackend? Backend { get { Initialize(); return _backend; } }
    public static HybridCpuTemperatureProvider TemperatureProvider => _temperatureProvider.Value;
    public static string DirectEcMmioStatus { get; private set; } = "Direct-EC MMIO driver not requested.";

    /// <summary>
    /// On-demand physical MMIO backend used exclusively for Compal Direct-EC (0 RPM / N-step PWM) on verified models.
    /// Never loaded unless Direct-EC is actually requested, keeping normal operation 100% PawnIO-only.
    /// </summary>
    public static IPhysicalMemoryByteAccess? DirectEcMmioBackend { get { InitializeDirectEcMmio(); return _directEcMmio; } }

    /// <summary>Returns the Direct-EC MMIO backend only if it was already initialized (never triggers a driver load).</summary>
    public static IPhysicalMemoryByteAccess? DirectEcMmioBackendIfInitialized
    {
        get { lock (Gate) return _directEcMmio; }
    }

    public static bool IsPawnIoAvailable => PawnIoModule.IsLibraryAvailable;

    /// <summary>Clears failed-init cooldown after runtime PawnIO installation so driver features activate immediately.</summary>
    public static void ResetForReinitialization()
    {
        lock (Gate)
        {
            if (_disposed) return;
            if (_backend == null)
            {
                _attempted = false;
                _lastFailedAttemptTick = 0;
                if (Status.StartsWith("Disabled (Anti-Cheat Safe Mode", StringComparison.Ordinal))
                    Status = "PawnIO driver has not been initialized.";
            }
            if (_directEcMmio == null)
            {
                _directEcMmioAttempted = false;
                _lastFailedMmioAttemptTick = 0;
                if (DirectEcMmioStatus.StartsWith("Disabled (Anti-Cheat Safe Mode", StringComparison.Ordinal))
                    DirectEcMmioStatus = "Direct-EC MMIO driver not requested.";
            }
        }
        // Outside the gate: a temperature reading holds the provider's lock while it asks for Telemetry above.
        if (_temperatureProvider.IsValueCreated)
            _temperatureProvider.Value.ResetForReinitialization();
    }

    /// <summary>
    /// Applies the stored Safe Mode choice at start-up. Settings that cannot be read count as "on":
    /// a command-line run must not load the driver for someone who may have turned it off.
    /// </summary>
    public static void ApplyStoredSafeMode(Func<bool> readStored)
    {
        bool safe = true;
        try { safe = readStored(); }
        catch (Exception ex) { AppLogger.Error($"[AntiCheatSafeMode] Settings could not be read, so the driver stays off: {ex.Message}"); }
        if (safe) ApplyAntiCheatSafeMode(true);
    }

    /// <summary>
    /// Applies Anti-Cheat Safe Mode (pure userspace). When enabled, immediately disposes any
    /// active kernel driver handles without permanently marking the runtime disposed so toggling
    /// back off later allows clean reinitialization.
    /// </summary>
    public static void ApplyAntiCheatSafeMode(bool enabled)
    {
        HardwareSecurityPolicy.SetAntiCheatSafeMode(enabled);

        if (enabled)
        {
            lock (Gate)
            {
                try { _telemetry?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { _backend?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { _directEcMmio?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                _telemetry = null;
                _customMsrLimitsLeft |= _powerLimits?.HasCustomMsrLimits == true;
                _powerLimits = null;
                _backend = null;
                _directEcMmio = null;
                _attempted = false;
                _lastFailedAttemptTick = 0;
                _directEcMmioAttempted = false;
                _lastFailedMmioAttemptTick = 0;
                Status = "Disabled (Anti-Cheat Safe Mode — pure userspace).";
                DirectEcMmioStatus = "Disabled (Anti-Cheat Safe Mode — pure userspace).";
            }
            if (_temperatureProvider.IsValueCreated)
                _temperatureProvider.Value.CloseDriver();
        }
        else
        {
            lock (Gate)
            {
                if (_backend == null && Status.StartsWith("Disabled (Anti-Cheat Safe Mode", StringComparison.Ordinal))
                    Status = "PawnIO driver has not been initialized.";
                if (_directEcMmio == null && DirectEcMmioStatus.StartsWith("Disabled (Anti-Cheat Safe Mode", StringComparison.Ordinal))
                    DirectEcMmioStatus = "Direct-EC MMIO driver not requested.";
            }
            ResetForReinitialization();
        }
    }

    private static void Initialize()
    {
        lock (Gate)
        {
            if (_disposed || _backend != null) return;
            if (HardwareSecurityPolicy.IsAntiCheatSafeMode)
            {
                Status = "Disabled (Anti-Cheat Safe Mode — pure userspace).";
                return;
            }
            if (_attempted)
            {
                if (Environment.TickCount64 - _lastFailedAttemptTick < RetryCooldownMs)
                    return;
            }
            _attempted = true;
            var backend = new PawnIoCpuDriverBackend();
            try
            {
                if (!backend.Initialize(out var error))
                {
                    Status = error ?? "PawnIO driver is not installed.";
                    backend.Dispose();
                    _lastFailedAttemptTick = Environment.TickCount64;
                    return;
                }
                _telemetry = new CpuTelemetryReader(backend);
                _powerLimits = new CpuPowerLimitController(backend) { HasCustomMsrLimits = _customMsrLimitsLeft };
                _customMsrLimitsLeft = false;
                _backend = backend;
                Status = $"PawnIO ({backend.ActiveModuleName}) is ready.";
            }
            catch (Exception ex)
            {
                backend.Dispose();
                _lastFailedAttemptTick = Environment.TickCount64;
                Status = $"PawnIO initialization failed: {ex.Message}";
            }
        }
    }

    private static void InitializeDirectEcMmio()
    {
        lock (Gate)
        {
            if (_disposed || _directEcMmio != null) return;
            if (HardwareSecurityPolicy.IsAntiCheatSafeMode)
            {
                DirectEcMmioStatus = "Disabled (Anti-Cheat Safe Mode — pure userspace).";
                return;
            }
            if (_directEcMmioAttempted && Environment.TickCount64 - _lastFailedMmioAttemptTick < RetryCooldownMs)
                return;
            _directEcMmioAttempted = true;
            var mmio = new PreySenseDriverBackend();
            try
            {
                if (!mmio.Initialize(out var error, attemptStartService: true))
                {
                    DirectEcMmioStatus = error ?? "Direct-EC MMIO driver failed to initialize.";
                    mmio.Dispose();
                    _lastFailedMmioAttemptTick = Environment.TickCount64;
                    return;
                }
                _directEcMmio = mmio;
                DirectEcMmioStatus = "Direct-EC MMIO driver ready.";
            }
            catch (Exception ex)
            {
                mmio.Dispose();
                _lastFailedMmioAttemptTick = Environment.TickCount64;
                DirectEcMmioStatus = $"Direct-EC MMIO driver failed: {ex.Message}";
            }
        }
    }

    public static void Dispose()
    {
        if (_temperatureProvider.IsValueCreated)
            _temperatureProvider.Value.Dispose();
        lock (Gate)
        {
            _disposed = true;
            _telemetry?.Dispose();
            _backend?.Dispose();
            _directEcMmio?.Dispose();
            _telemetry = null;
            _powerLimits = null;
            _backend = null;
            _directEcMmio = null;
            _attempted = true;
            _directEcMmioAttempted = true;
            Status = "CPU driver is closed.";
        }
    }
}
