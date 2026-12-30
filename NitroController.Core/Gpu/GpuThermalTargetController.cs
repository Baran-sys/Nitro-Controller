using System;
using System.Linq;
using NvAPIWrapper;
using NvAPIWrapper.GPU;
using NvAPIWrapper.Native;
using NvAPIWrapper.Native.GPU;
using NvAPIWrapper.Native.GPU.Structures;
using NitroController.Helpers;

namespace NitroController.Gpu;

public readonly record struct GpuThermalTargetLimits(int MinCelsius, int DefaultCelsius, int CurrentCelsius);
public readonly record struct GpuThermalTargetResult(bool Success, string Message, int? AppliedCelsius = null);

/// <summary>
/// Manages NVIDIA GPU thermal throttle target temperature via NVAPI thermal policies,
/// strictly gated behind PnP D0 wake checks so a sleeping dGPU is never woken.
/// </summary>
public static class GpuThermalTargetController
{
    private static readonly object PendingGate = new();
    private static bool _hasPendingTarget;
    private static int? _pendingTargetCelsius;
    private static int _failedFlushes;
    private const int MaxFlushAttempts = 5;

    public static bool HasPendingTarget
    {
        get { lock (PendingGate) return _hasPendingTarget; }
    }

    public static bool IsGpuAwake() => DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") == 1;

    /// <summary>
    /// Flushes a thermal target (or driver-default reset) that was deferred while the dGPU was in D3cold.
    /// </summary>
    public static GpuThermalTargetResult? TryFlushPendingTarget()
    {
        int? target;
        lock (PendingGate)
        {
            if (!_hasPendingTarget) return null;
            target = _pendingTargetCelsius;
        }
        if (!IsGpuAwake()) return null;

        return Flush(target, Apply);
    }

    /// <summary>The driver may not answer yet right after the GPU wakes, so a failed target is tried again a few times.</summary>
    internal static GpuThermalTargetResult Flush(int? target, Func<int?, GpuThermalTargetResult> apply)
    {
        var result = apply(target);
        lock (PendingGate)
        {
            if (result.Success)
            {
                _failedFlushes = 0;
                if (_hasPendingTarget && _pendingTargetCelsius == target)
                    _hasPendingTarget = false;
            }
            else if (++_failedFlushes >= MaxFlushAttempts)
            {
                _failedFlushes = 0;
            }
            else if (!_hasPendingTarget)
            {
                _hasPendingTarget = true;
                _pendingTargetCelsius = target;
            }
        }
        return result;
    }

    /// <summary>Test hook: the real driver answers only while the GPU is awake.</summary>
    internal static Func<GpuThermalTargetLimits?>? LimitsReader { get; set; }

    public static GpuThermalTargetLimits? TryReadLimits()
    {
        if (LimitsReader is not null) return LimitsReader();
        if (!IsGpuAwake()) return null;
        try
        {
            NVIDIA.Initialize();
            var gpu = FindLaptopGpu();
            if (gpu is null) return null;

            var info = GPUApi.GetThermalPoliciesInfo(gpu.Handle).ThermalPoliciesInfoEntries.ToList();
            if (info.Count == 0) return null;

            var entry = info[0];
            var current = GPUApi.GetThermalPoliciesStatus(gpu.Handle).ThermalPoliciesStatusEntries
                .FirstOrDefault(e => e.Controller == entry.Controller);

            return new GpuThermalTargetLimits(
                MinCelsius: entry.MinimumTemperature,
                DefaultCelsius: entry.DefaultTemperature,
                CurrentCelsius: current.TargetTemperature);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[GpuThermalTarget] Read failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Applies a lower-only GPU thermal target within [MinCelsius, DefaultCelsius], verifies readback,
    /// and reverts to the previous value if the driver rejects or drops it. Null restores driver default.
    /// </summary>
    public static GpuThermalTargetResult Apply(int? targetCelsius)
    {
        if (!IsGpuAwake())
        {
            lock (PendingGate)
            {
                _hasPendingTarget = true;
                _pendingTargetCelsius = targetCelsius;
            }
            return new(false, "GPU is asleep (D3); thermal target queued until dGPU wakes.");
        }

        lock (PendingGate)
        {
            _hasPendingTarget = false;
            _pendingTargetCelsius = null;
        }

        if (TryReadLimits() is not { } limits)
            return new(false, "GPU does not expose an NVAPI thermal policy.");

        int desired = targetCelsius.HasValue
            ? Math.Clamp(targetCelsius.Value, limits.MinCelsius, limits.DefaultCelsius)
            : limits.DefaultCelsius;

        if (limits.CurrentCelsius == desired)
            return new(true, desired == limits.DefaultCelsius
                ? $"GPU thermal target at driver default ({desired}°C)."
                : $"GPU thermal target confirmed at {desired}°C.", desired);

        try
        {
            WriteTarget(desired);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[GpuThermalTarget] Write({desired}°C) failed: {ex.Message}");
            return new(false, $"GPU thermal target write failed: {ex.Message}");
        }

        if (TryReadLimits() is not { } after || after.CurrentCelsius != desired)
        {
            if (IsGpuAwake())
            {
                try { WriteTarget(limits.CurrentCelsius); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
            return new(false, "GPU thermal target did not stick; previous target restored.");
        }

        AppLogger.Log($"[GpuThermalTarget] Applied {desired}°C (range {limits.MinCelsius}–{limits.DefaultCelsius}°C).");
        return new(true, desired == limits.DefaultCelsius
            ? $"GPU thermal target restored to driver default ({desired}°C)."
            : $"GPU thermal target set to {desired}°C.", desired);
    }

    private static PhysicalGPU? FindLaptopGpu() =>
        PhysicalGPU.GetPhysicalGPUs()
            .OrderByDescending(g => g.SystemType == SystemType.Laptop)
            .FirstOrDefault();

    private static void WriteTarget(int celsius)
    {
        if (!IsGpuAwake()) throw new InvalidOperationException("GPU is asleep.");
        var gpu = FindLaptopGpu() ?? throw new InvalidOperationException("No physical NVIDIA GPU found.");
        var info = GPUApi.GetThermalPoliciesInfo(gpu.Handle).ThermalPoliciesInfoEntries.ToList();
        if (info.Count == 0) throw new InvalidOperationException("No NVAPI thermal policy available.");

        var status = new PrivateThermalPoliciesStatusV2(
            new[] { new PrivateThermalPoliciesStatusV2.ThermalPoliciesStatusEntry(info[0].Controller, celsius) });
        GPUApi.SetThermalPoliciesStatus(gpu.Handle, status);
    }
}
