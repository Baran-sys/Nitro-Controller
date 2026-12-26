using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NitroController.Helpers
{
    public static class DisplayManager
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool SetDeviceGammaRamp(IntPtr hDC, ref GammaRamp lpRamp);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, int dwflags, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct GammaRamp
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Red;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Green;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
            public ushort[] Blue;
        }

        private const int DM_DISPLAYFREQUENCY = 0x400000;
        private const int CDS_UPDATEREGISTRY = 0x01;

        public static string? GetPrimaryDeviceName()
        {
            var dispDev = new DISPLAY_DEVICE();
            dispDev.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            uint devIdx = 0;
            while (EnumDisplayDevices(null, devIdx, ref dispDev, 0))
            {
                if ((dispDev.StateFlags & 4) != 0) // DISPLAY_DEVICE_PRIMARY_DEVICE
                {
                    return dispDev.DeviceName;
                }
                devIdx++;
            }
            return null;
        }

        /// <summary>Windows' active primary-display adapter; this does not open a vendor GPU client.</summary>
        public static string? GetPrimaryDisplayGpuName()
        {
            for (uint index = 0; ; index++)
            {
                var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevices(null, index, ref device, 0)) return null;
                // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP | DISPLAY_DEVICE_PRIMARY_DEVICE
                if ((device.StateFlags & 5) == 5)
                    return string.IsNullOrWhiteSpace(device.DeviceString) ? null : device.DeviceString.Trim();
            }
        }

        public static System.Collections.Generic.List<int> GetSupportedRefreshRates()
        {
            var rates = new System.Collections.Generic.List<int>();
            string? devName = GetPrimaryDeviceName();
            if (devName is null) return rates;
            DEVMODE dm = new();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            int modeNum = 0;
            while (EnumDisplaySettings(devName, modeNum, ref dm))
            {
                if (dm.dmDisplayFrequency > 0 && !rates.Contains(dm.dmDisplayFrequency))
                {
                    rates.Add(dm.dmDisplayFrequency);
                }
                modeNum++;
            }
            rates.Sort();
            return rates;
        }

        public static int GetCurrentRefreshRate()
        {
            string? devName = GetPrimaryDeviceName();
            if (devName is null) return 0;
            DEVMODE dm = new();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (EnumDisplaySettings(devName, -1, ref dm))
            {
                return dm.dmDisplayFrequency;
            }
            return 0;
        }

        public static bool SetRefreshRate(int hz)
        {
            try
            {
                string? devName = GetPrimaryDeviceName();
                if (devName is null) return false;
                DEVMODE currentDm = new();
                currentDm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (!EnumDisplaySettings(devName, -1, ref currentDm))
                {
                    AppLogger.Log($"DisplayManager: Failed to get current display settings for {devName ?? "primary"}");
                    return false;
                }

                if (currentDm.dmDisplayFrequency == hz)
                {
                    AppLogger.Log($"DisplayManager: {hz}Hz is already active on {devName ?? "primary"}.");
                    return true;
                }

                DEVMODE targetDm = new();
                targetDm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                int modeNum = 0;
                bool found = false;
                while (EnumDisplaySettings(devName, modeNum, ref targetDm))
                {
                    if (targetDm.dmPelsWidth == currentDm.dmPelsWidth &&
                        targetDm.dmPelsHeight == currentDm.dmPelsHeight &&
                        targetDm.dmDisplayFrequency == hz)
                    {
                        found = true;
                        break;
                    }
                    modeNum++;
                }

                if (!found)
                {
                    targetDm = currentDm;
                    targetDm.dmDisplayFrequency = hz;
                    targetDm.dmFields = DM_DISPLAYFREQUENCY | 0x80000 | 0x100000;
                }

                int result = ChangeDisplaySettingsEx(devName, ref targetDm, IntPtr.Zero, 0, IntPtr.Zero);

                AppLogger.Log($"DisplayManager: Set refresh rate on {devName} to {hz}Hz, result={result}");
                return result == 0;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"DisplayManager: Failed to set refresh rate to {hz}Hz: {ex.Message}");
            }
            return false;
        }

        public static bool SetBlueLightShield(int mode)
        {
            var ramp = new GammaRamp
            {
                Red = new ushort[256],
                Green = new ushort[256],
                Blue = new ushort[256]
            };

            // Mode 0: Off
            // Mode 1: Low Reduction (18% reduction -> 0.82 blue scale)
            // Mode 2: High Reduction (36% reduction -> 0.64 blue scale)
            double blueScale = mode switch
            {
                1 => 0.82,
                2 => 0.64,
                _ => 1.0
            };
            double greenScale = mode switch
            {
                1 => 0.96,
                2 => 0.92,
                _ => 1.0
            };

            for (int i = 0; i < 256; i++)
            {
                ushort baseVal = (ushort)(i * 257);
                ramp.Red[i] = baseVal;
                ramp.Green[i] = (ushort)Math.Clamp(baseVal * greenScale, 0, 65535);
                ramp.Blue[i] = (ushort)Math.Clamp(baseVal * blueScale, 0, 65535);
            }

            IntPtr hDC = GetDC(IntPtr.Zero);
            if (hDC == IntPtr.Zero) return false;

            bool result = SetDeviceGammaRamp(hDC, ref ramp);
            ReleaseDC(IntPtr.Zero, hDC);
            string modeName = mode switch
            {
                1 => "Low (18% Reduction)",
                2 => "High (36% Reduction)",
                _ => "Off"
            };
            AppLogger.Log($"DisplayManager: BlueLight Shield set to {modeName}");
            return result;
        }

        public static bool SetBlueLightShield(bool enable) => SetBlueLightShield(enable ? 1 : 0);

        public class MonitorRegistryEntry
        {
            public string RegistryPath { get; set; } = "";
            public string Name { get; set; } = "";
            public byte[] OriginalEdid { get; set; } = Array.Empty<byte>();
        }
        public readonly record struct AttachedMonitorInfo(
            string DeviceName,
            string FriendlyName,
            bool IsPrimary,
            int CurrentRefreshRateHz,
            System.Collections.Generic.IReadOnlyList<int> SupportedRefreshRatesHz)
        {
            public override string ToString() => FriendlyName;
        }

        /// <summary>
        /// Enumerates all attached desktop monitors with their EDID-derived friendly names,
        /// current refresh rate, and supported refresh rates at the active resolution.
        /// </summary>
        public static System.Collections.Generic.List<AttachedMonitorInfo> GetAttachedMonitors()
        {
            var result = new System.Collections.Generic.List<AttachedMonitorInfo>();
            var dispDev = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint devIdx = 0; EnumDisplayDevices(null, devIdx, ref dispDev, 0); devIdx++)
            {
                // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x01
                if ((dispDev.StateFlags & 1) == 0) continue;
                bool isPrimary = (dispDev.StateFlags & 4) != 0;
                string deviceName = dispDev.DeviceName;
                string friendly = ResolveMonitorFriendlyName(deviceName, isPrimary);
                int currentHz = GetCurrentRefreshRateForDevice(deviceName);
                var rates = GetSupportedRefreshRatesForDevice(deviceName);
                if (currentHz > 0 && !rates.Contains(currentHz))
                {
                    rates.Add(currentHz);
                    rates.Sort();
                }
                result.Add(new AttachedMonitorInfo(deviceName, friendly, isPrimary, currentHz, rates));
            }
            return result;
        }

        private static string ResolveMonitorFriendlyName(string displayDeviceName, bool isPrimary)
        {
            try
            {
                var monDev = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (EnumDisplayDevices(displayDeviceName, 0, ref monDev, 0))
                {
                    // Try parsing EDID descriptor from HKLM\SYSTEM\CurrentControlSet\Enum\DISPLAY\<Model>\...
                    string? edidName = TryReadEdidMonitorNameFromDeviceId(monDev.DeviceID);
                    if (!string.IsNullOrWhiteSpace(edidName))
                        return isPrimary ? $"{edidName} (Internal/Primary)" : edidName;
                    if (!string.IsNullOrWhiteSpace(monDev.DeviceString)
                        && !monDev.DeviceString.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
                        return monDev.DeviceString.Trim();
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return isPrimary ? $"{displayDeviceName} (Primary)" : displayDeviceName;
        }

        private static string? TryReadEdidMonitorNameFromDeviceId(string? deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return null;
            // Format typically: MONITOR\BOE0A56\{...}
            string[] parts = deviceId.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return null;
            string modelKey = parts[1];
            try
            {
                using var dispKey = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{modelKey}");
                if (dispKey == null) return modelKey;
                foreach (string sub in dispKey.GetSubKeyNames())
                {
                    using var paramKey = dispKey.OpenSubKey($@"{sub}\Device Parameters");
                    if (paramKey?.GetValue("EDID") is byte[] edid && edid.Length >= 128)
                    {
                        string? parsed = ParseEdidDescriptorName(edid);
                        if (!string.IsNullOrWhiteSpace(parsed)) return parsed;
                    }
                }
                return modelKey;
            }
            catch { return modelKey; }
        }

        internal static string? ParseEdidDescriptorName(ReadOnlySpan<byte> edid)
        {
            if (edid.Length < 128) return null;
            // Four 18-byte descriptor blocks start at offset 54; tag 0xFC is Monitor Name.
            for (int offset = 54; offset <= 108; offset += 18)
            {
                if (edid[offset] == 0 && edid[offset + 1] == 0 && edid[offset + 2] == 0 && edid[offset + 3] == 0xFC)
                {
                    var chars = new char[13];
                    int len = 0;
                    for (int i = 0; i < 13; i++)
                    {
                        byte b = edid[offset + 5 + i];
                        if (b == 0x0A || b == 0x00) break;
                        if (b is >= 0x20 and <= 0x7E) chars[len++] = (char)b;
                    }
                    string name = new string(chars, 0, len).Trim();
                    if (!string.IsNullOrWhiteSpace(name)) return name;
                }
            }
            return null;
        }

        public static int GetCurrentRefreshRateForDevice(string deviceName)
        {
            if (string.IsNullOrWhiteSpace(deviceName)) return 0;
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            return EnumDisplaySettings(deviceName, -1, ref dm) ? dm.dmDisplayFrequency : 0;
        }

        public static System.Collections.Generic.List<int> GetSupportedRefreshRatesForDevice(string deviceName)
        {
            var rates = new System.Collections.Generic.List<int>();
            if (string.IsNullOrWhiteSpace(deviceName)) return rates;
            var current = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            bool hasCurrent = EnumDisplaySettings(deviceName, -1, ref current);
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            for (int modeNum = 0; EnumDisplaySettings(deviceName, modeNum, ref dm); modeNum++)
            {
                if (hasCurrent && (dm.dmPelsWidth != current.dmPelsWidth || dm.dmPelsHeight != current.dmPelsHeight))
                    continue;
                if (dm.dmDisplayFrequency > 0 && !rates.Contains(dm.dmDisplayFrequency))
                    rates.Add(dm.dmDisplayFrequency);
            }
            rates.Sort();
            return rates;
        }

        public static bool SetRefreshRateForDevice(string deviceName, int hz)
        {
            if (string.IsNullOrWhiteSpace(deviceName) || hz <= 0) return false;
            try
            {
                var currentDm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettings(deviceName, -1, ref currentDm)) return false;
                if (currentDm.dmDisplayFrequency == hz) return true;

                var targetDm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                bool found = false;
                for (int modeNum = 0; EnumDisplaySettings(deviceName, modeNum, ref targetDm); modeNum++)
                {
                    if (targetDm.dmPelsWidth == currentDm.dmPelsWidth
                        && targetDm.dmPelsHeight == currentDm.dmPelsHeight
                        && targetDm.dmDisplayFrequency == hz)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    targetDm = currentDm;
                    targetDm.dmDisplayFrequency = hz;
                    targetDm.dmFields = DM_DISPLAYFREQUENCY;
                }
                int rc = ChangeDisplaySettingsEx(deviceName, ref targetDm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
                return rc == 0;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"DisplayManager.SetRefreshRateForDevice({deviceName}, {hz}): {ex.Message}");
                return false;
            }
        }
    }
}
