using NitroController.Core.Services;

namespace NitroController.Gpu;

/// <summary>First read of the NVIDIA display switch state after the app starts.</summary>
public static class DdsStartupProbe
{
    /// <summary>
    /// Unsupported is true only when that is certain. A sleeping GPU is not asked, because the question would
    /// wake it, and a failed read is no answer: at logon the driver can still be loading. In both cases the
    /// state stays unknown and the passive search looks again later.
    /// </summary>
    public static (DdsStatus? Status, bool Unsupported) Read(IHardwareService hardware)
    {
        // IsDiscreteGpuDisabled is false only for a present and enabled NVIDIA GPU.
        if (hardware.IsDiscreteGpuDisabled == false && !hardware.IsNvidiaGpuAwake())
            return (null, false);
        if (!hardware.IsDdsAvailable)
            return (null, true);

        DdsStatus? status = hardware.GetDdsStatus();
        return (status, status is { IsSupported: false });
    }
}
