using NitroController.Core.Services;
using NitroController.Gpu;

namespace NitroController.Tests;

[TestClass]
public sealed class DdsStartupProbeTests
{
    [TestMethod]
    public void SleepingGpu_IsNotAskedAndStaysUnknown()
    {
        var hardware = new Hardware { Awake = false, Disabled = false };
        Assert.AreEqual((null, false), DdsStartupProbe.Read(hardware));
        Assert.AreEqual(0, hardware.Reads);
    }

    [TestMethod]
    public void FailedRead_IsNotTakenForUnsupported()
    {
        var hardware = new Hardware { Answer = null };
        Assert.AreEqual((null, false), DdsStartupProbe.Read(hardware));
        Assert.AreEqual(1, hardware.Reads);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RealAnswer_Decides(bool supported)
    {
        var answer = new DdsStatus(supported, IsAutomatic: true, DdsActiveMux.Optimus, KmdResponse: 0, SrType: 0);
        Assert.AreEqual((answer, !supported), DdsStartupProbe.Read(new Hardware { Answer = answer }));
    }

    [TestMethod]
    public void NoNvidiaGpu_IsUnsupported()
    {
        // Such a PC reports neither a power state nor whether the GPU is disabled.
        var hardware = new Hardware { Available = false, Awake = false, Disabled = null };
        Assert.AreEqual((null, true), DdsStartupProbe.Read(hardware));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)] // disabled in Windows
    public void ControlLibraryThatDoesNotStart_IsNotTakenForUnsupported(bool disabled) =>
        Assert.AreEqual((null, false), DdsStartupProbe.Read(new Hardware { Available = false, Disabled = disabled }));

    private sealed class Hardware : MockHardwareService, IHardwareService
    {
        public bool Available { get; init; } = true;
        public bool Awake { get; init; } = true;
        public bool? Disabled { get; init; } = false;
        public DdsStatus? Answer { get; init; }
        public int Reads { get; private set; }

        bool IHardwareService.IsDdsAvailable { get { Reads++; return Available; } }
        bool IHardwareService.IsNvidiaGpuAwake() => Awake;
        bool? IHardwareService.IsDiscreteGpuDisabled => Disabled;
        DdsStatus? IHardwareService.GetDdsStatus() => Answer;
    }
}
