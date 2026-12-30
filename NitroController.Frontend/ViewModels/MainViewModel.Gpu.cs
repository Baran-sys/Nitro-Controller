using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Core.Driver;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Gpu;
using NitroController.Helpers;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        private int _gpuProcessRefreshInProgress;
        private int _gpuSwitchInProgress;
        private int _gpuDisplayRevision;
        private DdsStatus? _lastDdsStatus;
        private long _nextPassiveGpuDiscoveryTick;

        // GPU Power Target & Driver Hardware Controls
        [ObservableProperty] private int _gpuPowerTargetWatts = 130;
        [ObservableProperty] private int _gpuPowerTargetMin = GpuPowerLimitConfiguration.MinimumPowerLimitWatts;
        [ObservableProperty] private int _gpuPowerTargetMax = GpuPowerLimitConfiguration.MaximumPowerLimitWatts;
        [ObservableProperty] private int? _gpuBasePowerWatts = GpuPowerBaseline.ReadWatts();

        [ObservableProperty] private int _customQuietGpuWatts = 85;
        [ObservableProperty] private int _customEcoGpuWatts = 85;
        [ObservableProperty] private int _customBalancedGpuWatts = 115;
        [ObservableProperty] private int _customPerfGpuWatts = 125;
        [ObservableProperty] private int _customTurboGpuWatts = 130;
        [ObservableProperty] private string _gpuStateDescription = "N/A";
        [ObservableProperty] private string _activeGpuPowerCeiling = "N/A";
        private bool _gpuHardwareInitialized;

        public void EnsureGpuHardwareInitialized()
        {
            if (_gpuHardwareInitialized)
                return;

            _gpuHardwareInitialized = true;
            _ = Task.Run(InitializeGpuHardwareBackground);
        }

        private void InitializeGpuHardwareBackground()
        {
            try
            {
                int? baseline = GpuPowerBaseline.ReadWatts();
                if (!baseline.HasValue && DeviceHelper.GetDisplayDevicePowerState("VEN_10DE") == 1)
                {
                    try
                    {
                        int? detected = NitroController.Gpu.NvmlHelper.GetGpuDefaultPowerLimitWatts();
                        if (detected.HasValue)
                            baseline = GpuPowerBaseline.SaveOnce(detected.Value);
                    }
                    finally
                    {
                        NitroController.Gpu.NvmlHelper.Shutdown();
                    }
                }

                if (_disposed)
                    return;

                _dispatcher.BeginInvoke(() =>
                {
                    if (_disposed)
                        return;

                    GpuBasePowerWatts = baseline;
                    ActiveGpuPowerCeiling = "N/A";
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[MainViewModel] Lazy GPU initialization error: {ex.Message}");
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsGpuOptimusActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuAutoActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuNvidiaOnlyActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuEnduranceActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuStandardActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuUltimateActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuAdvancedOptimusActive))]
        private int _activeGpuMuxMode = -1; // 0 = Optimus (iGPU), 1 = Automatic (Auto DDS), 2 = NVIDIA GPU Only (dGPU)
        [ObservableProperty] private string _gpuMuxModeName = "N/A";
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsGpuEnduranceActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuStandardActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuUltimateActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuOptimusActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuAutoActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuNvidiaOnlyActive))]
        [NotifyPropertyChangedFor(nameof(IsGpuAdvancedOptimusActive))]
        private bool _isBiosDiscreteGpuActive;

        [ObservableProperty]
        private bool _isFirmwareGpuMuxSupported;

        private bool _isDdsConfirmedUnsupported;
        private Task? _startupGpuModeSearch;
        internal void SetDdsConfirmedUnsupported(bool unsupported)
        {
            if (_isDdsConfirmedUnsupported == unsupported) return;
            _isDdsConfirmedUnsupported = unsupported;
            NotifyGpuAvailabilityChanged();
        }

        // On laptops without DDS the driver never reports a mode, so ActiveGpuMuxMode stays -1 and
        // "Auto" (both GPUs on, integrated GPU driving the display) is recognized from Windows instead.
        private bool _isHybridWithoutDds;
        private bool _integratedGpuDroveDisplay;
        internal Func<bool>? IntegratedGpuDisplayProvider { get; set; }

        // The driver's answer from an earlier start, and what it belongs to. Null when there is none.
        private bool? _rememberedDdsSupport;
        private string? _ddsHardwareKey;
        private bool _isNvidiaGpuMissing;

        /// <summary>Unknown until something certain says yes or no; a failed or skipped driver read says neither.</summary>
        internal GpuFeatureSupport DdsSupportState =>
            _isDdsConfirmedUnsupported ? GpuFeatureSupport.Unsupported
            : ActiveGpuMuxMode >= 0 ? GpuFeatureSupport.Supported
            : DdsSupport.Evaluate(_lastDdsStatus, _rememberedDdsSupport, CurrentSystemModel);

        private bool HasNoDds => DdsSupport.Evaluate(_lastDdsStatus, _rememberedDdsSupport, CurrentSystemModel) == GpuFeatureSupport.Unsupported;

        private void MarkNvidiaGpuFound()
        {
            if (!_isNvidiaGpuMissing) return;
            _isNvidiaGpuMissing = false;
            // Without a driver answer, "no Advanced Optimus" came only from the missing GPU.
            if (_lastDdsStatus is null) _isDdsConfirmedUnsupported = false;
        }

        internal void RecallDdsSupport(string? hardwareKey)
        {
            _ddsHardwareKey = hardwareKey;
            var session = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().Session;
            _rememberedDdsSupport = hardwareKey is not null && session.AdvancedOptimusCheckedOn == hardwareKey
                ? session.AdvancedOptimusSupported : null;
        }

        private void RememberDdsSupport(bool supported)
        {
            if (_ddsHardwareKey is not { } key || _rememberedDdsSupport == supported) return;
            _rememberedDdsSupport = supported;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.Session.AdvancedOptimusSupported = supported;
                    cfg.Session.AdvancedOptimusCheckedOn = key;
                });
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        /// <summary>Asks the firmware, not the NVIDIA GPU. False also when the read failed, so it only ever adds support.</summary>
        private bool ReadFirmwareGpuMuxSupport()
        {
            if (IsFirmwareGpuMuxSupported) return true;
            try { return _hw.GetGpuMuxMode() is 0 or 1 or 2; }
            catch (Exception ignored) { AppLogger.Ignored(ignored); return false; }
        }

        // One refused read at startup must not take dGPU Only away until the next start.
        internal async Task ConfirmFirmwareGpuMuxAsync(TimeSpan interval, int maxChecks)
        {
            for (int check = 0; check < maxChecks && !_disposed && !IsFirmwareGpuMuxSupported; check++)
            {
                await Task.Delay(interval).ConfigureAwait(false);
                if (await Task.Run(ReadFirmwareGpuMuxSupport).ConfigureAwait(false) && !_disposed)
                    await _dispatcher.InvokeAsync(() => IsFirmwareGpuMuxSupported = true);
            }
        }

        /// <summary>Passive user32 query; does not touch the NVIDIA driver.</summary>
        private bool IsIntegratedGpuDrivingDisplay() => IntegratedGpuDisplayProvider?.Invoke()
            ?? (DeviceHelper.HasActiveDisplayOnVendor("VEN_8086") || DeviceHelper.HasActiveDisplayOnVendor("VEN_1002"));

        private void UpdateHybridWithoutDds(bool biosDiscrete, bool? nvidiaDisabled, bool integratedGpuDrivesDisplay)
        {
            _integratedGpuDroveDisplay |= integratedGpuDrivesDisplay;
            _isHybridWithoutDds = HybridGpuMode.IsConfirmed(HasNoDds, biosDiscrete, nvidiaDisabled, _integratedGpuDroveDisplay);
            if (IsHybridWithoutDdsActive)
                GpuMuxModeName = GetGpuModeName(1);
        }

        private bool IsHybridWithoutDdsActive => _isHybridWithoutDds && IsGpuModeUnknown;

        // Every tile stays visible. One that this laptop cannot use, or cannot use right now, is dimmed and says why.
        public bool CanUseHybridGpu => HybridGpuBlockedReason is null;
        public bool CanUseAdvancedOptimus => AdvancedOptimusBlockedReason is null;
        public bool CanUseIgpuOnly => IgpuOnlyBlockedReason is null;

        public string? HybridGpuBlockedReason =>
            IsBiosDiscreteGpuActive ? "Not available in dGPU Only mode. Switch to Auto first; the laptop will restart."
            : DdsSupportState switch
            {
                GpuFeatureSupport.Supported => null,
                GpuFeatureSupport.Unsupported => "This laptop does not have NVIDIA Advanced Optimus. Use Auto, iGPU Only, or dGPU Only.",
                _ => "The NVIDIA driver has not confirmed Advanced Optimus on this laptop yet. The app checks again when the NVIDIA GPU is in use."
            };

        public string? AdvancedOptimusBlockedReason => HybridGpuBlockedReason ?? (IsGpuIgpuOnlyActive ? NvidiaGpuOffReason : null);

        public string? IgpuOnlyBlockedReason =>
            IsBiosDiscreteGpuActive ? "Not available in dGPU Only mode. Switch to Auto first; the laptop will restart."
            : IsGpuNvidiaOnlyActive ? "Not available while Advanced Optimus is active. Switch to Auto first."
            : _isNvidiaGpuMissing ? "Windows does not list an NVIDIA GPU on this laptop."
            : null;

        public string? DgpuOnlyBlockedReason =>
            IsBlockedNoMuxDevice || (!IsFirmwareGpuMuxSupported && !IsBiosDiscreteGpuActive)
                ? "This laptop's firmware does not offer a display switch (MUX) that the app can change."
            : IsGpuIgpuOnlyActive && !IsBiosDiscreteGpuActive ? NvidiaGpuOffReason
            : null;

        private const string NvidiaGpuOffReason = "Not available while the NVIDIA GPU is off. Switch to Auto first.";

        internal Func<string>? SystemModelProvider { get; set; }
        private string CurrentSystemModel => SystemModelProvider?.Invoke() ?? NitroController.Core.Hardware.AcerModel.ProductName;
        private bool IsBlockedNoMuxDevice => NitroController.Core.Hardware.AcerModel.IsKnownNoMuxModel(CurrentSystemModel);

        // Allow BIOS-only hardware MUX laptops (e.g. Nitro AN515-58 without NVIDIA DDS) when firmware MUX
        // readback succeeds, while strictly blocking known non-MUX models (e.g. Nitro V15 ANV15-41)
        // regardless of what WMI/DDS reports, preventing black-screen POST bricks. Switching needs the
        // readback too, so an active DDS mode alone does not make the tile usable.
        public bool IsDgpuOnlySupported => DgpuOnlyBlockedReason is null;

        // GPU selection flags (0=Optimus, 1=Automatic, 2=NVIDIA Only)
        public bool IsGpuEnduranceActive => !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && ActiveGpuMuxMode == 0;
        public bool IsGpuStandardActive => IsGpuAutoActive;
        public bool IsGpuUltimateActive => !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && ActiveGpuMuxMode == 2;
        public bool IsGpuOptimusActive => !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && ActiveGpuMuxMode == 0;
        public bool IsGpuAutoActive => !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && (ActiveGpuMuxMode == 1 || IsHybridWithoutDdsActive);
        public bool IsGpuNvidiaOnlyActive => !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && ActiveGpuMuxMode == 2;
        public bool IsGpuAdvancedOptimusActive => ActiveGpuMuxMode == 2 && !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive;
        [ObservableProperty]
        private bool _isGpuIgpuOnlyActive;

        partial void OnIsGpuIgpuOnlyActiveChanged(bool value)
        {
            // iGPU-only is a separate state from the Advanced Optimus mode
            // index, so all normal GPU tiles must be refreshed when it changes.
            NotifyGpuSelectionsChanged();
        }

        partial void OnActiveGpuMuxModeChanged(int value) => NotifyGpuAvailabilityChanged();
        partial void OnIsFirmwareGpuMuxSupportedChanged(bool value) => NotifyGpuAvailabilityChanged();

        private void NotifyGpuAvailabilityChanged()
        {
            OnPropertyChanged(nameof(HybridGpuBlockedReason));
            OnPropertyChanged(nameof(CanUseHybridGpu));
            OnPropertyChanged(nameof(AdvancedOptimusBlockedReason));
            OnPropertyChanged(nameof(CanUseAdvancedOptimus));
            OnPropertyChanged(nameof(IgpuOnlyBlockedReason));
            OnPropertyChanged(nameof(CanUseIgpuOnly));
            OnPropertyChanged(nameof(DgpuOnlyBlockedReason));
            OnPropertyChanged(nameof(IsDgpuOnlySupported));
        }

        partial void OnIsBiosDiscreteGpuActiveChanged(bool value)
        {
            NotifyGpuAvailabilityChanged();
            if (value)
                GpuMuxModeName = "dGPU Only";
        }

        /// <summary>
        /// Re-reads the actual Windows PnP state after a GPU transition.  The
        /// device enable/disable operation is asynchronous from Windows' point
        /// of view, so the command result alone is not reliable enough to drive
        /// the selected tile.
        /// </summary>
        private Task RefreshGpuDeviceModeStateAsync(int attempts = 1, bool duringSwitch = false, bool? expectedDisabled = null) =>
            RefreshGpuDeviceModeStateCoreAsync(attempts, duringSwitch, expectedDisabled, passive: false);

        private async Task RefreshGpuDeviceModeStateCoreAsync(int attempts, bool duringSwitch, bool? expectedDisabled, bool passive)
        {
            using var readLease = duringSwitch ? null : HardwareOperationGate.TryEnterTelemetry();
            if (!duringSwitch && readLease == null) return;
            int revision = System.Threading.Volatile.Read(ref _gpuDisplayRevision);
            for (int attempt = 0; attempt < Math.Max(1, attempts); attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(350);

                var state = await Task.Run(() =>
                {
                    bool biosDiscrete = false;
                    bool? nvidiaDisabled = null;
                    try { biosDiscrete = _hw.IsBiosDiscreteGpuActive; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    try { nvidiaDisabled = _hw.IsDiscreteGpuDisabled; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    DdsStatus? dds = null;
                    if (nvidiaDisabled != true && !biosDiscrete && (!passive || _hw.IsNvidiaGpuAwake()))
                        try { dds = _hw.GetDdsStatus(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    return (biosDiscrete, nvidiaDisabled, dds, integratedDisplay: IsIntegratedGpuDrivingDisplay());
                });

                if (_disposed)
                    return;

                await _dispatcher.InvokeAsync(() =>
                {
                    if (_disposed || revision != System.Threading.Volatile.Read(ref _gpuDisplayRevision)) return;
                    IsBiosDiscreteGpuActive = state.biosDiscrete;
                    // Do not clear a confirmed state when WMI is temporarily
                    // unavailable during a device restart.
                    if (state.nvidiaDisabled.HasValue)
                    {
                        IsGpuIgpuOnlyActive = state.nvidiaDisabled.Value && !state.biosDiscrete;
                        MarkNvidiaGpuFound();
                    }
                    if (IsBiosDiscreteGpuActive)
                        GpuMuxModeName = "dGPU Only";
                    else if (IsGpuIgpuOnlyActive)
                        GpuMuxModeName = "iGPU Only";
                    ApplyDdsStatus(state.dds);
                    UpdateHybridWithoutDds(state.biosDiscrete, state.nvidiaDisabled, state.integratedDisplay);
                    NotifyGpuSelectionsChanged();
                });

                if (!expectedDisabled.HasValue || state.nvidiaDisabled == expectedDisabled.Value)
                    break;
            }
        }

        // dGPU Battery Sentinel
        public ObservableCollection<NitroController.Gpu.GpuProcessInfo> ActiveGpuProcesses { get; } = new();

        private void NotifyGpuSelectionsChanged()
        {
            NotifyGpuAvailabilityChanged();
            OnPropertyChanged(nameof(IsGpuEnduranceActive));
            OnPropertyChanged(nameof(IsGpuStandardActive));
            OnPropertyChanged(nameof(IsGpuUltimateActive));
            OnPropertyChanged(nameof(IsGpuOptimusActive));
            OnPropertyChanged(nameof(IsGpuAutoActive));
            OnPropertyChanged(nameof(IsGpuNvidiaOnlyActive));
            OnPropertyChanged(nameof(IsGpuAdvancedOptimusActive));
            OnPropertyChanged(nameof(IsGpuIgpuOnlyActive));
        }

        private static bool IsDdsUnsupported(DdsStatus? status) =>
            status is { IsSupported: false };

        internal void RetryGpuDiscoveryIfUnknown()
        {
            // A "no" that is only remembered is still checked once, or a wrong one would dim the modes for good.
            bool onlyRemembered = _lastDdsStatus is null && _rememberedDdsSupport == false
                && !HybridGpuMode.IsKnownModelWithoutDds(CurrentSystemModel);
            if (_disposed || ActiveGpuMuxMode >= 0 ||
                IsBiosDiscreteGpuActive || IsGpuIgpuOnlyActive || (IsHybridWithoutDdsActive && !onlyRemembered) ||
                IsDdsUnsupported(_lastDdsStatus) ||
                System.Threading.Volatile.Read(ref _gpuSwitchInProgress) != 0)
                return;

            long now = Environment.TickCount64;
            if (now < _nextPassiveGpuDiscoveryTick) return;
            _nextPassiveGpuDiscoveryTick = now + 10_000;
            _ = RefreshGpuDeviceModeStateCoreAsync(attempts: 1, duringSwitch: false, expectedDisabled: null, passive: true);
        }

        private bool IsGpuModeUnknown => ActiveGpuMuxMode < 0 && !IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive;

        // At logon the NVIDIA driver can still be loading, so the first read may find no GPU mode.
        // The checks are passive and leave a sleeping GPU asleep.
        internal async Task SearchGpuModeAtStartupAsync(TimeSpan interval, int maxChecks)
        {
            using var timer = new System.Threading.PeriodicTimer(interval);
            for (int check = 0; check < maxChecks; check++)
            {
                await timer.WaitForNextTickAsync().ConfigureAwait(false);

                bool switching = System.Threading.Volatile.Read(ref _gpuSwitchInProgress) != 0;
                bool onlyFirmwareMux = _isDdsConfirmedUnsupported && IsFirmwareGpuMuxSupported && !_isNvidiaGpuMissing;
                if (_disposed || switching || onlyFirmwareMux || !IsGpuModeUnknown)
                    break;

                await RefreshGpuDeviceModeStateCoreAsync(attempts: 1, duringSwitch: false, expectedDisabled: null, passive: true).ConfigureAwait(false);
            }
        }

        // The visible dashboard already receives GPU telemetry. Retry only when that
        // snapshot suggests the dGPU is active, and still require a fresh passive power check before DDS.
        internal void RetryGpuDiscoveryFromTelemetry(NitroController.Core.Services.TelemetrySnapshot snapshot)
        {
            if (snapshot.IsValid && (snapshot.GpuTemp is > 0 || snapshot.GpuPowerWatts is > 0.5f))
                RetryGpuDiscoveryIfUnknown();
        }

        private void ApplyDdsStatus(DdsStatus? status)
        {
            if (status is not null)
            {
                _lastDdsStatus = status;
                _isDdsConfirmedUnsupported = !status.IsSupported;
                // With the BIOS MUX on the NVIDIA GPU there is no second GPU to switch to, and a failed request says
                // nothing either. Neither "no" holds for the next start.
                if (status.IsSupported || (!IsBiosDiscreteGpuActive && status.KmdResponse == 0))
                    RememberDdsSupport(status.IsSupported);
            }
            if (!IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive && status is { IsSupported: true, KmdResponse: 0 })
            {
                if (status.IsAutomatic) ActiveGpuMuxMode = 1;
                else if (status.ActiveMux != DdsActiveMux.Unknown)
                    ActiveGpuMuxMode = status.ActiveMux == DdsActiveMux.dGPU ? 2 : 0;
                GpuMuxModeName = GetGpuModeName(ActiveGpuMuxMode);
                NotifyGpuSelectionsChanged();
            }
            else if (!IsBiosDiscreteGpuActive && !IsGpuIgpuOnlyActive)
            {
                ActiveGpuMuxMode = -1;
                GpuMuxModeName = "N/A";
                NotifyGpuSelectionsChanged();
            }
        }

        private static string GetGpuModeName(int mode) => mode switch
        {
            2 => "NVIDIA GPU Only",
            1 => "Automatic",
            0 => "Optimus",
            _ => "N/A"
        };

        private static void SaveGpuModePreference(int mode)
        {
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg =>
                {
                    cfg.Session.GpuModePreference = Math.Clamp(mode, 0, 2);
                });
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        [RelayCommand]
        public async Task ApplyGpuClocksAsync()
        {
            var offsets = GpuOffsetsForMode(GpuModeIndex(ActivePowerMode));
            if (offsets is null) { DiagnosticMessage = "Set GPU offsets before applying."; return; }
            await ApplyTuningProfileAsync(ActivePowerMode, Pl1Watts, Pl2Watts,
                TauForMode(ActivePowerMode), offsets, persist: false);
        }

        [RelayCommand]
        public async Task SetGpuMuxModeAsync(object? muxParam)
        {
            if (muxParam is string text && string.Equals(text, "igpu", StringComparison.OrdinalIgnoreCase))
            {
                await ApplyIgpuOnlyAsync();
                return;
            }

            int muxVal = muxParam switch
            {
                int i => i,
                byte b => (int)b,
                string s when int.TryParse(s, out int parsed) => parsed,
                _ => -1
            };
            if (muxVal < 0 || muxVal > 2) return;

            if (IsBiosDiscreteGpuActive)
            {
                if (muxVal == 1)
                    await SetBiosGpuModeAsync(NitroController.Helpers.AcerWmi.GpuMux.Automatic, "Would you like to switch to Auto and restart now?", "Nitro-Controller • Auto", " • Auto");
                return;
            }

            if (muxVal == 1 && IsHybridWithoutDdsActive)
            {
                SaveGpuModePreference(muxVal);
                DiagnosticMessage = $"GPU mode already set to {GetGpuModeName(muxVal)}.";
                return;
            }

            await ApplyGpuMuxModeCoreAsync(muxVal, persistPreference: true);
        }

        private async Task ApplyGpuMuxModeCoreAsync(int muxVal, bool persistPreference)
        {
            if (System.Threading.Interlocked.CompareExchange(ref _gpuSwitchInProgress, 1, 0) != 0)
            {
                DiagnosticMessage = "GPU mode switch already in progress.";
                return;
            }
            bool leavingIgpuOnly = IsGpuIgpuOnlyActive;
            System.Threading.Interlocked.Increment(ref _gpuDisplayRevision);
            DiagnosticMessage = $"Switching GPU mode to {GetGpuModeName(muxVal)}...";
            IsBusy = true;
            try
            {
                using var hardwareLease = await HardwareOperationGate.EnterDisplaySwitchAsync();
                if (leavingIgpuOnly)
                {
                    bool enabled = await Task.Run(() => _hw.EnableDiscreteGpu());
                    if (!enabled) { DiagnosticMessage = "Could not enable the NVIDIA GPU."; return; }
                    await RefreshGpuDeviceModeStateAsync(attempts: 3, duringSwitch: true, expectedDisabled: false);
                    if (IsGpuIgpuOnlyActive) { DiagnosticMessage = "Windows still shows the NVIDIA GPU as disabled."; return; }
                }
                DdsStatus? current = null;
                for (int attempt = 0; attempt < (leavingIgpuOnly ? 8 : 1); attempt++)
                {
                    current = await Task.Run(() => _hw.IsDdsAvailable ? _hw.GetDdsStatus() : null);
                    if (current?.IsSupported == true) break;
                    if (leavingIgpuOnly && attempt < 7) await Task.Delay(250);
                }
                if (current?.IsSupported != true)
                {
                    if (leavingIgpuOnly)
                    {
                        // Only a real answer counts: a driver that is still starting gives none.
                        if (current is not null) ApplyDdsStatus(current);
                        DiagnosticMessage = "GPU mode set to Auto (Hybrid).";
                        return;
                    }
                    DiagnosticMessage = "NVIDIA Advanced Optimus is not available.";
                    return;
                }
                var targetDdsMode = (DdsDisplayMode)muxVal;
                if (current.Matches(targetDdsMode))
                {
                    // Auto may currently route through either GPU. Do not reset its MUX
                    // to the Optimus base or COMMIT an unchanged live driver preference.
                    ApplyDdsStatus(current);
                    if (persistPreference) SaveGpuModePreference(muxVal);
                    DiagnosticMessage = $"GPU mode already set to {GetGpuModeName(muxVal)}.";
                    return;
                }
                var prevRenderMode = System.Windows.Media.RenderOptions.ProcessRenderMode;
                try
                {
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    if (System.Windows.Application.Current != null)
                        await _dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    if (_hw is ProductionHardwareService) await Task.Run(NvmlHelper.Shutdown);
                    var (ok, msg) = await Task.Run(() => _hw.SetDdsMode(targetDdsMode));
                    if (!ok)
                    {
                        ApplyDdsStatus(await Task.Run(() => _hw.GetDdsStatus()));
                        DiagnosticMessage = $"Could not switch GPU mode: {msg}";
                        return;
                    }
                    DdsStatus? confirmed = null;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        confirmed = await Task.Run(() => _hw.GetDdsStatus());
                        if (confirmed?.Matches(targetDdsMode) == true) break;
                        if (attempt < 19) await Task.Delay(250);
                    }
                    ApplyDdsStatus(confirmed);
                    if (confirmed?.Matches(targetDdsMode) != true)
                    {
                        bool blocked = await Task.Run(() => _hw.HasDdsBlockers());
                        DiagnosticMessage = blocked
                            ? "GPU switch blocked by an app. Close it and try again."
                            : "GPU mode change was not confirmed.";
                        return;
                    }
                    // Adapter handles acquired before re-enable may still be invalid.
                    await Task.Run(_hw.RefreshGpuAdapter);
                    if (persistPreference)
                        SaveGpuModePreference(muxVal);
                    DiagnosticMessage = $"GPU mode set to {GetGpuModeName(muxVal)}.";
                    var display = await Task.Run(() => (_hw.GetSupportedRefreshRates(), _hw.GetDisplayRefreshRate()));
                    ApplyRefreshRateOptions(display.Item1, display.Item2);
                }
                finally { System.Windows.Media.RenderOptions.ProcessRenderMode = prevRenderMode; }
            }
            catch (Exception ex) { DiagnosticMessage = $"GPU mode error: {ex.Message}"; }
            finally
            {
                IsBusy = false;
                System.Threading.Volatile.Write(ref _gpuSwitchInProgress, 0);
            }
        }

        private async Task ApplyIgpuOnlyAsync()
        {
            if (IsBiosDiscreteGpuActive || IsGpuIgpuOnlyActive)
                return;
            if (NitroController.Helpers.DeviceHelper.HasActiveDisplayOnVendor("VEN_10DE"))
            {
                DiagnosticMessage = LocalizationService.Translate(
                    "Cannot switch to iGPU Only while an active display or external monitor is connected to the NVIDIA GPU. Disconnect the external monitor first.");
                return;
            }
            if (!await ConfirmGpuBatterySwitchIfNeededAsync())
                return;

            if (System.Threading.Interlocked.CompareExchange(ref _gpuSwitchInProgress, 1, 0) != 0) return;
            System.Threading.Interlocked.Increment(ref _gpuDisplayRevision);
            IsBusy = true;
            try
            {
                using var hardwareLease = await HardwareOperationGate.EnterDisplaySwitchAsync();
                bool ok = await Task.Run(() =>
                {
                    try { NitroController.Gpu.NvidiaGpuControl.Shared.KillGPUApps(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    // An open NVML session would go stale with the adapter.
                    NvmlHelper.Shutdown();
                    try { NitroController.Gpu.NvidiaGpuControl.StopNVService(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    bool disabled = NitroController.Helpers.DeviceHelper.SetDeviceState("VEN_10DE", false);
                    // The GPU stays in use, so it needs the services stopped above.
                    if (!disabled) NitroController.Gpu.NvidiaGpuControl.RestartNVService();
                    return disabled;
                });
                if (ok)
                {
                    // PnP state is authoritative. Give Windows a moment to
                    // publish the disable and then refresh the tile from it.
                    await RefreshGpuDeviceModeStateAsync(attempts: 3, duringSwitch: true, expectedDisabled: true);
                    if (!IsGpuIgpuOnlyActive)
                    {
                        DiagnosticMessage = "Windows did not confirm disabling the NVIDIA GPU.";
                        return;
                    }
                    DiagnosticMessage = "GPU mode set to iGPU Only.";
                }
                else
                {
                    DiagnosticMessage = "Could not disable the NVIDIA GPU.";
                }
            }
            catch (Exception ex) { DiagnosticMessage = $"GPU mode error: {ex.Message}"; }
            finally
            {
                IsBusy = false;
                System.Threading.Volatile.Write(ref _gpuSwitchInProgress, 0);
            }
        }

        /// <summary>
        /// Shows CustomModalDialog when user-facing processes still hold the dGPU.
        /// </summary>
        private async Task<bool> ConfirmGpuBatterySwitchIfNeededAsync()
        {
            try
            {
                var processes = await Task.Run(() => _hw.GetActiveGpuProcesses());
                if (processes.Count == 0)
                    return true;

                bool? result = false;
                void Show()
                {
                    bool previousAutoHideSuppression = App.SuppressAutoHide;
                    App.SuppressAutoHide = true;
                    try
                    {
                        var names = string.Join(", ", processes.Take(5).Select(p => p.ProcessName));
                        if (processes.Count > 5) names += $" and {processes.Count - 5} more";
                        var dialog = new Views.CustomModalDialog
                        {
                            Owner = System.Windows.Application.Current?.MainWindow,
                            Title = "Nitro-Controller • dGPU Processes Active",
                            HeaderSubtitle = " • Switch to iGPU Only",
                            Message = $"The following processes are currently using the dGPU:\n\n{names}\n\nSwitching to iGPU-only mode may interrupt or close GPU workloads. Do you still want to switch?",
                            ConfirmText = "Switch Anyway",
                            CancelText = "Cancel",
                            ShowCancelButton = true
                        };
                        result = dialog.ShowDialog();
                    }
                    finally
                    {
                        App.SuppressAutoHide = previousAutoHideSuppression;
                    }
                }

                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher == null) return false;
                if (dispatcher.CheckAccess()) Show(); else dispatcher.Invoke(Show);
                return result == true;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"iGPU-only safety confirmation failed: {ex.Message}");
                return false;
            }
        }

        [RelayCommand]
        public async Task RestartDiscreteGpuAsync()
        {
            if (System.Threading.Interlocked.CompareExchange(ref _gpuSwitchInProgress, 1, 0) != 0) return;
            System.Threading.Interlocked.Increment(ref _gpuDisplayRevision);
            IsBusy = true;
            DiagnosticMessage = "Power-cycling and restarting Discrete GPU (reboot-free)...";
            try
            {
                bool ok;
                string msg;
                using (await HardwareOperationGate.EnterDisplaySwitchAsync())
                {
                    if (_hw is ProductionHardwareService) await Task.Run(NvmlHelper.Shutdown);
                    (ok, msg) = await Task.Run(() => _hw.RestartDiscreteGpu());
                    await RefreshGpuDeviceModeStateAsync(attempts: 3, duringSwitch: true, expectedDisabled: false);
                }
                DiagnosticMessage = msg;
                var showModal = () =>
                {
                    var dialog = new Views.CustomModalDialog
                    {
                        Owner = System.Windows.Application.Current?.MainWindow,
                        Title = "Nitro-Controller • Discrete GPU Power Cycle",
                        HeaderSubtitle = " • Discrete GPU Power Cycle",
                        Message = msg,
                        ConfirmText = "OK",
                        ShowCancelButton = false
                    };
                    dialog.ShowDialog();
                };

                if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(showModal);
                }
                else
                {
                    showModal();
                }
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Could not restart the NVIDIA GPU: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
                System.Threading.Volatile.Write(ref _gpuSwitchInProgress, 0);
            }
        }

        internal bool CanStageBiosDiscreteGpu(out string reason)
        {
            if (_hw is null)
            {
                reason = "Hardware service is unavailable.";
                return false;
            }

            if (_hw.IsDiscreteGpuDisabled == true)
            {
                reason = "Cannot switch to dGPU Only while the NVIDIA GPU is disabled.";
                return false;
            }

            if (NitroController.Core.Hardware.AcerModel.IsKnownNoMuxModel(CurrentSystemModel))
            {
                reason = "dGPU Only mode is blocked because this laptop does not have a supported hardware display MUX.";
                return false;
            }

            if (_hw.GetGpuMuxMode() is not (0 or 1 or 2))
            {
                reason = "dGPU Only mode is blocked because firmware MUX readback is unavailable on this device.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        [RelayCommand]
        public async Task SetBiosDiscreteGpuAsync()
        {
            if (IsBiosDiscreteGpuActive)
                return;

            await SetBiosGpuModeAsync(
                NitroController.Helpers.AcerWmi.GpuMux.Discrete,
                "Would you like to switch to dGPU Only mode and restart now?",
                "Nitro-Controller • Hardware Discrete GPU",
                " • Hardware Display MUX");
        }

        private async Task SetBiosGpuModeAsync(int muxMode, string message, string title, string subtitle)
        {
            if (muxMode == NitroController.Helpers.AcerWmi.GpuMux.Discrete)
            {
                var (allowed, reason) = await Task.Run(() =>
                {
                    bool ok = CanStageBiosDiscreteGpu(out string msg);
                    return (ok, msg);
                });
                if (!allowed)
                {
                    AppLogger.Log($"[GPU MUX Safety] {reason}");
                    DiagnosticMessage = reason;
                    return;
                }
            }

            if (!ConfirmGpuRestart(message, title, subtitle))
                return;

            IsBusy = true;
            try
            {
                bool ok = await Task.Run(() => _hw.SetGpuMuxMode(muxMode));
                if (ok)
                {
                    IsBiosDiscreteGpuActive = muxMode == NitroController.Helpers.AcerWmi.GpuMux.Discrete;
                    NotifyGpuSelectionsChanged();
                    DiagnosticMessage = "Restarting to apply the GPU mode...";
                    RestartToApplyGpuMode();
                }
                else
                {
                    DiagnosticMessage = "Could not set the GPU mode.";
                }
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"GPU mode error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static bool ConfirmGpuRestart(string message, string title, string subtitle)
        {
            if (System.Windows.Application.Current?.Dispatcher == null)
                return false;

            bool? dialogResult = false;
            void Show()
            {
                bool previousAutoHideSuppression = App.SuppressAutoHide;
                App.SuppressAutoHide = true;
                try
                {
                    var dialog = new Views.CustomModalDialog
                    {
                        Owner = System.Windows.Application.Current?.MainWindow,
                        Title = title,
                        HeaderSubtitle = subtitle,
                        Message = message,
                        ConfirmText = "Apply & Restart Now"
                    };
                    dialogResult = dialog.ShowDialog();
                }
                finally
                {
                    App.SuppressAutoHide = previousAutoHideSuppression;
                }
            }

            if (System.Windows.Application.Current.Dispatcher.CheckAccess())
                Show();
            else
                System.Windows.Application.Current.Dispatcher.Invoke(Show);

            return dialogResult == true;
        }

        private static void RestartToApplyGpuMode()
        {
            // Graceful restart without /f so open apps can prompt to save unsaved work.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 0",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }


        [RelayCommand]
        public async Task RefreshGpuProcessesAsync()
        {
            // Process enumeration can be expensive (NVML + Process APIs). Do not
            // allow a second refresh to start while one is already in flight.
            if (System.Threading.Interlocked.Exchange(ref _gpuProcessRefreshInProgress, 1) != 0)
                return;

            try
            {
                var processes = await Task.Run(() => _hw.GetActiveGpuProcesses());
                var byPid = new Dictionary<uint, NitroController.Gpu.GpuProcessInfo>(processes.Count);
                foreach (var process in processes)
                    byPid[process.ProcessId] = process;

                for (int i = ActiveGpuProcesses.Count - 1; i >= 0; i--)
                {
                    if (!byPid.ContainsKey(ActiveGpuProcesses[i].ProcessId))
                        ActiveGpuProcesses.RemoveAt(i);
                }

                var existingByPid = new Dictionary<uint, NitroController.Gpu.GpuProcessInfo>(ActiveGpuProcesses.Count);
                foreach (var existing in ActiveGpuProcesses)
                    existingByPid[existing.ProcessId] = existing;

                foreach (var process in processes)
                {
                    if (!existingByPid.TryGetValue(process.ProcessId, out var existing))
                        ActiveGpuProcesses.Add(process);
                    else if (!string.Equals(existing.ProcessName, process.ProcessName, StringComparison.Ordinal))
                        existing.ProcessName = process.ProcessName;
                }

                DiagnosticMessage = ActiveGpuProcesses.Count > 0
                    ? $"{ActiveGpuProcesses.Count} process(es) holding discrete GPU active"
                    : "No background processes keeping discrete GPU awake (0W D3Cold ready)";
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _gpuProcessRefreshInProgress, 0);
            }
        }

        [RelayCommand]
        public async Task KillGpuProcessAsync(object? param)
        {
            if (param is uint pid)
            {
                await Task.Run(() => _hw.KillProcess(pid));
                await RefreshGpuProcessesAsync();
            }
        }
    }
}
