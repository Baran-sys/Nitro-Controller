using System;
using NitroController.Core.Services;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NvAPIWrapper.GPU;
using NvAPIWrapper.Native;
using NvAPIWrapper.Native.GPU;
using NvAPIWrapper.Native.GPU.Structures;
using NvAPIWrapper.Native.Interfaces.GPU;
using NitroController;

namespace NitroController.Gpu
{
    public class NvidiaGpuControl : IGpuControl
    {
        private static readonly Lazy<NvidiaGpuControl> SharedLazy = new(() => new NvidiaGpuControl(), true);
        public static NvidiaGpuControl Shared => SharedLazy.Value;

        private static PhysicalGPU? _internalGpu;

        public NvidiaGpuControl()
        {
            // Never wake a sleeping D3cold dGPU at construction time; resolve lazily once PnP reports D0.
            if (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") == 1)
                _internalGpu = GetInternalDiscreteGpu();
        }

        private static bool IsNvidiaPnpAwake() =>
            NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") == 1;

        private static PhysicalGPU? EnsureInternalGpuAwake()
        {
            if (!IsNvidiaPnpAwake()) return null;
            return _internalGpu ??= GetInternalDiscreteGpu();
        }

        public void RefreshDevice() => _internalGpu = IsNvidiaPnpAwake() ? GetInternalDiscreteGpu() : null;
        public bool IsValid => _internalGpu != null || IsNvidiaPnpAwake();
        public bool IsNvidia => IsValid;
        public string FullName => _internalGpu != null ? _internalGpu.FullName : "NVIDIA GPU";

        private static bool verboseLog = false;

        private enum GpuState { Active, Asleep, Off }

        // After confirming the dGPU has no attached display and no active user client,
        // stay completely silent (zero NVAPI/NVML calls) long enough for NVIDIA RTD3
        // to step down from P4/P8 into D3cold instead of resetting its idle timer every tick.
        private const long Rtd3SleepBackoffMs = 12_000;
        private long _rtd3BackoffUntilMs;

        private bool IsInRtd3SleepBackoff()
        {
            long until = System.Threading.Volatile.Read(ref _rtd3BackoffUntilMs);
            if (until == 0) return false;
            if (NitroController.Helpers.DeviceHelper.HasActiveDisplayOnVendor("VEN_10DE"))
            {
                System.Threading.Volatile.Write(ref _rtd3BackoffUntilMs, 0);
                return false;
            }
            if (Environment.TickCount64 < until)
                return true;
            System.Threading.Volatile.Write(ref _rtd3BackoffUntilMs, 0);
            return false;
        }

        private void ClearRtd3SleepBackoff() => System.Threading.Volatile.Write(ref _rtd3BackoffUntilMs, 0);

        private void EnterRtd3SleepBackoff()
            => System.Threading.Volatile.Write(ref _rtd3BackoffUntilMs, Environment.TickCount64 + Rtd3SleepBackoffMs);

        /// <summary>
        /// Evaluates whether the dGPU has a real consumer (attached display or user process)
        /// without keeping an idle P0/P4/P8 GPU pinned awake via repeated NVAPI/NVML polling.
        /// </summary>
        private bool IsGpuConsumedOrStartRtd3Backoff()
        {
            if (NitroController.Helpers.DeviceHelper.HasActiveDisplayOnVendor("VEN_10DE"))
            {
                ClearRtd3SleepBackoff();
                return true;
            }
            if (HasUserGpuClient())
            {
                ClearRtd3SleepBackoff();
                return true;
            }
            NvmlHelper.Shutdown();
            EnterRtd3SleepBackoff();
            return false;
        }


        private GpuState GetGpuState() => GetGpuState(out _);

        private GpuState GetGpuState(out PerformanceStateId perfState)
        {
            perfState = PerformanceStateId.Undefined;
            if (!IsNvidiaPnpAwake())
            {
                ClearRtd3SleepBackoff();
                return GpuState.Asleep;
            }
            var gpu = EnsureInternalGpuAwake();
            if (gpu is null) return GpuState.Off;
            try
            {
                perfState = GPUApi.GetCurrentPerformanceState(gpu.Handle);
                if (verboseLog) AppLogger.Log($"GPU: {perfState}");
                return GpuState.Active;
            }
            catch (Exception ex)
            {
                if (verboseLog) AppLogger.Log($"GPU: {ex.Message}");
                return ex.Message == "NVAPI_GPU_NOT_POWERED" ? GpuState.Asleep : GpuState.Off;
            }
        }

        private bool HasUserGpuClient()
        {
            if (!IsValid || _internalGpu is null) return false;
            int currentPid = Process.GetCurrentProcess().Id;
            try
            {
                Process[] processes = _internalGpu.GetActiveApplications();
                bool found = false;
                foreach (Process process in processes)
                {
                    try
                    {
                        if (!found
                            && process.Id != currentPid
                            && process.SessionId != 0
                            && !_systemProcessNames.Contains(process.ProcessName))
                            found = true;
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    finally { process.Dispose(); }
                }
                return found;
            }
            catch
            {
                return false;
            }
        }

        public int? ReadCurrentTemperature(bool log = false)
        {
            if (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") != 1)
            {
                ClearRtd3SleepBackoff();
                return null;
            }
            if (IsInRtd3SleepBackoff())
            {
                NvmlHelper.Shutdown();
                return null;
            }
            if (GetGpuState(out _) != GpuState.Active) return null;
            if (!IsGpuConsumedOrStartRtd3Backoff()) return null;
            return ReadAwakeTemperature(log);
        }

        private int? ReadAwakeTemperature(bool log = false)
        {
            if (!IsValid) return null;
            try
            {
                var thermalSettings = GPUApi.GetThermalSettings(_internalGpu!.Handle);
                if (thermalSettings.Sensors is null) return null;

                IThermalSensor? gpuSensor = thermalSettings.Sensors
                    .FirstOrDefault(s => s.Target == ThermalSettingsTarget.GPU);

                if (log || verboseLog) AppLogger.Log($"GPU Temp: {gpuSensor?.CurrentTemperature}C");
                return gpuSensor?.CurrentTemperature;
            }
            catch
            {
                return null;
            }
        }

        public int? GetCurrentTemperature() => ReadCurrentTemperature();

        public void Dispose()
        {
            _internalGpu = null;
        }

        private static readonly HashSet<string> _systemProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dwm", "csrss", "winlogon", "services", "lsass", "smss", "wininit",
            "svchost", "fontdrvhost", "igfxem", "igfxhk", "igfxext",
            "nvcontainer", "nvdisplay.container", "nvsettings", "nvspcaps64",
            "nvsphelper64", "nvwmi64", "nvcplui", "atieclxx", "atiesrxx",
            "explorer", "taskhostw", "sihost", "runtimebroker", "shellexperiencehost",
            "searchhost", "startmenuexperiencehost", "textinputhost",
            "applicationframehost", "systemsettings", "dllhost", "conhost",
            "audiodg", "ctfloader", "spoolsv", "wlanext", "msdtc",
        };

        public void KillGPUApps()
        {
            var internalGpu = EnsureInternalGpuAwake();
            if (internalGpu is null) return;

            int currentPid = Process.GetCurrentProcess().Id;

            try
            {
                Process[] processes = internalGpu.GetActiveApplications();
                foreach (Process process in processes)
                {
                    try
                    {
                        if (process.Id == currentPid) continue;
                        if (process.SessionId == 0) continue;
                        if (_systemProcessNames.Contains(process.ProcessName)) continue;

                        AppLogger.Log("Kill:" + process.ProcessName);
                        process.Kill();
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Log(ex.Message);
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log(ex.Message);
            }
        }

        private static void ControlService(string serviceName, bool startAfterStop, int timeoutMs = 15000)
        {
            try
            {
                using var sc = new System.ServiceProcess.ServiceController(serviceName);
                var timeout = TimeSpan.FromMilliseconds(timeoutMs);
                if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped
                    && sc.Status != System.ServiceProcess.ServiceControllerStatus.StopPending)
                {
                    sc.Stop();
                }
                if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped)
                {
                    try { sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, timeout); }
                    catch (System.ServiceProcess.TimeoutException) { }
                }

                if (startAfterStop)
                {
                    sc.Start();
                    try { sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, timeout); }
                    catch (System.ServiceProcess.TimeoutException) { }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"ControlService({serviceName}, restart={startAfterStop}): {ex.Message}");
            }
        }

        public static void RestartNVService()
        {
            ControlService("NVDisplay.ContainerLocalSystem", startAfterStop: true);
            ControlService("NvContainerLocalSystem", startAfterStop: true);
        }

        public static void StopNVService()
        {
            ControlService("NvContainerLocalSystem", startAfterStop: false);
            ControlService("NVDisplay.ContainerLocalSystem", startAfterStop: false);
        }

        private static PhysicalGPU? GetInternalDiscreteGpu()
        {
            try
            {
                return PhysicalGPU
                    .GetPhysicalGPUs()
                    .FirstOrDefault(gpu =>
                        gpu.FullName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
                        gpu.SystemType != SystemType.Unknown);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                return null;
            }
        }

        public readonly record struct Metrics(bool InUse, int? Temperature, int? Usage,
            int? ClockMhz, int? MemoryClockMhz, float? Voltage, float? PowerWatts,
            long? VramUsedMb, long? VramTotalMb, float? HotspotTemperature = null,
            ulong? ThrottleReasons = null, float? PowerLimitWatts = null, float? MemoryTemperature = null,
            int? ActiveClockMhz = null);

        /// <summary>One power-state decision for the entire shared GPU sampling batch.</summary>
        public Metrics ReadMetrics(TelemetryMetrics requested)
        {
            bool Wants(TelemetryMetrics metric) => (requested & metric) != 0;
            if (!Wants(TelemetryMetrics.Gpu)) return default;
            if (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") != 1)
            {
                ClearRtd3SleepBackoff();
                NvmlHelper.Shutdown();
                return default;
            }
            if (IsInRtd3SleepBackoff())
            {
                NvmlHelper.Shutdown();
                return default;
            }
            if (!Wants(TelemetryMetrics.GpuPower | TelemetryMetrics.GpuMemory | TelemetryMetrics.GpuMemoryClock | TelemetryMetrics.GpuHotspot | TelemetryMetrics.GpuThrottleReasons | TelemetryMetrics.GpuPowerLimit))
                NvmlHelper.Shutdown();
            if (GetGpuState(out _) != GpuState.Active)
            {
                NvmlHelper.Shutdown();
                return default;
            }
            // No attached NVIDIA display and no active user GPU client (even if transiently at P0/P4):
            // release NVML and back off NVAPI calls so NVIDIA RTD3 can transition to D3cold.
            if (!IsGpuConsumedOrStartRtd3Backoff())
                return default;
            FlushPendingTuningIfAwake();
            var temperature = Wants(TelemetryMetrics.GpuTemperature) ? ReadAwakeTemperature() : null;
            if ((requested & ~TelemetryMetrics.GpuTemperature) == 0)
                return new Metrics(true, temperature, null, null, null, null, null, null, null);
            var activeClock = Wants(TelemetryMetrics.GpuActiveClock) ? GetGpuActiveClock(true) : null;
            var usage = Wants(TelemetryMetrics.GpuUsage) ? GetGpuUse(true) : null;
            var memoryClock = Wants(TelemetryMetrics.GpuMemoryClock) ? GetGpuMemoryClock(true) : null;
            var voltage = Wants(TelemetryMetrics.GpuVoltage) ? GetGpuVoltage(true) : null;
            var power = Wants(TelemetryMetrics.GpuPower) ? GetGpuPower(true) : null;
            var memory = Wants(TelemetryMetrics.GpuMemory) ? GetVramInfo(true) : null;
            var thermal = Wants(TelemetryMetrics.GpuHotspot | TelemetryMetrics.GpuMemoryTemperature)
                ? NvapiThermal.ReadTemperatures(_internalGpu?.Handle.MemoryAddress, Wants(TelemetryMetrics.GpuHotspot), Wants(TelemetryMetrics.GpuMemoryTemperature))
                : ((float? HotspotC, float? MemoryC))(null, null);
            var throttleReasons = Wants(TelemetryMetrics.GpuThrottleReasons) ? GetThrottleReasons(true) : null;
            var powerLimit = Wants(TelemetryMetrics.GpuPowerLimit) ? GetGpuPowerLimit(true) : null;
            return new Metrics(true, temperature, usage, null, memoryClock, voltage, power,
                memory?.usedMb, memory?.totalMb, thermal.HotspotC, throttleReasons, powerLimit, thermal.MemoryC, activeClock);
        }

        public float? GetGpuHotspot() => GetGpuHotspot(false);

        private float? GetGpuHotspot(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") != 1 || GetGpuState() != GpuState.Active)) return null;
            return NvapiThermal.GetHotspot(_internalGpu?.Handle.MemoryAddress);
        }

        public float? GetGpuMemoryTemperature() => GetGpuMemoryTemperature(false);

        private float? GetGpuMemoryTemperature(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") != 1 || GetGpuState() != GpuState.Active)) return null;
            return NvapiThermal.GetMemoryTemperature(_internalGpu?.Handle.MemoryAddress);
        }

        public ulong? GetThrottleReasons() => GetThrottleReasons(false);

        private ulong? GetThrottleReasons(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;
            return NvmlHelper.GetThrottleReasons();
        }

        public float? GetGpuPowerLimit() => GetGpuPowerLimit(false);

        private float? GetGpuPowerLimit(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;
            return NvmlHelper.GetGpuPowerLimitWatts();
        }

        public int? GetGpuUse() => GetGpuUse(false);

        private int? GetGpuUse(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;

            try
            {
                PhysicalGPU internalGpu = _internalGpu!;
                IUtilizationDomainInfo? gpuUsage = GPUApi.GetUsages(internalGpu.Handle).GPU;
                return (int?)gpuUsage?.Percentage;
            }
            catch
            {
                return null;
            }
        }

        public float? GetGpuPower() => GetGpuPower(false);

        private float? GetGpuPower(bool stateChecked)
        {
            if (!IsValid) return null;
            var state = stateChecked ? GpuState.Active : GetGpuState();
            if (state == GpuState.Off)
            {
                NvmlHelper.Shutdown();
                return null;
            }
            if (state != GpuState.Active) return null;
            return NvmlHelper.GetGpuPower();
        }

        public (long usedMb, long totalMb)? GetVramInfo() => GetVramInfo(false);

        private (long usedMb, long totalMb)? GetVramInfo(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;
            return NvmlHelper.GetMemoryInfo();
        }


        /// <summary>NVAPI current graphics clock in kHz, rounded like mVolt's RTSS display.</summary>
        private int? GetGpuActiveClock(bool stateChecked)
        {
            if (!IsValid || !stateChecked && GetGpuState() != GpuState.Active) return null;
            try
            {
                // Verified mVolt call: 0x14022786C, NV_GPU_CLOCK_FREQUENCIES_V2 (0x20108), type 0.
                var clock = GPUApi.GetAllClockFrequencies(_internalGpu!.Handle,
                    new ClockFrequenciesV2(ClockType.CurrentClock)).GraphicsClock;
                return GpuClockReading.FromKilohertz(clock.IsPresent, clock.Frequency);
            }
            catch (Exception ex)
            {
                if (verboseLog) AppLogger.Log($"GPU active clock unavailable: {ex.Message}");
                return null;
            }
        }

        public int? GetGpuMemoryClock() => GetGpuMemoryClock(false);

        private int? GetGpuMemoryClock(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;
            return NvmlHelper.GetGpuMemoryClock();
        }

        public float? GetGpuVoltage() => GetGpuVoltage(false);

        private float? GetGpuVoltage(bool stateChecked)
        {
            if (!IsValid) return null;
            if (!stateChecked && GetGpuState() != GpuState.Active) return null;
            try
            {
                var status = GPUApi.GetCurrentVoltage(_internalGpu!.Handle);
                if (status.ValueInMicroVolt > 0)
                    return (float)(status.ValueInMicroVolt / 1000000.0);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return null;
        }

        public const int MinCoreOffset = -200;
        public const int MaxCoreOffset = 250;
        public const int MinMemoryOffset = -500;
        public const int MaxMemoryOffset = 1000;

        // Held while a request is read and written to the driver. Otherwise the telemetry thread could pick up
        // an older queued value, be overtaken by a new one, and then write the older value on top of it.
        private readonly object _tuningWriteGate = new();
        private readonly object _pendingTuningGate = new();
        private (int Core, int Memory)? _pendingClockOffsets;
        private int? _pendingClockCeilingMhz; // > 0 = lock to MHz, 0 = reset lock, null = none pending

        private enum TuningApplyTarget { ApplyNow, QueuePending, Unavailable }

        private TuningApplyTarget GetTuningApplyTarget(bool allowRefreshDevice)
        {
            int? powerState = NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE");
            if (powerState is > 1)
                return TuningApplyTarget.QueuePending;
            if (powerState is <= 0)
                return TuningApplyTarget.Unavailable;

            if (allowRefreshDevice && (!IsValid || _internalGpu is null) && powerState == 1)
                RefreshDevice();

            if (!IsValid || _internalGpu is null)
                return TuningApplyTarget.Unavailable;

            return GetGpuState(out _) switch
            {
                GpuState.Active => TuningApplyTarget.ApplyNow,
                GpuState.Asleep => TuningApplyTarget.QueuePending,
                _ => TuningApplyTarget.Unavailable
            };
        }

        public bool IsClockTuningSupported
        {
            get
            {
                int? powerState = NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE");
                if (powerState is > 1)
                    return true;
                if (powerState is <= 0)
                    return false;

                if (!IsValid || _internalGpu is null)
                    RefreshDevice();
                if (!IsValid || _internalGpu is null)
                    return false;
                try
                {
                    var states = GPUApi.GetPerformanceStates20(_internalGpu.Handle);
                    return states.IsEditable || GetGpuState(out _) != GpuState.Off;
                }
                catch (Exception ex)
                {
                    return ex.Message == "NVAPI_GPU_NOT_POWERED"
                        || GetGpuState(out _) is GpuState.Active or GpuState.Asleep;
                }
            }
        }

        public bool GetClocks(out int core, out int memory, bool forceWake = false)
        {
            core = 0;
            memory = 0;
            if (!IsValid || _internalGpu is null) return false;

            if (!forceWake)
            {
                var state = GetGpuState();
                if (state != GpuState.Active) return false;
            }

            try
            {
                IPerformanceStates20Info states = GPUApi.GetPerformanceStates20(_internalGpu.Handle);
                if (!states.Clocks.TryGetValue(PerformanceStateId.P0_3DPerformance, out var p0Clocks) || p0Clocks == null)
                    return false;

                var coreClock = p0Clocks.FirstOrDefault(c => c.DomainId == PublicClockDomain.Graphics);
                var memoryClock = p0Clocks.FirstOrDefault(c => c.DomainId == PublicClockDomain.Memory);
                if (coreClock == null || memoryClock == null) return false;

                core = coreClock.FrequencyDeltaInkHz.DeltaValue / 1000;
                memory = memoryClock.FrequencyDeltaInkHz.DeltaValue / 1000;
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Log("GET GPU CLOCKS: " + ex.Message);
                return false;
            }
        }

        /// <summary>The curve active on the GPU, such as an undervolt from MSI Afterburner. Never wakes a sleeping GPU.</summary>
        public GpuCurveReading? ReadVoltageCurve() =>
            IsValid && _internalGpu is not null && GetGpuState() == GpuState.Active
                ? NvapiVoltageCurve.TryRead(_internalGpu.Handle.MemoryAddress)
                : null;

        public int SetClocks(int core, int memory)
        {
            core = Math.Clamp(core, MinCoreOffset, MaxCoreOffset);
            memory = Math.Clamp(memory, MinMemoryOffset, MaxMemoryOffset);
            if (SkipForAfterburner()) return 1;

            var target = GetTuningApplyTarget(allowRefreshDevice: true);
            if (target == TuningApplyTarget.Unavailable)
                return -1;

            lock (_tuningWriteGate)
            {
                lock (_pendingTuningGate)
                {
                    _pendingClockOffsets = (core, memory);
                }

                if (target == TuningApplyTarget.QueuePending)
                    return 1;

                return ApplyClocksImmediate(core, memory);
            }
        }

        private int ApplyClocksImmediate(int core, int memory)
        {
            if (!IsValid || _internalGpu is null) return -1;

            try
            {
                var coreClock = new PerformanceStates20ClockEntryV1(PublicClockDomain.Graphics, new PerformanceStates20ParameterDelta(core * 1000));
                var memoryClock = new PerformanceStates20ClockEntryV1(PublicClockDomain.Memory, new PerformanceStates20ParameterDelta(memory * 1000));
                PerformanceStates20ClockEntryV1[] clocks = { coreClock, memoryClock };
                PerformanceStates20BaseVoltageEntryV1[] voltages = Array.Empty<PerformanceStates20BaseVoltageEntryV1>();

                PerformanceStates20InfoV1.PerformanceState20[] performanceStates = {
                    new PerformanceStates20InfoV1.PerformanceState20(PerformanceStateId.P0_3DPerformance, clocks, voltages)
                };

                var overclock = new PerformanceStates20InfoV1(performanceStates, 2, 0);
                GPUApi.SetPerformanceStates20(_internalGpu.Handle, overclock);
                lock (_pendingTuningGate)
                {
                    if (_pendingClockOffsets == (core, memory))
                        _pendingClockOffsets = null;
                }
                AppLogger.Log($"SET GPU CLOCKS: core={core}MHz memory={memory}MHz");
                return 1;
            }
            catch (Exception ex)
            {
                if (ex.Message != "NVAPI_GPU_NOT_POWERED")
                {
                    lock (_pendingTuningGate)
                    {
                        if (_pendingClockOffsets == (core, memory))
                            _pendingClockOffsets = null;
                    }
                }
                AppLogger.Error("SET GPU CLOCKS failed: " + ex.Message);
                return -1;
            }
        }

        public int ResetClocks()
        {
            return SetClocks(0, 0);
        }

        public bool SetGpuClockCeiling(int maxClockMhz) => ApplyOrQueueClockCeiling(Math.Max(1, maxClockMhz));

        public bool ResetGpuClockCeiling() => ApplyOrQueueClockCeiling(0);

        /// <summary>
        /// MSI Afterburner sets the same clocks. Writes still waiting for the GPU to wake up are dropped too, so
        /// they do not surprise it later.
        /// </summary>
        private bool SkipForAfterburner()
        {
            if (!NitroController.Core.Diagnostics.ExternalTuningLock.SkipWrite(NitroController.Core.Diagnostics.ExternalTuningArea.GpuClocks)) return false;
            lock (_pendingTuningGate)
            {
                _pendingClockOffsets = null;
                _pendingClockCeilingMhz = null;
            }
            return true;
        }

        private bool ApplyOrQueueClockCeiling(int ceilingMhz)
        {
            if (SkipForAfterburner()) return true;
            var target = GetTuningApplyTarget(allowRefreshDevice: true);
            if (target == TuningApplyTarget.Unavailable)
                return false;

            lock (_tuningWriteGate)
            {
                lock (_pendingTuningGate)
                {
                    _pendingClockCeilingMhz = ceilingMhz;
                }

                if (target == TuningApplyTarget.QueuePending)
                    return true;

                return ApplyClockCeilingImmediate(ceilingMhz);
            }
        }

        private bool ApplyClockCeilingImmediate(int ceilingMhz)
        {
            bool ok = ceilingMhz > 0
                ? NvmlHelper.SetGpuLockedClocks(0, (uint)ceilingMhz)
                : NvmlHelper.ResetGpuLockedClocks();
            lock (_pendingTuningGate)
            {
                if (_pendingClockCeilingMhz == ceilingMhz)
                    _pendingClockCeilingMhz = null;
            }
            return ok;
        }

        private void FlushPendingTuningIfAwake()
        {
            lock (_tuningWriteGate)
            {
                (int Core, int Memory)? clocks;
                int? ceiling;
                lock (_pendingTuningGate)
                {
                    clocks = _pendingClockOffsets;
                    ceiling = _pendingClockCeilingMhz;
                }
                if (!clocks.HasValue && !ceiling.HasValue) return;
                if (SkipForAfterburner()) return;

                if (clocks.HasValue)
                    ApplyClocksImmediate(clocks.Value.Core, clocks.Value.Memory);
                if (ceiling.HasValue)
                    ApplyClockCeilingImmediate(ceiling.Value);
            }
        }

        public System.Collections.Generic.List<GpuProcessInfo> GetGpuProcesses()
        {
            var list = new System.Collections.Generic.List<GpuProcessInfo>();
            // Do not wake a D3cold sleeping dGPU just to enumerate processes; an asleep GPU has no active user clients.
            if (NitroController.Helpers.DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") != 1)
                return list;

            int currentPid = Process.GetCurrentProcess().Id;

            // Prefer NvAPI — same source KillGPUApps / HasUserGpuClient use. NVML's
            // unversioned process APIs often return empty on current drivers, which
            // silently skipped the iGPU-only confirmation modal.
            if (IsValid && _internalGpu is not null)
            {
                try
                {
                    Process[] processes = _internalGpu.GetActiveApplications();
                    foreach (Process process in processes)
                    {
                        try
                        {
                            if (process.Id == currentPid) continue;
                            if (process.SessionId == 0) continue;
                            if (_systemProcessNames.Contains(process.ProcessName)) continue;
                            list.Add(new GpuProcessInfo
                            {
                                ProcessId = (uint)process.Id,
                                ProcessName = process.ProcessName
                            });
                        }
                        catch (Exception ignored) { AppLogger.Ignored(ignored); }
                        finally { process.Dispose(); }
                    }
                    if (list.Count > 0)
                        return list;
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }

            foreach (uint pid in NvmlHelper.GetRunningProcessIds())
            {
                if (pid == 0 || pid == (uint)currentPid) continue;
                try
                {
                    using var proc = Process.GetProcessById((int)pid);
                    if (proc.SessionId == 0) continue;
                    if (_systemProcessNames.Contains(proc.ProcessName)) continue;
                    list.Add(new GpuProcessInfo { ProcessId = pid, ProcessName = proc.ProcessName });
                }
                catch
                {
                    list.Add(new GpuProcessInfo { ProcessId = pid, ProcessName = $"PID {pid}" });
                }
            }
            return list;
        }
    }

    public class GpuProcessInfo
    {
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; } = "";
    }
}
