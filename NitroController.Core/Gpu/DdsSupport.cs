namespace NitroController.Gpu;

public enum GpuFeatureSupport
{
    /// <summary>Nothing certain is known yet. The feature must not be offered.</summary>
    Unknown,
    Supported,
    Unsupported
}

/// <summary>Decides whether the laptop can switch its display between the GPUs without a restart (NVIDIA DDS).</summary>
public static class DdsSupport
{
    /// <param name="driverAnswer">The last real answer of the driver; null when it was not asked or failed.</param>
    /// <param name="rememberedAnswer">The driver's answer from an earlier start on the same hardware, BIOS and driver.</param>
    public static GpuFeatureSupport Evaluate(DdsStatus? driverAnswer, bool? rememberedAnswer, string? productName)
    {
        if ((driverAnswer?.IsSupported ?? rememberedAnswer) is bool supported)
            return supported ? GpuFeatureSupport.Supported : GpuFeatureSupport.Unsupported;
        return HybridGpuMode.IsKnownModelWithoutDds(productName) ? GpuFeatureSupport.Unsupported : GpuFeatureSupport.Unknown;
    }

    /// <summary>
    /// Names everything a driver answer depends on, so that it is asked again after a change to any of it.
    /// Null when a part is missing: an answer that cannot be tied to the hardware is not remembered.
    /// </summary>
    public static string? HardwareKey(string? productName, string? biosVersion, string? nvidiaDriver)
    {
        string?[] parts = [productName, biosVersion, nvidiaDriver];
        return parts.Any(string.IsNullOrWhiteSpace) ? null : string.Join(" | ", parts.Select(part => part!.Trim()));
    }
}
