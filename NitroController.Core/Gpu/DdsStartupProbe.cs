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
        bool? disabled = hardware.IsDiscreteGpuDisabled;
        if (disabled == false && !hardware.IsNvidiaGpuAwake())
            return (null, false);
        // With an NVIDIA GPU in the laptop, a control library that is missing or does not start is a failed read too.
        if (!hardware.IsDdsAvailable)
            return (null, disabled is null);

        DdsStatus? status = hardware.GetDdsStatus();
        return (status, status is { IsSupported: false });
    }
}
