using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Core.Configuration;
using NitroController.Core.Hardware;
using NitroController.Frontend.Services;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels;

/// <summary>
/// CoolBoost only changes what the firmware does in Auto, so it is on only while the active mode uses Auto fans.
/// It is never needed for safety: it can only make the fans faster, and the firmware keeps it by itself. At exit it
/// goes back to the choice, because Auto is what runs then. After a crash in Max or Custom it stays off until the
/// app runs again.
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty] private bool _isCoolBoostOn;
    [ObservableProperty] private bool _canUseCoolBoost;
    [ObservableProperty] private string? _coolBoostBlockedReason;
    private readonly LatestRequest _coolBoostRequests = new();
    private bool _updatingCoolBoost;
    // Off only because of Max, Custom or a calibration, although the user wants it on.
    private bool _coolBoostHeldOff;

    /// <summary>In English; the tooltip translates it. Null stands for the usual "not supported".</summary>
    internal static string? CoolBoostReason(CoolBoostSupport support) => support switch
    {
        CoolBoostSupport.Unconfirmed => "Acer lists CoolBoost for this model, but nobody has confirmed it with this app yet.",
        CoolBoostSupport.Unknown => "The laptop did not answer. Open this window again to retry.",
        _ => null
    };

    internal async Task RefreshCoolBoostAsync()
    {
        int version = _coolBoostRequests.Version;
        bool changing = _coolBoostRequests.IsBusy;
        var state = await Task.Run(() =>
        {
            try { return _hw.ReadCoolBoost(); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); return new CoolBoostState(CoolBoostSupport.Unknown); }
        });
        // A choice made meanwhile is newer than what was just read and reports its own result.
        if (_disposed || changing || version != _coolBoostRequests.Version) return;
        ShowCoolBoost(state);
    }

    private void ShowCoolBoost(CoolBoostState state)
    {
        bool supported = state.Support == CoolBoostSupport.Supported;
        _updatingCoolBoost = true;
        try
        {
            CanUseCoolBoost = supported;
            // The choice, not the firmware's state, which is off while Max or Custom is in use.
            IsCoolBoostOn = supported && (ConfigurationService.Instance.GetCurrent().Fans.CoolBoost ?? state.Enabled);
            CoolBoostBlockedReason = CoolBoostReason(state.Support);
        }
        finally { _updatingCoolBoost = false; }
    }

    partial void OnIsCoolBoostOnChanged(bool value)
    {
        if (_updatingCoolBoost || _disposed || !CanUseCoolBoost) return;
        _ = SetCoolBoostAsync(value);
    }

    private async Task SetCoolBoostAsync(bool value)
    {
        var (isNewest, failed) = await _coolBoostRequests.RunAsync(() => ApplyCoolBoostChoice(value)).ConfigureAwait(false);
        if (!isNewest || failed is not CoolBoostState state || _disposed) return;
        _ = _dispatcher.BeginInvoke(() =>
        {
            ShowCoolBoost(state);
            DiagnosticMessage = "Could not change CoolBoost.";
        });
    }

    /// <summary>Saves and applies the choice. Returns the state to show if that failed, and then keeps the old choice.</summary>
    internal CoolBoostState? ApplyCoolBoostChoice(bool enabled)
    {
        var config = ConfigurationService.Instance;
        bool? previous = config.GetCurrent().Fans.CoolBoost;
        try
        {
            config.Update(cfg => cfg.Fans.CoolBoost = enabled);
            if (SyncCoolBoost()) return null;
            config.Update(cfg => cfg.Fans.CoolBoost = previous);
            return _hw.ReadCoolBoost();
        }
        catch (Exception ex)
        {
            AppLogger.Error($"[CoolBoost] Change failed: {ex.Message}");
            return new CoolBoostState(CoolBoostSupport.Unknown);
        }
    }

    /// <summary>
    /// Brings the firmware in line with the saved choice. Does nothing until the user has made one.
    /// Returns false only if the firmware was asked and does not hold the wanted state.
    /// </summary>
    private bool SyncCoolBoost()
    {
        if (_fanControlGate == null || ConfigurationService.Instance.GetCurrent().Fans.CoolBoost is not bool wanted)
            return true;

        try
        {
            lock (_fanControlGate)
            {
                // Resume and the end of a calibration come back here.
                if (_disposed || FanWritesBlocked) return true;
                byte mode = _runningFanProfileMode;
                if (mode == 0xFF && !_hw.TryGetPowerMode(out mode)) return true;

                bool target = wanted && !_calibratingFans && FanCurveStorage.Load(mode).ControlMode == FanControlMode.Auto;
                CoolBoostState state = _hw.SetCoolBoost(target);
                _coolBoostHeldOff = wanted && !target;
                if (state == new CoolBoostState(CoolBoostSupport.Supported, target)) return true;
                AppLogger.Log($"[CoolBoost] Could not switch {(target ? "on" : "off")}: {state.Support}, enabled={state.Enabled}.");
            }
        }
        catch (Exception ex) { AppLogger.Error($"[CoolBoost] {ex.Message}"); }
        return false;
    }

    /// <summary>For exit, after the fans are back in Auto: gives the firmware the choice it was denied in Max and Custom.</summary>
    private void RestoreCoolBoostForExitLocked()
    {
        if (!_coolBoostHeldOff) return;
        _coolBoostHeldOff = false;
        try { _hw.SetCoolBoost(true); }
        catch (Exception ex) { AppLogger.Error($"[CoolBoost] {ex.Message}"); }
    }
}
