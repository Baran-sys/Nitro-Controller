using System;
using System.Threading;

namespace NitroController.Gpu;

/// <summary>
/// Picks the GPU temperature used by fan control. The Acer EC sensor always wins; the NVIDIA driver
/// is asked only when the EC has no valid reading (e.g. laptops whose firmware does not report it).
/// </summary>
public sealed class GpuTemperatureSource(Action<string>? log = null)
{
    private int _fallbackLogged;

    /// <param name="ecTemperature">Acer EC reading; zero or negative means unavailable.</param>
    /// <param name="readNvidia">
    /// Driver read that must return null for a sleeping or unused GPU instead of waking it.
    /// </param>
    public int? Resolve(int ecTemperature, Func<int?> readNvidia)
    {
        if (IsValid(ecTemperature))
            return ecTemperature;

        int? nvidiaTemperature = readNvidia();
        if (nvidiaTemperature is not int value || !IsValid(value))
            return null;

        if (Interlocked.Exchange(ref _fallbackLogged, 1) == 0)
            log?.Invoke($"GPU temperature: EC sensor has no valid reading ({ecTemperature}); using the NVIDIA driver ({value}C).");
        return value;
    }

    private static bool IsValid(int temperature) => temperature is > 0 and <= 125;
}
