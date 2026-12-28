using NitroController.Battery;

namespace NitroController.Tests;

[TestClass]
public class BatteryReadingTests
{
    private sealed class Device(uint tag, int rate) : IBatteryDeviceHandle
    {
        public uint Tag = tag;
        public bool TryQueryTag(out uint value) { value = Tag; return value != 0; }
        public bool TryQueryInformation(uint value, out uint capabilities)
        { capabilities = BatteryPowerInterpreter.BatterySystemBattery; return value == Tag; }
        public bool TryQueryStatus(uint value, out uint state, out int milliwatts)
        { state = 0; milliwatts = rate; return Tag != 0 && value == Tag; }
        public void Dispose() { }
    }

    private sealed class Transport(params Device[] devices) : IBatteryDeviceTransport
    {
        public int Enumerations;
        public SystemPowerInfo GetSystemPowerInfo() => new(true, false, 70);
        public IReadOnlyList<string> EnumerateBatteryDevicePaths()
        { Enumerations++; return devices.Select((_, index) => index.ToString()).ToArray(); }
        public IBatteryDeviceHandle? OpenDevice(string path) => devices[int.Parse(path)];
        public void Dispose() { }
    }

    [TestMethod]
    public void EmptySlotBeforeTheRealBattery_DoesNotHideIt()
    {
        var transport = new Transport(new Device(0, 0), new Device(7, -21500));
        using var reader = new BatteryPowerReader(transport);
        for (int i = 0; i < 3; i++)
        {
            var reading = reader.Read();
            Assert.IsTrue(reading.HasBattery);
            Assert.AreEqual(-21.5, reading.PowerWatts);
        }
        Assert.AreEqual(1, transport.Enumerations, "An empty slot must not force a new device search on every read.");
    }

    [TestMethod]
    public void BatteryThatStopsAnswering_IsSearchedForAgain()
    {
        var device = new Device(7, -10000);
        var transport = new Transport(device);
        using var reader = new BatteryPowerReader(transport);
        Assert.IsTrue(reader.Read().HasBattery);
        device.Tag = 0;
        Assert.IsFalse(reader.Read().HasBattery);
        Assert.AreEqual(2, transport.Enumerations);
        device.Tag = 9;
        Assert.AreEqual(-10.0, reader.Read().PowerWatts);
    }

    [TestMethod]
    public void UnknownAndRelativeCapacities_AreNotCountedAsEnergy()
    {
        Assert.AreEqual(57500u, BatteryHealthReader.UsableCapacityMwh(57500));
        Assert.AreEqual(0u, BatteryHealthReader.UsableCapacityMwh(0xFFFFFFFF));
        Assert.AreEqual(0u, BatteryHealthReader.UsableCapacityMwh(100, 0xC0000000));

        var unknownFull = BatteryHealthReader.Compute(57500, BatteryHealthReader.UsableCapacityMwh(0xFFFFFFFF), 12);
        Assert.IsTrue(unknownFull.HasBattery);
        Assert.IsNull(unknownFull.HealthPercent);
    }

    [TestMethod]
    public void HealthSummary_UsesOneNumberStyle()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("tr-TR");
            Assert.AreEqual("Health: 85.0% (48.9 / 57.5 Wh)", BatteryHealthReader.Compute(57500, 48900, 0).FormatSummary());
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
