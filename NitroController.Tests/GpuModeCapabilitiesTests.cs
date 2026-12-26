using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Gpu;

namespace NitroController.Tests;

[TestClass]
public class GpuModeCapabilitiesTests
{
    [TestMethod]
    public void Evaluate_BiosMuxWithUnknownDds_ReportsUnconfirmedDds()
    {
        var caps = GpuModeCapabilityEvaluator.Evaluate(
            isPending: false,
            isSwitchInProgress: false,
            isBiosDiscreteActive: false,
            isBiosMuxSupported: true,
            isDdsAvailable: true,
            ddsStatus: null,
            wasDdsSupported: null,
            nvidiaDisplayDisabled: false);

        Assert.IsNull(caps.IsDdsSupported);
        Assert.AreEqual("BIOS MUX; DDS support unconfirmed", caps.DiagnosticsSummary);
    }

    [TestMethod]
    public void Evaluate_BiosMuxWithExplicitNoDds_ReportsBiosMuxOnly()
    {
        var caps = GpuModeCapabilityEvaluator.Evaluate(
            isPending: false,
            isSwitchInProgress: false,
            isBiosDiscreteActive: false,
            isBiosMuxSupported: true,
            isDdsAvailable: false,
            ddsStatus: null,
            wasDdsSupported: null,
            nvidiaDisplayDisabled: false);

        Assert.IsFalse(caps.IsDdsSupported);
        Assert.AreEqual("BIOS MUX only (no DDS)", caps.DiagnosticsSummary);
    }

    [TestMethod]
    public void Evaluate_UnknownMuxAndDds_ReportsUnconfirmedSummary()
    {
        var caps = GpuModeCapabilityEvaluator.Evaluate(
            isPending: false,
            isSwitchInProgress: false,
            isBiosDiscreteActive: false,
            isBiosMuxSupported: null,
            isDdsAvailable: true,
            ddsStatus: null,
            wasDdsSupported: null,
            nvidiaDisplayDisabled: false);

        Assert.AreEqual("GPU MUX/DDS support unconfirmed", caps.DiagnosticsSummary);
    }

    [TestMethod]
    public void Evaluate_NoMuxAndNoDds_WithNvidiaPresent_SupportsIgpuOnlyAndAuto()
    {
        var caps = GpuModeCapabilityEvaluator.Evaluate(
            isPending: false,
            isSwitchInProgress: false,
            isBiosDiscreteActive: false,
            isBiosMuxSupported: false,
            isDdsAvailable: false,
            ddsStatus: null,
            wasDdsSupported: false,
            nvidiaDisplayDisabled: false);

        Assert.AreEqual(GpuModeAvailability.Supported, caps.IgpuOnly.Availability);
        Assert.AreEqual(GpuModeAvailability.Supported, caps.Auto.Availability);
        Assert.AreEqual(GpuModeAvailability.Unsupported, caps.DgpuOnly.Availability);
        Assert.AreEqual(GpuModeAvailability.Unsupported, caps.AdvancedOptimus.Availability);
        Assert.AreEqual(GpuModeAvailability.Unsupported, caps.Optimus.Availability);
    }
}
