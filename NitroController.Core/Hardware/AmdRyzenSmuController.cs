using System;
using System.Threading;

namespace NitroController.Core.Hardware;

/// <summary>
/// AMD Ryzen mobile SMU power limit controller (STAPM / Fast PPT / Slow PPT / Tctl Temp Limit)
/// via official signed PawnIO AMDFamily17 SMN mailbox IOCTLs.
/// Strictly bounds-checked and gracefully reports unavailability on unsupported CPUs or when PawnIO is missing.
/// </summary>
public static class AmdRyzenSmuController
{
    public const int MinPowerLimitWatts = 5;
    public const int MaxPowerLimitWatts = 150;
    public const int MinTctlCelsius = 65;
    public const int MaxTctlCelsius = 100;

    // Standard Ryzen Mobile (Renoir / Cezanne / Rembrandt / Phoenix / Hawk Point / Strix Point) MP1 SMU SMN registers
    public const uint Mp1MsgAddr = 0x03B10528;
    public const uint Mp1RspAddr = 0x03B10564;
    public const uint Mp1ArgAddr = 0x03B10998;

    // Mobile SMU message IDs (RyzenAdj / Universal x86 Tuning Utility canonical IDs)
    public const uint MsgSetStapmLimit = 0x14;
    public const uint MsgSetFastLimit = 0x15;
    public const uint MsgSetSlowLimit = 0x16;
    public const uint MsgSetTctlTemp = 0x19;

    public const uint SmuResponseOk = 0x01;

    private static readonly object SmuGate = new();

    public static uint WattsToMilliwatts(int watts) =>
        (uint)(Math.Clamp(watts, MinPowerLimitWatts, MaxPowerLimitWatts) * 1000);

    public static (bool Success, string Status) TryApplyPowerLimits(int stapmAndSlowWatts, int fastWatts, int? tctlCelsius = null)
    {
        if (!CpuVendorHelper.IsAmd)
            return (false, "AMD SMU is only available on AMD Ryzen processors.");

        int clampedSlow = Math.Clamp(stapmAndSlowWatts, MinPowerLimitWatts, MaxPowerLimitWatts);
        int clampedFast = Math.Clamp(Math.Max(fastWatts, clampedSlow), MinPowerLimitWatts, MaxPowerLimitWatts);

        lock (SmuGate)
        {
            using var module = PawnIoModule.TryOpen("AMDFamily17", out string? err);
            if (module is null)
                return (false, $"AMD SMU unavailable (PawnIO required): {err}");

            // Stop at the first refused message: the bundled AMDFamily17 module exports ioctl_read_smn but no
            // ioctl_write_smn, so each further attempt would only wait for a mailbox that cannot be written.
            bool applied = SendSmuMessageLocked(module, MsgSetStapmLimit, WattsToMilliwatts(clampedSlow))
                && SendSmuMessageLocked(module, MsgSetSlowLimit, WattsToMilliwatts(clampedSlow))
                && SendSmuMessageLocked(module, MsgSetFastLimit, WattsToMilliwatts(clampedFast))
                && (!tctlCelsius.HasValue
                    || SendSmuMessageLocked(module, MsgSetTctlTemp, (uint)Math.Clamp(tctlCelsius.Value, MinTctlCelsius, MaxTctlCelsius)));

            return applied
                ? (true, $"AMD SMU limits applied (STAPM/Slow={clampedSlow}W, Fast={clampedFast}W).")
                : (false, "CPU power limits are not available on AMD processors with the bundled PawnIO module.");
        }
    }

    private static bool SendSmuMessageLocked(PawnIoModule module, uint msgId, uint arg0)
    {
        if (!WaitForSmuReady(module))
            return false;

        if (!WriteSmn(module, Mp1RspAddr, 0))
            return false;
        if (!WriteSmn(module, Mp1ArgAddr, arg0))
            return false;
        if (!WriteSmn(module, Mp1MsgAddr, msgId))
            return false;

        return WaitForSmuReady(module, out uint rsp) && rsp == SmuResponseOk;
    }

    private static bool WaitForSmuReady(PawnIoModule module) => WaitForSmuReady(module, out _);

    private static bool WaitForSmuReady(PawnIoModule module, out uint response)
    {
        response = 0;
        for (int i = 0; i < 40; i++)
        {
            if (ReadSmn(module, Mp1RspAddr, out response) && response != 0)
                return true;
            Thread.Sleep(5);
        }
        return false;
    }

    private static bool ReadSmn(PawnIoModule module, uint address, out uint value)
    {
        value = 0;
        Span<ulong> input = [address];
        Span<ulong> output = stackalloc ulong[1];
        if (!module.TryExecute("ioctl_read_smn", input, output, out int written) || written < 1)
            return false;
        value = (uint)(output[0] & 0xFFFFFFFFUL);
        return true;
    }

    private static bool WriteSmn(PawnIoModule module, uint address, uint value)
    {
        Span<ulong> input = [address, value];
        return module.TryExecute("ioctl_write_smn", input, Span<ulong>.Empty, out _);
    }
}
