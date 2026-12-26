using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NitroController;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public class KeyLearnAndFanErgonomicsTests
{
    [TestMethod]
    public void HidModeKeyWatcher_FormatReportHex_FormatsTrimsAndCapsDeterministically()
    {
        Assert.AreEqual("04 85 FF", HidModeKeyWatcher.FormatReportHex(new byte[] { 0x04, 0x85, 0xFF }, 3));
        Assert.AreEqual("04 85 FF", HidModeKeyWatcher.FormatReportHex(new byte[] { 0x04, 0x85, 0xFF, 0x00, 0x00, 0x00 }, 6));
        Assert.AreEqual("04 00 01", HidModeKeyWatcher.FormatReportHex(new byte[] { 0x04, 0x00, 0x01, 0x00 }, 4));
        Assert.AreEqual("01 02 03 04 05 06 07 08",
            HidModeKeyWatcher.FormatReportHex(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A }, 10));
        Assert.AreEqual("00", HidModeKeyWatcher.FormatReportHex(new byte[] { 0x00, 0x00 }, 2));
        Assert.AreEqual(string.Empty, HidModeKeyWatcher.FormatReportHex(Array.Empty<byte>(), 0));
        Assert.AreEqual(string.Empty, HidModeKeyWatcher.FormatReportHex(null!, 3));
    }

    [TestMethod]
    public void HidModeKeyWatcher_MatchesCustomModeKeyReport_NormalizesFormatsAndRejects0xA0()
    {
        byte[] report = { 0x07, 0x42, 0x10 };
        byte[] paddedReport = { 0x07, 0x42, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00 };

        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "07 42 10"));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "074210"));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "  07 42 10  "));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "07-42-10"));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "07:42:10"));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "074210".ToLowerInvariant()));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(paddedReport, paddedReport.Length, "07 42 10"));
        Assert.IsTrue(HidModeKeyWatcher.MatchesCustomModeKeyReport(paddedReport, paddedReport.Length, "074210"));

        // Mismatches and malformed inputs
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, null));
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, ""));
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "ZZ XX"));
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(report, report.Length, "07 42 11"));
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(new byte[] { 0x07, 0x42, 0x10, 0x01 }, 4, "07 42 10"));

        // 0xA0 feature channel must NEVER match
        byte[] featureChannel = { 0xA0, 0x01, 0x02 };
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(featureChannel, featureChannel.Length, "A0 01 02"));
        Assert.IsFalse(HidModeKeyWatcher.MatchesCustomModeKeyReport(featureChannel, featureChannel.Length, "A00102"));
    }

    [TestMethod]
    public void HidModeKeyWatcher_ClassifyReport_UsesCustomModeKeyHexAndSkips0xA0()
    {
        byte[] customReport = { 0x09, 0x33, 0xAB };
        byte[] featureChannel = { 0xA0, 0x09, 0x33 };

        try
        {
            HidModeKeyWatcher.CustomModeKeyHidHex = null;
            Assert.AreEqual(HidModeKeyWatcher.HotkeyKind.None, HidModeKeyWatcher.ClassifyReport(customReport, customReport.Length));

            HidModeKeyWatcher.CustomModeKeyHidHex = "09 33 AB";
            Assert.AreEqual(HidModeKeyWatcher.HotkeyKind.Mode, HidModeKeyWatcher.ClassifyReport(customReport, customReport.Length));

            HidModeKeyWatcher.CustomModeKeyHidHex = "0933ab";
            Assert.AreEqual(HidModeKeyWatcher.HotkeyKind.Mode, HidModeKeyWatcher.ClassifyReport(customReport, customReport.Length));

            // 0xA0 feature channel must still return None even if explicitly configured
            HidModeKeyWatcher.CustomModeKeyHidHex = "A0 09 33";
            Assert.AreEqual(HidModeKeyWatcher.HotkeyKind.None, HidModeKeyWatcher.ClassifyReport(featureChannel, featureChannel.Length));
        }
        finally
        {
            HidModeKeyWatcher.CustomModeKeyHidHex = null;
        }
    }

    [TestMethod]
    public void HidModeKeyWatcher_KeyLearnSession_CapturesOneNonFeatureReportAndClearsAtomically()
    {
        var watcher = (HidModeKeyWatcher)RuntimeHelpers.GetUninitializedObject(typeof(HidModeKeyWatcher));
        Assert.IsFalse(watcher.IsLearningKey);

        var captured = new List<string>();
        watcher.BeginKeyLearn(hex => captured.Add(hex));
        Assert.IsTrue(watcher.IsLearningKey);

        // 0xA0 feature channel must be ignored without ending the learning session
        Assert.IsFalse(watcher.TryHandleKeyLearnReport(new byte[] { 0xA0, 0x10, 0x20 }, 3));
        Assert.IsTrue(watcher.IsLearningKey);
        Assert.IsEmpty(captured);

        // First real HID report is captured, clears learning mode, and is consumed (returns true)
        Assert.IsTrue(watcher.TryHandleKeyLearnReport(new byte[] { 0x04, 0x88, 0xEE, 0x00, 0x00 }, 5));
        Assert.IsFalse(watcher.IsLearningKey);
        Assert.HasCount(1, captured);
        Assert.AreEqual("04 88 EE", captured[0]);

        // Subsequent reports are no longer captured
        Assert.IsFalse(watcher.TryHandleKeyLearnReport(new byte[] { 0x04, 0x85, 0xFF }, 3));
        Assert.HasCount(1, captured);

        // CancelKeyLearn clears an active session
        watcher.BeginKeyLearn(hex => captured.Add(hex));
        Assert.IsTrue(watcher.IsLearningKey);
        watcher.CancelKeyLearn();
        Assert.IsFalse(watcher.IsLearningKey);
        Assert.IsFalse(watcher.TryHandleKeyLearnReport(new byte[] { 0x04, 0x99, 0xAA }, 3));
        Assert.HasCount(1, captured);
    }

    [TestMethod]
    public void FanCurveProfile_CreateDefaultAndCopy_PreserveUseMaxCpuGpuSensor()
    {
        var def = FanCurveProfile.CreateDefault(1);
        Assert.IsFalse(def.UseMaxCpuGpuSensor);

        def.UseMaxCpuGpuSensor = true;
        var copyTrue = def.Copy();
        Assert.IsTrue(copyTrue.UseMaxCpuGpuSensor);

        copyTrue.UseMaxCpuGpuSensor = false;
        var copyFalse = copyTrue.Copy();
        Assert.IsFalse(copyFalse.UseMaxCpuGpuSensor);
        Assert.IsTrue(def.UseMaxCpuGpuSensor);
    }

    [TestMethod]
    public void FanCurveFollower_UseMaxCpuGpuSensor_DrivesBothFansFromMaxTemperature()
    {
        static FanCurveProfile MakeProfile(bool useMaxSensor) => new()
        {
            ControlMode = FanControlMode.Custom,
            RampUpSeconds = 0,
            RampDownSeconds = 0,
            CooldownDwellSeconds = 0,
            HysteresisCelsius = 0,
            MinRpmFloor = 1800,
            UseEcAutoBelowMin = false,
            UseMaxCpuGpuSensor = useMaxSensor,
            CpuPoints = new List<FanCurvePoint>
            {
                new(40, 1800),
                new(50, 2000),
                new(70, 3400),
                new(82, 4800),
                new(95, 6000)
            },
            GpuPoints = new List<FanCurvePoint>
            {
                new(40, 1800),
                new(50, 2000),
                new(70, 3400),
                new(82, 4800),
                new(95, 6000)
            }
        };

        // Case 1: UseMaxCpuGpuSensor = false, CPU=50°C, GPU=82°C -> CPU stays at 50°C (2000 RPM), GPU at 82°C (4800 RPM)
        var independentFollower = new FanCurveFollower();
        var (indCpuDuty, indGpuDuty, _) = independentFollower.EvaluateClosedLoop(
            cpuTemp: 50,
            gpuTemp: 82,
            measuredCpuRpm: 2000,
            measuredGpuRpm: 4800,
            profile: MakeProfile(useMaxSensor: false),
            calibration: null,
            nowMs: 1000);

        Assert.AreEqual(2000.0, independentFollower.LastTargetCpuRpm, 50.0,
            "With UseMaxCpuGpuSensor=false, CPU fan should stay at the 50°C curve point.");
        Assert.AreEqual(4800.0, independentFollower.LastTargetGpuRpm, 50.0,
            "With UseMaxCpuGpuSensor=false, GPU fan should target the 82°C curve point.");
        Assert.IsLessThan(indGpuDuty, indCpuDuty, "CPU duty should remain lower than GPU duty when sensors are independent.");

        // Case 2: UseMaxCpuGpuSensor = true, CPU=50°C, GPU=82°C -> BOTH fans driven to 82°C (4800 RPM)
        var maxSensorFollower = new FanCurveFollower();
        var (maxCpuDuty, maxGpuDuty, _) = maxSensorFollower.EvaluateClosedLoop(
            cpuTemp: 50,
            gpuTemp: 82,
            measuredCpuRpm: 4800,
            measuredGpuRpm: 4800,
            profile: MakeProfile(useMaxSensor: true),
            calibration: null,
            nowMs: 1000);

        Assert.AreEqual(4800.0, maxSensorFollower.LastTargetCpuRpm, 50.0,
            "With UseMaxCpuGpuSensor=true, CPU fan must be driven up to the 82°C point.");
        Assert.AreEqual(4800.0, maxSensorFollower.LastTargetGpuRpm, 50.0,
            "With UseMaxCpuGpuSensor=true, GPU fan must target the 82°C point.");
        Assert.IsGreaterThan(indCpuDuty + 30, maxCpuDuty,
            $"Expected CPU duty ({maxCpuDuty}%) to rise substantially above independent duty ({indCpuDuty}%).");
        Assert.AreEqual(maxGpuDuty, maxCpuDuty, 2);

        // Case 3: Reverse direction (CPU=82°C, GPU=48°C) with UseMaxCpuGpuSensor = true -> GPU also driven to 82°C (4800 RPM)
        var reverseFollower = new FanCurveFollower();
        var (revCpuDuty, revGpuDuty, _) = reverseFollower.EvaluateClosedLoop(
            cpuTemp: 82,
            gpuTemp: 48,
            measuredCpuRpm: 4800,
            measuredGpuRpm: 4800,
            profile: MakeProfile(useMaxSensor: true),
            calibration: null,
            nowMs: 1000);

        Assert.AreEqual(4800.0, reverseFollower.LastTargetCpuRpm, 50.0);
        Assert.AreEqual(4800.0, reverseFollower.LastTargetGpuRpm, 50.0);
        Assert.AreEqual(revCpuDuty, revGpuDuty, 2);
        Assert.AreEqual(FanOverrideReason.Curve, reverseFollower.LastOverrideReason,
            "82°C CPU must not falsely trigger a GPU thermal hard override.");
    }
}
