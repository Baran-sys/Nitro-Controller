using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NitroController.Battery;

public readonly record struct BatteryHealthSnapshot(
    bool HasBattery,
    uint DesignedCapacityMwh,
    uint FullChargedCapacityMwh,
    uint CycleCount,
    double? HealthPercent,
    double? WearPercent)
{
    public static readonly BatteryHealthSnapshot Unavailable = new(false, 0, 0, 0, null, null);

    public string FormatSummary()
    {
        if (!HasBattery)
            return "Battery health: Unavailable";

        string healthText = HealthPercent.HasValue
            ? $"{HealthPercent.Value.ToString("0.0", CultureInfo.InvariantCulture)}%"
            : "N/A";
        string capText = DesignedCapacityMwh > 0 && FullChargedCapacityMwh > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{FullChargedCapacityMwh / 1000.0:0.0} / {DesignedCapacityMwh / 1000.0:0.0} Wh")
            : FullChargedCapacityMwh > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{FullChargedCapacityMwh / 1000.0:0.0} Wh")
                : "N/A";
        string cycleText = CycleCount > 0 ? $" · {CycleCount} cycles" : string.Empty;
        return $"Health: {healthText} ({capText}){cycleText}";
    }
}

/// <summary>
/// Reads battery design capacity, full-charged capacity, wear percentage, and cycle count
/// directly via Win32 IOCTL_BATTERY_QUERY_INFORMATION with root\WMI fallback.
/// </summary>
public static unsafe class BatteryHealthReader
{
    private static readonly Guid GuidDevinterfaceBattery = new(0x72631e54, 0x78a4, 0x11d0, 0xbc, 0xf7, 0x00, 0xaa, 0x00, 0xb7, 0xb3, 0x2a);

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;

    private const uint IoctlBatteryQueryTag = 0x00294040;
    private const uint IoctlBatteryQueryInformation = 0x00294044;
    private const uint BatterySystemBattery = 0x80000000u;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_QUERY_INFORMATION
    {
        public uint BatteryTag;
        public int InformationLevel;
        public uint AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_INFORMATION
    {
        public uint Capabilities;
        public byte Technology;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public uint Chemistry;
        public uint DesignedCapacity;
        public uint FullChargedCapacity;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData,
        uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, void* lpInBuffer, uint nInBufferSize,
        void* lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    private const uint BatteryCapacityRelative = 0x40000000u;
    private const uint BatteryUnknownCapacity = 0xFFFFFFFFu;

    /// <summary>
    /// Capacity in mWh, or 0 when the battery reports it as unknown (0xFFFFFFFF) or in relative units,
    /// where the number is a percentage or an arbitrary scale rather than energy.
    /// </summary>
    internal static uint UsableCapacityMwh(uint rawCapacity, uint capabilities = 0) =>
        rawCapacity == BatteryUnknownCapacity || (capabilities & BatteryCapacityRelative) != 0 ? 0 : rawCapacity;

    public static BatteryHealthSnapshot Compute(uint designedCapacityMwh, uint fullChargedCapacityMwh, uint cycleCount)
    {
        if (designedCapacityMwh == 0 && fullChargedCapacityMwh == 0)
            return BatteryHealthSnapshot.Unavailable;

        double? health = null;
        double? wear = null;
        if (designedCapacityMwh > 0 && fullChargedCapacityMwh > 0)
        {
            double pct = Math.Clamp((double)fullChargedCapacityMwh / designedCapacityMwh * 100.0, 0.0, 120.0);
            health = Math.Round(pct, 1);
            wear = Math.Round(Math.Clamp(100.0 - pct, 0.0, 100.0), 1);
        }

        return new BatteryHealthSnapshot(
            HasBattery: true,
            DesignedCapacityMwh: designedCapacityMwh,
            FullChargedCapacityMwh: fullChargedCapacityMwh,
            CycleCount: cycleCount,
            HealthPercent: health,
            WearPercent: wear);
    }

    public static BatteryHealthSnapshot Read()
    {
        if (TryReadViaIoctl(out var snapshot))
            return snapshot;

        return ReadViaWmiFallback();
    }

    private static bool TryReadViaIoctl(out BatteryHealthSnapshot snapshot)
    {
        snapshot = BatteryHealthSnapshot.Unavailable;
        uint totalDesign = 0;
        uint totalFull = 0;
        uint maxCycles = 0;
        bool foundAny = false;

        Guid guid = GuidDevinterfaceBattery;
        IntPtr hDevInfo = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
            return false;

        try
        {
            var did = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref guid, index, ref did); index++)
            {
                SetupDiGetDeviceInterfaceDetail(hDevInfo, ref did, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize <= 4) continue;

                IntPtr pDetail = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    Marshal.WriteInt32(pDetail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(hDevInfo, ref did, pDetail, reqSize, out _, IntPtr.Zero))
                        continue;

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(pDetail, 4));
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    using var handle = CreateFile(path, GenericRead, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
                    if (handle.IsInvalid) continue;

                    uint waitMs = 0;
                    uint tag = 0;
                    if (!DeviceIoControl(handle, IoctlBatteryQueryTag, &waitMs, sizeof(uint), &tag, sizeof(uint), out uint tagBytes, IntPtr.Zero)
                        || tagBytes < sizeof(uint) || tag == 0)
                        continue;

                    var query = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 0, AtRate = 0 };
                    BATTERY_INFORMATION info = default;
                    if (!DeviceIoControl(handle, IoctlBatteryQueryInformation, &query, (uint)sizeof(BATTERY_QUERY_INFORMATION),
                        &info, (uint)sizeof(BATTERY_INFORMATION), out uint infoBytes, IntPtr.Zero)
                        || infoBytes < (uint)sizeof(BATTERY_INFORMATION))
                        continue;

                    if ((info.Capabilities & BatterySystemBattery) == 0)
                        continue;

                    foundAny = true;
                    totalDesign += UsableCapacityMwh(info.DesignedCapacity, info.Capabilities);
                    totalFull += UsableCapacityMwh(info.FullChargedCapacity, info.Capabilities);
                    if (info.CycleCount > maxCycles) maxCycles = info.CycleCount;
                }
                finally
                {
                    Marshal.FreeHGlobal(pDetail);
                }
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        if (!foundAny) return false;
        snapshot = Compute(totalDesign, totalFull, maxCycles);
        return snapshot.HasBattery;
    }

    private static BatteryHealthSnapshot ReadViaWmiFallback()
    {
        uint design = 0;
        uint full = 0;
        uint cycles = 0;
        try
        {
            using var s1 = new ManagementObjectSearcher(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData");
            foreach (ManagementObject obj in s1.Get())
                design += UsableCapacityMwh(Convert.ToUInt32(obj["DesignedCapacity"] ?? 0));
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        try
        {
            using var s2 = new ManagementObjectSearcher(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
            foreach (ManagementObject obj in s2.Get())
                full += UsableCapacityMwh(Convert.ToUInt32(obj["FullChargedCapacity"] ?? 0));
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        try
        {
            using var s3 = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount");
            foreach (ManagementObject obj in s3.Get())
            {
                uint c = Convert.ToUInt32(obj["CycleCount"] ?? 0);
                if (c > cycles) cycles = c;
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        return Compute(design, full, cycles);
    }
}
