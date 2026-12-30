using System;
using System.Runtime.InteropServices;

namespace NitroController.Mode
{
    /// <summary>
    /// Maps Acer performance modes to Windows power overlays and (on models without
    /// hardware WMI 0x0B operating-mode support, e.g. AN515-45 / NitroSense 3.0)
    /// standard Windows power plans.
    /// </summary>
    public static class WindowsPowerPolicy
    {
        public const int OverlayEfficiency = 0;
        public const int OverlayBalanced = 1;
        public const int OverlayPerformance = 2;

        public static readonly Guid SchemePowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
        public static readonly Guid SchemeBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
        public static readonly Guid SchemeHighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

        /// <summary>
        /// Optional per-mode Windows power overlay resolver (returns null for Auto, or 0=Efficiency, 1=Balanced, 2=Performance).
        /// </summary>
        public static Func<byte, int?>? PerModeOverlayResolver { get; set; }

        /// <summary>The Windows power plan the user paired with a mode, or null.</summary>
        public static Func<byte, Guid?>? PerModePlanResolver { get; set; }

        /// <summary>Selects the Windows power mode; the power plan stays as it is.</summary>
        public static void ApplyOverlay(int overlay)
        {
            if (WindowsPowerPlans.WritesBlocked) return;
            _ = PowerSetActiveOverlayScheme(overlay switch
            {
                OverlayEfficiency => NitroController.Helpers.AcerWmi.WindowsPowerOverlayEfficiency,
                OverlayPerformance => NitroController.Helpers.AcerWmi.WindowsPowerOverlayPerformance,
                _ => NitroController.Helpers.AcerWmi.WindowsPowerOverlayBalanced
            });
        }

        public static int OverlaySchemeForMode(byte acerMode)
        {
            int defaultOverlay = acerMode switch
            {
                0x00 or 0x06 => OverlayEfficiency,
                0x04 or 0x05 => OverlayPerformance,
                0x01 => OverlayBalanced,
                _ => throw new ArgumentOutOfRangeException(nameof(acerMode))
            };

            int? custom = PerModeOverlayResolver?.Invoke(acerMode);
            if (custom is OverlayEfficiency or OverlayBalanced or OverlayPerformance)
                return custom.Value;

            return defaultOverlay;
        }

        public static Guid PowerSchemeForOverlay(int overlay) => overlay switch
        {
            OverlayEfficiency => SchemePowerSaver,
            OverlayPerformance => SchemeHighPerformance,
            _ => SchemeBalanced
        };

        public static Guid PowerSchemeForMode(byte acerMode)
        {
            int overlay = OverlaySchemeForMode(acerMode);
            return PowerSchemeForOverlay(overlay);
        }

        /// <summary>
        /// Activates the matching Windows power plan when hardware WMI 0x0B operating modes
        /// are unavailable. Falls back to Balanced if the target built-in plan is absent
        /// (common on Modern Standby Windows 11 images).
        /// </summary>
        public static bool TryApplyPowerSchemeForMode(byte acerMode)
        {
            try
            {
                // The user's own choice comes before the built-in plans.
                if (PerModePlanResolver?.Invoke(acerMode) is { } chosen && WindowsPowerPlans.Activate(chosen))
                    return true;
                Guid target = PowerSchemeForMode(acerMode);
                if (WindowsPowerPlans.Activate(target))
                    return true;
                if (target != SchemeBalanced)
                {
                    return WindowsPowerPlans.Activate(SchemeBalanced);
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveOverlayScheme(Guid scheme);
    }
}
