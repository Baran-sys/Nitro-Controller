using System;
using System.Threading.Tasks;
using NitroController.Core.Configuration;
using NitroController.Frontend.Services;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    private int _usbChargingCutoffPercent;
    private bool _usbChargingBusy;
    private bool _isUsbChargingSupported = true;
    private volatile bool _usbChargingHasWorked;
    private string _usbChargingStatus = string.Empty;
    public string UsbChargingStatus => LocalizationService.Translate(_usbChargingStatus);
    public bool IsUsbChargingSupported => _isUsbChargingSupported;
    public bool CanChangeUsbCharging => !_usbChargingBusy && _isUsbChargingSupported;
    public int UsbChargingCutoffPercent => _usbChargingCutoffPercent;

    public async Task SetUsbChargingAsync(int percent)
    {
        if (percent is not (0 or 10 or 20 or 30) || _usbChargingBusy || percent == _usbChargingCutoffPercent) return;
        _usbChargingBusy = true;
        OnPropertyChanged(nameof(CanChangeUsbCharging));
        try
        {
            await Task.Run(() => ApplyUsbChargingCutoff(percent));
            ConfigurationService.Instance.Update(cfg => cfg.Battery.UsbPowerOffChargingCutoffPercent = percent);
            _usbChargingCutoffPercent = percent;
            DiagnosticMessage = "USB power-off charging applied and read back successfully.";
        }
        catch (Exception ex)
        {
            SetUsbChargingStatus("USB charging: N/A.");
            DiagnosticMessage = "USB power-off charging: N/A. " + ex.Message;
        }
        finally
        {
            _usbChargingBusy = false;
            OnPropertyChanged(nameof(UsbChargingCutoffPercent));
            OnPropertyChanged(nameof(CanChangeUsbCharging));
        }
    }

    private void ApplyUsbChargingCutoff(int percent)
    {
        try
        {
            _hw.SetUsbChargingLevel(percent);
            if (_hw.GetUsbChargingLevel() != percent)
                throw new InvalidOperationException("USB power-off charging readback failed.");
            _usbChargingHasWorked = true;
            SetUsbChargingSupported(true);
            SetUsbChargingStatus(string.Empty);
        }
        catch
        {
            // One refused write on a laptop that has the feature must not lock the setting until the next start.
            SetUsbChargingSupported(_usbChargingHasWorked);
            SetUsbChargingStatus("USB charging: N/A.");
            throw;
        }
    }

    private void SetUsbChargingSupported(bool supported)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => SetUsbChargingSupported(supported));
            return;
        }
        if (_isUsbChargingSupported == supported) return;
        _isUsbChargingSupported = supported;
        OnPropertyChanged(nameof(IsUsbChargingSupported));
        OnPropertyChanged(nameof(CanChangeUsbCharging));
    }

    private void SetUsbChargingStatus(string status)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => SetUsbChargingStatus(status));
            return;
        }
        _usbChargingStatus = status;
        OnPropertyChanged(nameof(UsbChargingStatus));
    }
}
