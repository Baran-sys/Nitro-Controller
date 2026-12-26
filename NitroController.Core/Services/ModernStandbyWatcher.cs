using System;
using System.Runtime.InteropServices;

namespace NitroController.Core.Services;

/// <summary>
/// Registers Windows Modern Standby (S0ix) and S3 suspend/resume notifications via
/// PowerRegisterSuspendResumeNotification so EC fan fail-safe restoration runs reliably
/// even when SystemEvents.PowerModeChanged does not fire on Connected Standby laptops.
/// </summary>
public sealed class ModernStandbyWatcher : IDisposable
{
    private const uint DEVICE_NOTIFY_CALLBACK = 2;
    private const uint PBT_APMSUSPEND = 0x0004;
    private const uint PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const uint PBT_APMRESUMESUSPEND = 0x0007;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint DeviceNotifyCallbackRoutine(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerRegisterSuspendResumeNotification(
        uint flags,
        ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient,
        out IntPtr registrationHandle);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registrationHandle);

    private readonly Action _onSuspend;
    private readonly Action _onResume;
    private readonly DeviceNotifyCallbackRoutine _callbackDelegate; // rooted for lifetime of registration
    private IntPtr _handle;
    private bool _disposed;

    public bool IsRegistered => _handle != IntPtr.Zero;

    public ModernStandbyWatcher(Action onSuspend, Action onResume)
    {
        _onSuspend = onSuspend ?? throw new ArgumentNullException(nameof(onSuspend));
        _onResume = onResume ?? throw new ArgumentNullException(nameof(onResume));
        _callbackDelegate = OnPowerNotify;

        try
        {
            var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
            {
                Callback = Marshal.GetFunctionPointerForDelegate(_callbackDelegate),
                Context = IntPtr.Zero
            };
            uint status = PowerRegisterSuspendResumeNotification(DEVICE_NOTIFY_CALLBACK, ref parameters, out _handle);
            if (status != 0)
            {
                _handle = IntPtr.Zero;
                AppLogger.Log($"[ModernStandby] PowerRegisterSuspendResumeNotification returned 0x{status:X}.");
            }
        }
        catch (Exception ex)
        {
            _handle = IntPtr.Zero;
            AppLogger.Log($"[ModernStandby] Registration failed: {ex.Message}");
        }
    }

    private uint OnPowerNotify(IntPtr context, uint type, IntPtr setting)
    {
        if (_disposed) return 0;
        try
        {
            if (type == PBT_APMSUSPEND)
                _onSuspend();
            else if (type is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND)
                _onResume();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[ModernStandby] Callback error (type=0x{type:X}): {ex.Message}");
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            try { PowerUnregisterSuspendResumeNotification(_handle); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _handle = IntPtr.Zero;
        }
    }
}
