using System;
using System.Diagnostics;
using System.IO;
using NitroController.Helpers;

namespace NitroController.Mode
{
    /// <summary>
    /// Governs CPU Boost and hardware power limits.
    /// Uses the bundled CPU driver for MSR/MMIO limits and powercfg for boost.
    /// </summary>
    public class PowerLimitController
    {
        private static readonly object CpuLimitGate = new();
        private static readonly object PowerCfgGate = new();
        public static string LastCpuPowerLimitStatus { get; private set; } = "CPU limits have not been applied.";
        /// <summary>
        /// Applies matching limits through the bundled driver's verified MSR/MMIO transaction.
        /// A partial result returns false and is described by LastCpuPowerLimitStatus.
        /// </summary>
        public static bool SetCpuPowerLimits(
            int pl1Watts,
            int pl2Watts,
            bool pl2Enable = true,
            int tauSeconds = NitroController.Core.Driver.CpuPowerLimitConfiguration.FactoryTauSeconds,
            int? staticPl1FloorWatts = null,
            int? staticPl2FloorWatts = null,
            bool restoreMsrToStaticFloor = false)
        {
            lock (CpuLimitGate)
            {
            if (NitroController.Core.Diagnostics.ExternalTuningLock.SkipWrite(NitroController.Core.Diagnostics.ExternalTuningArea.CpuLimits))
            {
                LastCpuPowerLimitStatus = NitroController.Core.Hardware.CpuPowerLimitController.ManagedByThrottleStopStatus;
                return true;
            }
            if (NitroController.Core.Hardware.CpuVendorHelper.IsAmd)
            {
                var (smuOk, smuStatus) = NitroController.Core.Hardware.AmdRyzenSmuController.TryApplyPowerLimits(pl1Watts, pl2Watts);
                LastCpuPowerLimitStatus = smuStatus;
                AppLogger.Log(LastCpuPowerLimitStatus);
                return smuOk;
            }
            pl1Watts = Math.Clamp(pl1Watts, 5, NitroController.Core.Driver.CpuPowerLimitConfiguration.MaxPowerLimitWatts);
            pl2Watts = Math.Clamp(pl2Watts, pl1Watts, NitroController.Core.Driver.CpuPowerLimitConfiguration.MaxPowerLimitWatts);
            var driverController = NitroController.Core.Hardware.CpuDriverRuntime.PowerLimits;
            var backend = NitroController.Core.Hardware.CpuDriverRuntime.Backend;
            if (driverController == null || backend == null)
            {
                LastCpuPowerLimitStatus = NitroController.Core.Hardware.CpuDriverRuntime.Status;
                AppLogger.Log(LastCpuPowerLimitStatus);
                return false;
            }

            // Allow MSR-only fallback (mchbar == 0) if MCHBAR cannot be discovered;
            // ExecuteCombinedTransaction will enforce MMIO only when strictly needed.
            backend.TryReadMchbar(out ulong mchbar);
            var result = driverController.ExecuteCombinedTransaction(mchbar, pl1Watts, pl2Watts, pl2Enable, tauSeconds, staticPl1FloorWatts, staticPl2FloorWatts, restoreMsrToStaticFloor);
            LastCpuPowerLimitStatus = result.Status;
            AppLogger.Log(LastCpuPowerLimitStatus);
            return result.Success;
            }
        }

        /// <summary>
        /// Sets Windows PERFBOOSTMODE on the active scheme (AC + DC).
        /// 0 Disabled, 1 Enabled, 2 Aggressive, 3 Efficient Enabled, 4 Efficient Aggressive,
        /// 5 Aggressive At Guaranteed, 6 Efficient Aggressive At Guaranteed.
        /// </summary>
        public static int EnergySaverBatteryThreshold(bool enabled) => enabled ? 100 : 0;

        /// <summary>
        /// Windows applies this DC threshold only while the laptop is on battery.
        /// 100 turns Energy Saver on for the whole battery session. 0 leaves it off.
        /// USB-C and the AC adapter both count as plugged in, so this stays off there.
        /// </summary>
        public static void SetEnergySaverOnBattery(bool enabled)
        {
            lock (PowerCfgGate)
            {
            int threshold = EnergySaverBatteryThreshold(enabled);
            if (!RunPowerCfg($"-setdcvalueindex scheme_current sub_energysaver esbattthreshold {threshold}") ||
                !RunPowerCfg("-setactive scheme_current")) return;
            AppLogger.Log($"Windows Energy Saver on battery: {(enabled ? "on" : "off")} (threshold {threshold}).");
            }
        }

        public static bool SetCpuBoost(int value) =>
            NitroController.Core.Diagnostics.ExternalTuningLock.SkipWrite(NitroController.Core.Diagnostics.ExternalTuningArea.CpuLimits) || WriteCpuBoost(value);

        /// <summary>Writes while ThrottleStop runs too; the caller decides whether that is right.</summary>
        public static bool WriteCpuBoost(int value)
        {
            lock (PowerCfgGate)
            {
            value = Math.Clamp(value, 0, 6);
            return RunPowerCfg($"-setacvalueindex scheme_current sub_processor perfboostmode {value}") &&
                RunPowerCfg($"-setdcvalueindex scheme_current sub_processor perfboostmode {value}") &&
                RunPowerCfg("-setactive scheme_current");
            }
        }

        private static bool RunPowerCfg(string args)
        {
            if (WindowsPowerPlans.WritesBlocked) return true;
            bool success = RunCommand(System.IO.Path.Combine(Environment.SystemDirectory, "powercfg.exe"), args, 5000, out string error);
            if (!success) AppLogger.Error($"powercfg {args} failed: {error}");
            return success;
        }

        private static bool RunCommand(string executable, string args, int timeoutMs, out string error)
        {
            error = string.Empty;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var process = Process.Start(psi);
                if (process == null) { error = "The process could not be started."; return false; }
                if (!process.WaitForExit(timeoutMs))
                {
                    error = $"Command timed out after {timeoutMs} ms.";
                    try { process.Kill(entireProcessTree: true); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    return false;
                }
                if (process.ExitCode != 0) { error = $"Command exited with code {process.ExitCode}."; return false; }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
