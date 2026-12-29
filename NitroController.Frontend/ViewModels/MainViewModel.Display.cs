using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NitroController.Gpu;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel
    {
        // Display & Vision
        [ObservableProperty] private int _currentRefreshRate;
        [ObservableProperty] private bool _isAutoRefreshRateEnabled = false;
        [ObservableProperty] private bool _is60HzSupported = false;
        [ObservableProperty] private bool _is120HzSupported = false;
        [ObservableProperty] private bool _is240HzSupported;
        [ObservableProperty] private bool _isAutoRefreshRateVisible = true;
        [ObservableProperty] private bool _isLcdOverdriveSupported = false;
        [ObservableProperty] private bool _isLcdOverdriveEnabled = false;
        private bool _updatingLcdOverdrive;
        private readonly Services.LatestRequest _lcdOverdriveRequests = new();

        // DTS:X Ultra / Acer TrueHarmony (DTS APO4)
        [ObservableProperty] private bool _isDtsInstalled = false;
        [ObservableProperty] private bool _isDtsAvailable = false;
        [ObservableProperty] private bool _isDtsServiceStopped = false;
        [ObservableProperty] private string _dtsStatusText = string.Empty;
        [ObservableProperty] private NitroController.Core.Audio.DtsPresetOption? _selectedDtsPreset;
        public ObservableCollection<NitroController.Core.Audio.DtsPresetOption> DtsPresets { get; } = new();
        private bool _updatingDtsPreset;
        private readonly Services.LatestRequest _dtsRequests = new();

        // Multi-monitor EDID awareness
        public ObservableCollection<NitroController.Helpers.DisplayManager.AttachedMonitorInfo> AttachedMonitors { get; } = new();
        [ObservableProperty] private NitroController.Helpers.DisplayManager.AttachedMonitorInfo? _selectedMonitor;
        public bool HasMultipleMonitors => AttachedMonitors.Count > 1;
        public string ActiveMonitorEdidLabel => SelectedMonitor?.FriendlyName ?? string.Empty;

        [RelayCommand]
        public void ToggleLcdOverdrive()
        {
            if (!IsLcdOverdriveSupported) return;
            IsLcdOverdriveEnabled = !IsLcdOverdriveEnabled;
        }

        [RelayCommand]
        public async Task EnableDtsServiceAsync()
        {
            if (_disposed) return;
            DiagnosticMessage = "Starting DTS APO4 service...";
            var (ok, msg) = await Task.Run(() =>
            {
                bool started = NitroController.Core.Audio.DtsTrueHarmonyController.TryEnableAndStartDtsService(out string m);
                return (started, m);
            });
            if (_disposed) return;
            DiagnosticMessage = msg;
            if (ok)
                await RefreshDtsStateAsync();
        }

        internal void RefreshLcdOverdriveState()
        {
            bool supported = false;
            bool enabled = false;
            try
            {
                supported = _hw.TryGetLcdOverdrive(out enabled);
                if (supported)
                {
                    var saved = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().Display.LcdOverdriveEnabled;
                    if (saved.HasValue && saved.Value != enabled && _hw.SetLcdOverdrive(saved.Value))
                        enabled = saved.Value;
                }
            }
            catch
            {
                supported = false;
                enabled = false;
            }

            void Apply()
            {
                if (_disposed) return;
                _updatingLcdOverdrive = true;
                try
                {
                    IsLcdOverdriveSupported = supported;
                    IsLcdOverdriveEnabled = supported && enabled;
                }
                finally { _updatingLcdOverdrive = false; }
            }

            if (_dispatcher == null || _dispatcher.CheckAccess())
                Apply();
            else
                _ = _dispatcher.BeginInvoke(Apply);
        }

        partial void OnIsLcdOverdriveEnabledChanged(bool value)
        {
            if (_updatingLcdOverdrive || _disposed || !IsLcdOverdriveSupported) return;
            try
            {
                NitroController.Core.Configuration.ConfigurationService.Instance.Update(cfg => cfg.Display.LcdOverdriveEnabled = value);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            _ = SetLcdOverdriveAsync(value);
        }

        private async Task SetLcdOverdriveAsync(bool value)
        {
            // One at a time, so quick clicks cannot leave the panel on an older choice than the switch shows.
            var (isNewest, ok) = await _lcdOverdriveRequests.RunAsync(() =>
            {
                try { return _hw.SetLcdOverdrive(value); }
                catch (Exception ignored) { AppLogger.Ignored(ignored); return false; }
            }).ConfigureAwait(false);
            if (!isNewest || ok || _disposed) return;
            RefreshLcdOverdriveState(); // Slow firmware calls: stay off the UI thread.
            _ = _dispatcher.BeginInvoke(() => DiagnosticMessage = "Could not apply LCD Overdrive.");
        }

        [RelayCommand]
        public async Task RefreshDtsStateAsync()
        {
            if (_disposed) return;
            int version = _dtsRequests.Version;
            bool changing = _dtsRequests.IsBusy;
            var probe = await Task.Run(() =>
            {
                bool installed = NitroController.Core.Audio.DtsTrueHarmonyController.IsInstalled();
                bool svcStopped = installed && NitroController.Core.Audio.DtsTrueHarmonyController.IsDtsServiceStoppedOrDisabled(out _);
                var state = installed ? NitroController.Core.Audio.DtsHelperProcess.TryRead() : null;
                return (installed, svcStopped, state);
            });
            if (_disposed) return;
            IsDtsInstalled = probe.installed;
            IsDtsServiceStopped = probe.installed && probe.svcStopped && probe.state is null;
            // A choice made meanwhile is newer than what was just read and reports its own result.
            if (changing || version != _dtsRequests.Version) return;
            ApplyDtsState(probe.state);
            if (IsDtsServiceStopped)
                DtsStatusText = "DTS service is stopped — click Enable to unlock presets.";
        }

        private void ApplyDtsState(NitroController.Core.Audio.DtsAudioState? state)
        {
            _updatingDtsPreset = true;
            try
            {
                DtsPresets.Clear();
                if (state is null || state.AvailablePresets.Count == 0)
                {
                    IsDtsAvailable = false;
                    SelectedDtsPreset = null;
                    DtsStatusText = string.Empty;
                    return;
                }

                foreach (var p in state.AvailablePresets)
                    DtsPresets.Add(p);

                IsDtsAvailable = true;
                SelectedDtsPreset = state.AvailablePresets.FirstOrDefault(
                    p => string.Equals(p.Key, state.CurrentKey, StringComparison.OrdinalIgnoreCase))
                    ?? state.AvailablePresets[0];
                DtsStatusText = state.IsDefaultEndpoint
                    ? $"Active on {state.OutputLabel}"
                    : $"DTS endpoint ({state.OutputLabel}) — Windows currently outputs to {(string.IsNullOrWhiteSpace(state.DefaultEndpointName) ? "another device" : state.DefaultEndpointName)}";
            }
            finally { _updatingDtsPreset = false; }
        }

        partial void OnSelectedDtsPresetChanged(NitroController.Core.Audio.DtsPresetOption? value)
        {
            if (_updatingDtsPreset || _disposed || value is null || !IsDtsAvailable) return;
            string key = value.Key;
            _ = SetDtsPresetAsync(key);
        }

        private async Task SetDtsPresetAsync(string key)
        {
            var (isNewest, result) = await _dtsRequests.RunAsync(() => NitroController.Core.Audio.DtsHelperProcess.TrySetPreset(key)).ConfigureAwait(false);
            if (!isNewest) return;
            _ = _dispatcher.BeginInvoke(() =>
            {
                if (_disposed || _dtsRequests.IsBusy) return;
                DiagnosticMessage = result.Message;
                if (result.State is not null)
                    ApplyDtsState(result.State);
                else
                    _ = RefreshDtsStateAsync(); // Show what is really active, not the choice that failed.
            });
        }

        internal void RefreshAttachedMonitors()
        {
            try
            {
                ApplyAttachedMonitors(ReadAttachedMonitors());
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        internal Func<System.Collections.Generic.List<NitroController.Helpers.DisplayManager.AttachedMonitorInfo>>? AttachedMonitorsProvider { get; set; }

        private System.Collections.Generic.List<NitroController.Helpers.DisplayManager.AttachedMonitorInfo> ReadAttachedMonitors() =>
            AttachedMonitorsProvider?.Invoke() ?? NitroController.Helpers.DisplayManager.GetAttachedMonitors();

        private void ApplyAttachedMonitors(System.Collections.Generic.List<NitroController.Helpers.DisplayManager.AttachedMonitorInfo> monitors)
        {
            // Clearing the list also clears the bound selection, so remember it first.
            string? selectedDevice = SelectedMonitor?.DeviceName;
            AttachedMonitors.Clear();
            foreach (var m in monitors)
                AttachedMonitors.Add(m);

            NitroController.Helpers.DisplayManager.AttachedMonitorInfo? next = null;
            foreach (var m in monitors)
            {
                if (m.DeviceName == selectedDevice) { next = m; break; }
                if (m.IsPrimary || next is null) next = m;
            }
            SelectedMonitor = next;
            OnPropertyChanged(nameof(HasMultipleMonitors));
            OnPropertyChanged(nameof(ActiveMonitorEdidLabel));
        }

        partial void OnSelectedMonitorChanged(NitroController.Helpers.DisplayManager.AttachedMonitorInfo? value)
        {
            OnPropertyChanged(nameof(ActiveMonitorEdidLabel));
            if (value is { } mon && mon.SupportedRefreshRatesHz.Count > 0)
            {
                ApplyRefreshRateOptions(mon.SupportedRefreshRatesHz.ToList(), mon.CurrentRefreshRateHz);
            }
        }

        public ObservableCollection<string> AvailableRefreshRates { get; } = new();
        [ObservableProperty] private string? _selectedRefreshRateOption;
        private bool _isUpdatingRefreshRateSelection = false;

        private readonly object _displaySettingsDebounceLock = new();
        private CancellationTokenSource? _displaySettingsDebounceCts;


        public bool Is240HzActive => CurrentRefreshRate == 240;
        public bool Is120HzActive => CurrentRefreshRate == 120;
        public bool Is60HzActive => CurrentRefreshRate == 60;

        private void NotifyRefreshRateChanged()
        {
            OnPropertyChanged(nameof(Is240HzActive));
            OnPropertyChanged(nameof(Is120HzActive));
            OnPropertyChanged(nameof(Is60HzActive));
        }

        private void InitializeRefreshRates()
        {
            System.Collections.Generic.List<int>? supportedRates = null;
            int hwRate = 0;
            try
            {
                supportedRates = _hw.GetSupportedRefreshRates();
                hwRate = _hw.GetDisplayRefreshRate();
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            ApplyRefreshRateOptions(supportedRates, hwRate);
            RefreshLcdOverdriveState();
            RefreshAttachedMonitors();
            _ = RefreshDtsStateAsync();
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            if (_disposed) return;
            TriggerDisplayStateRefresh();
        }

        public void TriggerDisplayStateRefresh()
        {
            if (_disposed) return;
            var lockObj = _displaySettingsDebounceLock ?? this;
            lock (lockObj)
            {
                _displaySettingsDebounceCts?.Cancel();
                _displaySettingsDebounceCts?.Dispose();
                _displaySettingsDebounceCts = new CancellationTokenSource();
                var token = _displaySettingsDebounceCts.Token;

                Task.Delay(300, token).ContinueWith(async t =>
                {
                    if (t.IsCanceled || _disposed) return;
                    await RefreshDisplayAndDdsStateAsync();
                }, TaskScheduler.Default);
            }
        }

        private void DisposeDisplaySettingsWatcher()
        {
            var lockObj = _displaySettingsDebounceLock ?? this;
            lock (lockObj)
            {
                _displaySettingsDebounceCts?.Cancel();
                _displaySettingsDebounceCts?.Dispose();
                _displaySettingsDebounceCts = null;
            }
        }

        public async Task RefreshDisplayAndDdsStateAsync()
        {
            if (_disposed || Volatile.Read(ref _gpuSwitchInProgress) != 0) return;

            int revision = Volatile.Read(ref _gpuDisplayRevision);

            var result = await Task.Run(() =>
            {
                bool biosDiscrete = false;
                bool? nvidiaDisabled = null;
                try { biosDiscrete = _hw.IsBiosDiscreteGpuActive; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { nvidiaDisabled = _hw.IsDiscreteGpuDisabled; } catch (Exception ignored) { AppLogger.Ignored(ignored); }

                DdsStatus? dds = null;
                // Null means no answer: a sleeping GPU is not woken for this, and a failed read proves nothing.
                bool? ddsUnsupported = null;
                if (nvidiaDisabled != true && !biosDiscrete && _hw.IsNvidiaGpuAwake())
                {
                    try
                    {
                        if (_hw.IsDdsAvailable)
                        {
                            dds = _hw.GetDdsStatus();
                            if (dds != null)
                                ddsUnsupported = !dds.IsSupported;
                        }
                    }
                    catch (Exception ex) { AppLogger.Error($"GPU display status read failed: {ex.Message}"); }
                }
                bool integratedDisplay = IsIntegratedGpuDrivingDisplay();
                bool firmwareMux = ReadFirmwareGpuMuxSupport();

                System.Collections.Generic.List<NitroController.Helpers.DisplayManager.AttachedMonitorInfo>? monitors = null;
                try { monitors = ReadAttachedMonitors(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }

                System.Collections.Generic.List<int>? supportedRates = null;
                int currentRate = 0;
                try
                {
                    supportedRates = _hw.GetSupportedRefreshRates();
                    currentRate = _hw.GetDisplayRefreshRate();
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"Display refresh rate read failed: {ex.Message}");
                }

                return (biosDiscrete, nvidiaDisabled, dds, ddsUnsupported, integratedDisplay, firmwareMux, monitors, supportedRates, currentRate);
            });

            if (_disposed || Volatile.Read(ref _gpuSwitchInProgress) != 0 ||
                revision != Volatile.Read(ref _gpuDisplayRevision))
                return;

            if (_dispatcher == null || _dispatcher.CheckAccess())
            {
                ApplyDisplayAndDdsState(result, revision);
            }
            else
            {
                _ = _dispatcher.InvokeAsync(() => ApplyDisplayAndDdsState(result, revision));
            }
        }

        private void ApplyDisplayAndDdsState(
            (bool biosDiscrete, bool? nvidiaDisabled, DdsStatus? dds, bool? ddsUnsupported, bool integratedDisplay, bool firmwareMux, System.Collections.Generic.List<NitroController.Helpers.DisplayManager.AttachedMonitorInfo>? monitors, System.Collections.Generic.List<int>? supportedRates, int currentRate) result,
            int revision)
        {
            if (_disposed || Volatile.Read(ref _gpuSwitchInProgress) != 0 ||
                revision != Volatile.Read(ref _gpuDisplayRevision))
                return;

            IsBiosDiscreteGpuActive = result.biosDiscrete;
            if (result.nvidiaDisabled.HasValue)
            {
                IsGpuIgpuOnlyActive = result.nvidiaDisabled.Value && !result.biosDiscrete;
                _isNvidiaGpuMissing = false;
            }
            IsFirmwareGpuMuxSupported |= result.firmwareMux;
            if (IsBiosDiscreteGpuActive)
                GpuMuxModeName = "dGPU Only";
            else if (IsGpuIgpuOnlyActive)
                GpuMuxModeName = "iGPU Only";
            if (result.ddsUnsupported is bool ddsUnsupported)
                SetDdsConfirmedUnsupported(ddsUnsupported);

            if (result.dds != null)
                ApplyDdsStatus(result.dds);
            UpdateHybridWithoutDds(result.biosDiscrete, result.nvidiaDisabled, result.integratedDisplay);
            NotifyGpuSelectionsChanged();

            // Monitors can be plugged in or removed while the app runs. The list is null only
            // in a view model that was built without its constructor.
            if (result.monitors is { Count: > 0 } monitors && AttachedMonitors is not null)
                ApplyAttachedMonitors(monitors);
            // The rates shown belong to the selected monitor, which is not always the primary one.
            if (SelectedMonitor is { IsPrimary: false } external)
                ApplyRefreshRateOptions(external.SupportedRefreshRatesHz.ToList(), external.CurrentRefreshRateHz);
            else
                ApplyRefreshRateOptions(result.supportedRates, result.currentRate);
        }

        private void UpdateLiveRefreshRate(int hz)
        {
            _isUpdatingRefreshRateSelection = true;
            try
            {
                CurrentRefreshRate = hz;
                string option = $"{hz} Hz";
                if (!AvailableRefreshRates.Contains(option)) AvailableRefreshRates.Add(option);
                SelectedRefreshRateOption = option;
                NotifyRefreshRateChanged();
            }
            finally { _isUpdatingRefreshRateSelection = false; }
        }

        private void ApplyRefreshRateOptions(System.Collections.Generic.List<int>? supportedRates, int hwRate)
        {
            try
            {
                if (supportedRates == null || supportedRates.Count == 0)
                    supportedRates = new System.Collections.Generic.List<int>();

                _isUpdatingRefreshRateSelection = true;
                CurrentRefreshRate = Math.Max(0, hwRate);

                var orderedRates = supportedRates.Distinct().ToList();
                if (CurrentRefreshRate > 0 && !orderedRates.Contains(CurrentRefreshRate))
                    orderedRates.Add(CurrentRefreshRate);
                string[] nextRates = orderedRates.OrderByDescending(r => r).Select(r => $"{r} Hz").ToArray();
                if (!AvailableRefreshRates.SequenceEqual(nextRates))
                {
                    AvailableRefreshRates.Clear();
                    foreach (string rate in nextRates)
                        AvailableRefreshRates.Add(rate);
                }

                Is60HzSupported = supportedRates.Contains(60);
                Is120HzSupported = supportedRates.Contains(120);
                Is240HzSupported = supportedRates.Contains(240);

                SelectedRefreshRateOption = CurrentRefreshRate > 0 ? $"{CurrentRefreshRate} Hz" : "N/A";

                NotifyRefreshRateChanged();
            }
            finally
            {
                _isUpdatingRefreshRateSelection = false;
            }
        }

        partial void OnSelectedRefreshRateOptionChanged(string? value)
        {
            if (_isUpdatingRefreshRateSelection || string.IsNullOrWhiteSpace(value)) return;
            string numStr = value.Replace("Hz", "").Trim();
            if (int.TryParse(numStr, out int hz) && hz > 0 && hz != CurrentRefreshRate)
            {
                _ = SetRefreshRateAsync(hz);
            }
        }


        [RelayCommand]
        public async Task SetRefreshRateAsync(object? hzParam)
        {
            int hz = hzParam switch
            {
                int i => i,
                string s when int.TryParse(s.Replace("Hz", "").Trim(), out int parsed) => parsed,
                _ => 0
            };
            if (hz <= 0) return;
            var selectedMon = SelectedMonitor; // The one the request was made for, also when it has to wait.
            try
            {
                using var hardwareLease = await NitroController.Core.Services.HardwareOperationGate.EnterDisplaySwitchAsync();
                if (hz == CurrentRefreshRate && selectedMon?.DeviceName == SelectedMonitor?.DeviceName) { UpdateLiveRefreshRate(CurrentRefreshRate); return; }
                var result = await Task.Run(() =>
                {
                    if (selectedMon is { IsPrimary: false } extMon)
                    {
                        bool extApplied = NitroController.Helpers.DisplayManager.SetRefreshRateForDevice(extMon.DeviceName, hz);
                        int extActual = NitroController.Helpers.DisplayManager.GetCurrentRefreshRateForDevice(extMon.DeviceName);
                        return (applied: extApplied, actual: extActual);
                    }
                    bool applied = _hw.SetDisplayRefreshRate(hz);
                    int actual = _hw.GetDisplayRefreshRate();
                    return (applied, actual);
                });
                if (_disposed || selectedMon?.DeviceName != SelectedMonitor?.DeviceName) return;
                UpdateLiveRefreshRate(result.actual > 0 ? result.actual : CurrentRefreshRate);
                DiagnosticMessage = !result.applied
                    ? $"Display rejected {hz}Hz. Still at {CurrentRefreshRate}Hz."
                    : result.actual != hz
                        ? $"{hz}Hz was not confirmed. Still at {CurrentRefreshRate}Hz."
                        : $"Display: {hz}Hz";
            }
            catch (Exception ex)
            {
                if (!_disposed) UpdateLiveRefreshRate(CurrentRefreshRate);
                DiagnosticMessage = $"Could not change refresh rate: {ex.Message}";
            }
        }

        [RelayCommand]
        public void ToggleAutoRefreshRate()
        {
            IsAutoRefreshRateEnabled = !IsAutoRefreshRateEnabled;
            PersistSessionSettings();
            DiagnosticMessage = IsAutoRefreshRateEnabled
                ? "Auto Refresh Rate: 60 Hz on battery, highest rate when plugged in"
                : "Auto Refresh Rate: Disabled";
        }

        internal void ApplyAutoRefreshForPower(bool onExternalPower)
        {
            if (!IsAutoRefreshRateEnabled)
                return;

            _ = ApplyAutoRefreshAsync(onExternalPower);
        }

        internal Func<bool?>? PrimaryDisplayExternalProvider { get; set; }

        private bool IsPrimaryDisplayExternal() =>
            (PrimaryDisplayExternalProvider ?? NitroController.Helpers.ExternalDisplay.IsPrimary)() == true;

        /// <summary>Only for the laptop's own panel, whichever monitor is selected in the window; a monitor keeps its rate.</summary>
        internal async Task ApplyAutoRefreshAsync(bool onExternalPower)
        {
            try
            {
                using var hardwareLease = await NitroController.Core.Services.HardwareOperationGate.EnterDisplaySwitchAsync();
                var result = await Task.Run(() =>
                {
                    if (IsPrimaryDisplayExternal()) return (hz: 0, applied: false, actual: 0);
                    int hz = onExternalPower ? _hw.GetSupportedRefreshRates().DefaultIfEmpty(0).Max() : 60;
                    if (hz <= 0 || hz == _hw.GetDisplayRefreshRate()) return (hz: 0, applied: true, actual: hz);
                    return (hz, applied: _hw.SetDisplayRefreshRate(hz), actual: _hw.GetDisplayRefreshRate());
                });
                if (_disposed || result.hz == 0) return;
                // Another selected monitor keeps showing its own rate.
                if (SelectedMonitor is not { IsPrimary: false } && result.actual > 0) UpdateLiveRefreshRate(result.actual);
                DiagnosticMessage = !result.applied
                    ? $"Display rejected {result.hz}Hz. Still at {result.actual}Hz."
                    : result.actual != result.hz
                        ? $"{result.hz}Hz was not confirmed. Still at {result.actual}Hz."
                        : $"Display: {result.hz}Hz";
            }
            catch (Exception ex)
            {
                DiagnosticMessage = $"Could not change refresh rate: {ex.Message}";
            }
        }


    }
}
