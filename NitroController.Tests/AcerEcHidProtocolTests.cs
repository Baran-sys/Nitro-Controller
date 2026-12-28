using NitroController.Core.Hardware;

namespace NitroController.Tests;

[TestClass]
public sealed class AcerEcHidProtocolTests
{
    private static EcHidReply Reply(ushort status, EcHidCommand command, params byte[] payload)
    {
        byte[] report = new byte[AcerEcHidProtocol.ReportLength];
        report[0] = AcerEcHidProtocol.ReportId;
        report[1] = (byte)status;
        report[2] = (byte)(status >> 8);
        report[3] = (byte)command;
        report[4] = (byte)((ushort)command >> 8);
        payload.CopyTo(report, 5);
        return AcerEcHidProtocol.Decode(report)!;
    }

    [TestMethod]
    public void Requests_HaveTheExactBytesTheFirmwareExpects()
    {
        AssertStartsWith(AcerEcHidProtocol.ModeRequest(), 0xA0, 0x00, 0xA0, 0x01, 0x00, 0x02);
        AssertStartsWith(AcerEcHidProtocol.SetModeRequest(3), 0xA0, 0x00, 0xA0, 0x01, 0x00, 0x01, 0x03);
        AssertStartsWith(AcerEcHidProtocol.StatusRequest(EcHidStatus.ModeCapability), 0xA0, 0x00, 0xA0, 0x00, 0x00, 0x05);
    }

    [TestMethod]
    public void OversizedPayload_IsCutToTheReport()
    {
        byte[] payload = Enumerable.Repeat((byte)0x7F, 100).ToArray();
        byte[] report = AcerEcHidProtocol.Request(EcHidCommand.Device, AcerEcHidProtocol.Set, payload);

        Assert.HasCount(AcerEcHidProtocol.ReportLength, report);
        Assert.AreEqual(AcerEcHidProtocol.Set, report[5]);
        Assert.IsTrue(report.Skip(6).All(b => b == 0x7F));
    }

    [TestMethod]
    public void Decode_RejectsForeignAndShortReports()
    {
        Assert.IsNull(AcerEcHidProtocol.Decode([]));
        Assert.IsNull(AcerEcHidProtocol.Decode([0xA0, 0x00, 0xE0, 0x01, 0x00]));
        Assert.IsNull(AcerEcHidProtocol.Decode([0xA1, 0x00, 0xE0, 0x01, 0x00, 0x00]));

        var shortest = AcerEcHidProtocol.Decode([0xA0, 0x00, 0xE0, 0x01, 0x00, 0x04]);
        Assert.AreEqual((byte)0x04, AcerEcHidProtocol.DecodeMode(shortest!));
        Assert.AreEqual((byte)0, shortest!.Byte(60), "Bytes past the end read as zero.");
        Assert.AreEqual((ushort)0, shortest.Word(4), "A word that is only half there reads as zero.");
    }

    [TestMethod]
    public void Answers_CountOnlyWhenFinishedAndForTheSameCommand()
    {
        const ushort busy = 0xE002;
        var done = Reply(AcerEcHidProtocol.StatusDone, EcHidCommand.Mode, 4);
        var otherCommand = Reply(AcerEcHidProtocol.StatusDone, EcHidCommand.Device, 4);
        var unsupported = Reply(AcerEcHidProtocol.StatusUnsupported, EcHidCommand.Mode, 4);
        var pending = Reply(busy, EcHidCommand.Mode, 4);

        Assert.IsTrue(AcerEcHidProtocol.Accepted(done, EcHidCommand.Mode));
        Assert.AreEqual((byte)4, AcerEcHidProtocol.DecodeMode(done));
        foreach (var reply in new[] { otherCommand, unsupported, pending })
        {
            Assert.IsFalse(AcerEcHidProtocol.Accepted(reply, EcHidCommand.Mode));
            Assert.IsNull(AcerEcHidProtocol.DecodeMode(reply));
        }

        Assert.IsTrue(unsupported.Final, "An unsupported command must end the wait.");
        Assert.IsFalse(pending.Final);
    }

    [TestMethod]
    public void Status_WithAnotherTypeEchoedBack_IsIgnored()
    {
        var newer = new EcHidVersion(0, 6);
        var reply = Reply(AcerEcHidProtocol.StatusDone, EcHidCommand.Status, (byte)EcHidStatus.Adapter, 0, 0x34, 0x12);

        Assert.AreEqual((ushort)0x1234, AcerEcHidProtocol.DecodeStatus(reply, EcHidStatus.Adapter, newer));
        Assert.IsNull(AcerEcHidProtocol.DecodeStatus(reply, EcHidStatus.ModeCapability, newer));

        // Older firmware does not echo the type and puts the value where the echo would be.
        var older = Reply(AcerEcHidProtocol.StatusDone, EcHidCommand.Status, 0x34, 0x12);
        Assert.AreEqual((ushort)0x1234, AcerEcHidProtocol.DecodeStatus(older, EcHidStatus.Adapter, new EcHidVersion(0, 5)));
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(2, 1)]
    [DataRow(3, 3)]
    [DataRow(4, 4)]
    [DataRow(5, 5)]
    [DataRow(0, 0)]
    [DataRow(6, 0)]
    [DataRow(0xFFFF, 0)]
    public void EveryModeOfACapability_SurvivesTheTripToTheFirmwareAndBack(int capability, int modeCount)
    {
        var modes = AcerEcHidProtocol.DecodeSupportedModes((ushort)capability);
        Assert.HasCount(modeCount, modes);
        foreach (byte mode in modes)
        {
            byte? value = AcerEcHidProtocol.EncodeModeValue(modes, mode);
            Assert.IsNotNull(value);
            Assert.AreEqual(mode, AcerEcHidProtocol.DecodeModeValue(modes, value.Value));
        }

        Assert.IsNull(AcerEcHidProtocol.EncodeModeValue(modes, 0x03), "An unknown mode must never be sent.");
        Assert.IsNull(AcerEcHidProtocol.DecodeModeValue(modes, (byte)modeCount));
    }

    private static void AssertStartsWith(byte[] report, params byte[] expected)
    {
        Assert.HasCount(AcerEcHidProtocol.ReportLength, report);
        CollectionAssert.AreEqual(expected, report[..expected.Length]);
        Assert.IsTrue(report.Skip(expected.Length).All(b => b == 0), "Unused bytes must stay zero.");
    }
}
