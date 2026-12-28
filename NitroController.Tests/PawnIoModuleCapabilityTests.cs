using System.Buffers.Binary;
using System.Text;
using NitroController.Core.Hardware;

namespace NitroController.Tests;

/// <summary>
/// Reads the bundled PawnIO modules (Pawn AMX, 64-bit cells behind a signature) so the app's idea of what
/// the driver can do cannot drift from what the module really accepts.
/// </summary>
[TestClass]
public class PawnIoModuleCapabilityTests
{
    private const long CaseTable = 0x4A;

    private static byte[] Amx(string module)
    {
        using var stream = typeof(PawnIoModule).Assembly
            .GetManifestResourceStream($"NitroController.Core.Resources.PawnIO.{module}.bin")!;
        var blob = new byte[stream.Length];
        stream.ReadExactly(blob);
        return blob[(4 + BinaryPrimitives.ReadInt32LittleEndian(blob))..];
    }

    private static int Header(byte[] amx, int offset) => BinaryPrimitives.ReadInt32LittleEndian(amx.AsSpan(offset));

    private static List<string> PublicFunctions(byte[] amx)
    {
        int size = BinaryPrimitives.ReadInt16LittleEndian(amx.AsSpan(10));
        var names = new List<string>();
        for (int entry = Header(amx, 32); entry < Header(amx, 36); entry += size)
        {
            int start = Header(amx, entry + size - 4);
            names.Add(Encoding.ASCII.GetString(amx, start, Array.IndexOf(amx, (byte)0, start) - start));
        }
        return names;
    }

    /// <summary>The case labels of every switch: a table is its opcode, a count, a default jump, then label/jump pairs.</summary>
    private static List<uint[]> SwitchLabels(byte[] amx)
    {
        int code = Header(amx, 12);
        var cells = new long[(Header(amx, 16) - code) / 8];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = BinaryPrimitives.ReadInt64LittleEndian(amx.AsSpan(code + i * 8));
        var tables = new List<uint[]>();
        for (int i = 0; i + 2 < cells.Length; i++)
        {
            if (cells[i] != CaseTable || cells[i + 1] is < 2 or > 200 || i + 3 + cells[i + 1] * 2 > cells.Length) continue;
            var labels = Enumerable.Range(0, (int)cells[i + 1]).Select(n => cells[i + 3 + n * 2]).ToArray();
            if (labels.All(label => label is > 0 and <= uint.MaxValue) && labels.SequenceEqual(labels.Order()))
                tables.Add(labels.Select(label => (uint)label).ToArray());
        }
        return tables;
    }

    [TestMethod]
    public void IntelModule_WritesExactlyTheRegistersTheAppExpects()
    {
        var tables = SwitchLabels(Amx("IntelMSR"));
        Assert.HasCount(2, tables, "Expected one list of readable and one of writable registers.");
        CollectionAssert.AreEqual(PawnIoCpuDriverBackend.IntelWritableMsrs, tables.MinBy(table => table.Length));

        uint[] readable = tables.MaxBy(table => table.Length)!;
        foreach (uint msr in new[] { 0xCEu, 0x1A2u, 0x1B1u, 0x606u, 0x610u, 0x611u })
            CollectionAssert.Contains(readable, msr);
    }

    [TestMethod]
    public void PawnIoBackend_AllowsPowerLimitsButNotProchotOrPhysicalMemory()
    {
        CpuVendorHelper.IsAmdOverrideForTests = false;
        try
        {
            using var backend = new PawnIoCpuDriverBackend();
            Assert.IsTrue(backend.CanWriteMsr(CpuPowerLimitController.MSR_PKG_POWER_LIMIT));
            Assert.IsFalse(backend.CanWriteMsr(CpuProchotController.TemperatureTargetMsr));
            Assert.IsFalse(backend.SupportsPhysicalMemory);
            Assert.IsFalse(new CpuProchotController(backend).IsWritable);
        }
        finally { CpuVendorHelper.IsAmdOverrideForTests = null; }
    }

    [TestMethod]
    public void AmdModule_CannotWriteTheSmuMailbox()
    {
        var functions = PublicFunctions(Amx("AMDFamily17"));
        CollectionAssert.Contains(functions, "ioctl_read_smn");
        CollectionAssert.DoesNotContain(functions, "ioctl_write_smn",
            "The module can write SMN now: CPU limits on AMD may be possible, so revisit AreCpuLimitsUnsupported.");
    }
}
