using System;
using System.Threading;
using NitroController.Core.Configuration;
using NitroController;
using NitroController.Helpers;

namespace NitroController.Battery
{
    public static class BatteryControl
    {
        private const int BatteryLimitDisabled = 0;
        private const int BatteryLimitEnabled = 1;

        public static int GetBatteryLimit()
        {
            try
            {
                return ConfigurationService.Instance.GetCurrent().Battery.ChargeLimitEnabled
                    ? BatteryLimitEnabled
                    : BatteryLimitDisabled;
            }
            catch
            {
                return BatteryLimitDisabled;
            }
        }

        public static void SaveBatteryLimit(int mode)
        {
            try
            {
                bool enabled = NormalizeMode(mode) == BatteryLimitEnabled;
                ConfigurationService.Instance.Update(cfg => cfg.Battery.ChargeLimitEnabled = enabled);
            }
            catch
            {
                // Intentionally ignore write failures.
            }
        }

        /// <summary>
        /// Applies the battery charge limit and verifies readback from Acer EC/WMI,
        /// retrying up to <paramref name="maxAttempts"/> times with backoff when the EC
        /// drops an early startup/resume/AC-transition write.
        /// </summary>
        public static bool ApplyBatteryLimitWithVerification(
            WmiController wmi,
            int mode,
            int maxAttempts = 3,
            int retryDelayMs = 250)
        {
            return ApplyBatteryLimitWithVerification(
                m => wmi.SetBatteryMode(m),
                () => wmi.GetBatteryMode(),
                mode,
                maxAttempts,
                retryDelayMs);
        }

        public static bool ApplyBatteryLimitWithVerification(
            Func<int, bool> setter,
            Func<int> getter,
            int mode,
            int maxAttempts = 3,
            int retryDelayMs = 250)
        {
            int normalizedMode = NormalizeMode(mode);
            int attempts = Math.Clamp(maxAttempts, 1, 5);
            int baseDelay = Math.Clamp(retryDelayMs, 0, 2000);

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                bool wrote = false;
                try { wrote = setter(normalizedMode); }
                catch (Exception ex)
                {
                    AppLogger.Log($"BatteryControl: attempt {attempt}/{attempts} write threw: {ex.Message}");
                }

                int readback = -1;
                try { readback = getter(); }
                catch { readback = -1; }

                // Accept either exact readback match, or write-success when firmware does not support readback (-1).
                if (readback == normalizedMode || (wrote && readback < 0))
                {
                    AppLogger.Log(readback < 0
                        ? $"BatteryControl: firmware accepted battery charge limit mode {normalizedMode} ({GetLimitLabel(normalizedMode)}) on attempt {attempt}/{attempts}, but it could not be read back."
                        : $"BatteryControl: verified battery charge limit mode {normalizedMode} ({GetLimitLabel(normalizedMode)}) on attempt {attempt}/{attempts} (readback={readback}).");
                    return true;
                }

                AppLogger.Log($"BatteryControl: attempt {attempt}/{attempts} mismatch for mode {normalizedMode} (wrote={wrote}, readback={readback}).");
                if (attempt < attempts && baseDelay > 0)
                    Thread.Sleep(baseDelay * attempt);
            }

            AppLogger.Log($"BatteryControl: failed to verify battery charge limit mode {normalizedMode} ({GetLimitLabel(normalizedMode)}) after {attempts} attempts.");
            return false;
        }

        public static bool SetBatteryLimit(WmiController wmi, int mode)
        {
            int normalizedMode = NormalizeMode(mode);
            SaveBatteryLimit(normalizedMode);
            return ApplyBatteryLimitWithVerification(wmi, normalizedMode);
        }

        /// <summary>
        /// Changes the limit on the hardware only. For a full charge or a calibration, which must not turn off
        /// the saved 80% preference: the app may close or the laptop may restart before the cycle ends.
        /// </summary>
        public static bool SetTemporaryBatteryLimit(WmiController wmi, int mode) =>
            ApplyBatteryLimitWithVerification(wmi, NormalizeMode(mode));

        private static int NormalizeMode(int mode) => mode == BatteryLimitEnabled ? BatteryLimitEnabled : BatteryLimitDisabled;

        private static string GetLimitLabel(int mode) => mode == BatteryLimitEnabled ? "80%" : "100%";
    }
}
