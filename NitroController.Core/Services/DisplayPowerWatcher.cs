using System;
using System.Runtime.InteropServices;

namespace NitroController.Core.Services;

/// <summary>
/// Listens to Windows console display power state changes (GUID_CONSOLE_DISPLAY_STATE)
/// via PowerSettingRegisterNotification without requiring a window handle or polling.
/// Fires only on transitions between Display Off (0) and Display On (1).
/// </summary>
public sealed class DisplayPowerWatcher : IDisposable
{
    private const uint DEVICE_NOTIFY_CALLBACK = 2;
    private const uint PBT_POWERSETTINGCHANGE = 0x8013;
    private const uint DisplayOff = 0;
    private const uint DisplayOn = 1;

    private static readonly Guid GuidConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint DeviceNotifyCallbackRoutine(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public uint Data;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSettingRegisterNotification(
        ref Guid settingGuid,
        uint flags,
        ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient,
        out IntPtr registrationHandle);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSettingUnregisterNotification(IntPtr registrationHandle);

    private readonly Action<bool> _onDisplayOffChanged;
    private readonly DeviceNotifyCallbackRoutine _callbackDelegate; // rooted for lifetime of registration
    private IntPtr _handle;
    private bool _isDisplayOff;
    private bool _disposed;

    public bool IsRegistered => _handle != IntPtr.Zero;

    public DisplayPowerWatcher(Action<bool> onDisplayOffChanged)
    {
        _onDisplayOffChanged = onDisplayOffChanged ?? throw new ArgumentNullException(nameof(onDisplayOffChanged));
        _callbackDelegate = OnPowerNotify;

        try
        {
            var guid = GuidConsoleDisplayState;
            var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
            {
                Callback = Marshal.GetFunctionPointerForDelegate(_callbackDelegate),
                Context = IntPtr.Zero
            };
            uint status = PowerSettingRegisterNotification(ref guid, DEVICE_NOTIFY_CALLBACK, ref parameters, out _handle);
            if (status != 0)
            {
                _handle = IntPtr.Zero;
                AppLogger.Log($"[DisplayPower] PowerSettingRegisterNotification returned 0x{status:X}.");
            }
        }
        catch (Exception ex)
        {
            _handle = IntPtr.Zero;
            AppLogger.Log($"[DisplayPower] Registration failed: {ex.Message}");
        }
    }

    private uint OnPowerNotify(IntPtr context, uint type, IntPtr setting)
    {
        if (_disposed || type != PBT_POWERSETTINGCHANGE || setting == IntPtr.Zero)
            return 0;

        try
        {
            var pbs = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(setting);
            if (pbs.PowerSetting != GuidConsoleDisplayState || pbs.DataLength < sizeof(uint))
                return 0;

            if (pbs.Data == DisplayOff && !_isDisplayOff)
            {
                _isDisplayOff = true;
                _onDisplayOffChanged(true);
            }
            else if (pbs.Data == DisplayOn && _isDisplayOff)
            {
                _isDisplayOff = false;
                _onDisplayOffChanged(false);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[DisplayPower] Callback error: {ex.Message}");
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            try { PowerSettingUnregisterNotification(_handle); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _handle = IntPtr.Zero;
        }
    }
}
