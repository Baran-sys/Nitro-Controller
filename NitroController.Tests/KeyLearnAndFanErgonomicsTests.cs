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
}
