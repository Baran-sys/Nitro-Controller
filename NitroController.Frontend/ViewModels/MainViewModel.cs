using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using NitroController.Core.Driver;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController;
using NitroController.Frontend.Services;
using NitroController.Gpu;
using NitroController.Helpers;
using NitroController.Mode;

namespace NitroController.Frontend.ViewModels
{
    public partial class MainViewModel : ObservableObject, IDisposable
    {
        private readonly IHardwareService _hw;
        private readonly Dispatcher _dispatcher;
        private readonly TurboKeyWatcher _turboKeyWatcher;
        public event EventHandler<HotKeyEventArgs>? AcerWmiHotKeyReceived;
        private readonly HidModeKeyWatcher _hidModeKeyWatcher;
        private DateTime _lastPhysicalModeKeyUtc;
        private int _powerSourceUpdateQueued;
        private bool _disposed;

        public IHardwareService HardwareService => _hw;


        [ObservableProperty] private bool _isAcConnected = true;

        // Status Feedback (logged + routed to bottom WinUI 3 toast for user-visible errors and notices)
        private string _diagnosticMessage = string.Empty;

        public bool HasDiagnosticMessage => !string.IsNullOrWhiteSpace(_diagnosticMessage);

        public string DiagnosticMessage
        {
            get => _diagnosticMessage;
            internal set
            {
                string next = value ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(next))
                    AppLogger.Log(next);
                if (string.Equals(_diagnosticMessage, next, StringComparison.Ordinal))
                    return;
                _diagnosticMessage = next;
                OnPropertyChanged(nameof(DiagnosticMessage));
                OnPropertyChanged(nameof(HasDiagnosticMessage));
                TrySurfaceDiagnosticAsToast(next);
            }
        }

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        public void DismissDiagnosticMessage()
        {
            if (string.IsNullOrEmpty(_diagnosticMessage)) return;
            _diagnosticMessage = string.Empty;
            OnPropertyChanged(nameof(DiagnosticMessage));
            OnPropertyChanged(nameof(HasDiagnosticMessage));
        }

        private void TrySurfaceDiagnosticAsToast(string message)
        {
            if (string.IsNullOrWhiteSpace(message) || _disposed || _isRestoringSession || _hw is MockHardwareService)
                return;

            string trimmed = message.Trim();
            // Skip intermediate progress text and status lines that already have dedicated OSD toasts.
            if (trimmed.EndsWith("...", StringComparison.Ordinal) ||
                trimmed.StartsWith("Saved settings applied", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Power source: N/A", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Keyboard Brightness:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Mode Lighting Brightness:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Keyboard lighting turned off", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Keyboard lighting restored", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            bool isWarningOrError = IsDiagnosticWarningOrError(trimmed);
            string accentBrushKey = isWarningOrError ? "ModeTurboBrush" : "AccentBrush";
            Views.ModeToastWindow.ShowNotice(LocalizationService.Translate(trimmed), accentBrushKey);
        }

        private static bool IsDiagnosticWarningOrError(string message) =>
            message.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("could not", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("cannot", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("rejected", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("requires ac", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("not available", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("unavailable", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("simulated mode", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("check permissions", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("still shows", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("did not confirm", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("stays off", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("lost:", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("mitigated", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("cancelled", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("battery drain", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("connect the ac", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("disconnect the external", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("capture factory defaults", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("enter a prochot", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("turn on ", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("warning", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("hata", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("başarısız", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("bağlanamadı", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("iptal", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("çıkarın", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("takın", StringComparison.OrdinalIgnoreCase);

        public bool IsPawnIoMissing => _hw is not MockHardwareService && !PawnIoSetupService.IsInstalled;

        [CommunityToolkit.Mvvm.Input.RelayCommand]
        public async Task InstallPawnIoAsync()
        {
            if (_disposed) return;
            await PawnIoSetupService.CheckAndPromptAsync(System.Windows.Application.Current?.MainWindow, forcePrompt: true);
            OnPropertyChanged(nameof(IsPawnIoMissing));
        }

        [ObservableProperty] private bool _isBusy = false;

        private bool? _lastAcState = null;
        private PowerSourceKind _currentPowerSource = PowerSourceKind.Unknown;
        private PowerSourceKind? _latestPowerSourceEvent;
        private readonly object _powerSourceEventLock = new();

        private bool UpdatePowerSourceState(PowerSourceKind source)
        {
            _currentPowerSource = source;
            if (source == PowerSourceKind.Unknown)
            {
                DiagnosticMessage = "Power source: N/A. Automatic power-source changes are paused.";
                return IsAcConnected;
            }
            IsAcConnected = source == PowerSourceKind.Ac;
            ApplyEffectiveBacklightTimeoutForPowerSource(!IsAcConnected);
            RefreshBatteryLightingSuppression();
            if (IsAutomationEnabled)
                _ = Task.Run(() => EvaluateAutomationRules());
            return IsAcConnected;
        }

        // Acer APGeEvent (category 0x08) is the authority for AC/battery transitions.
        private void OnAcerPowerSourceReceived(object? sender, PowerSourceKind source) =>
            QueuePowerSourceChange(source);

        private void QueuePowerSourceChange(PowerSourceKind source)
        {
            if (_disposed || source == PowerSourceKind.Unknown)
                return;

            lock (_powerSourceEventLock)
                _latestPowerSourceEvent = source;

            if (Interlocked.Exchange(ref _powerSourceUpdateQueued, 1) != 0)
                return;

            _dispatcher.BeginInvoke(() =>
            {
                try
                {
                    while (!_disposed)
                    {
                        PowerSourceKind pending;
                        lock (_powerSourceEventLock)
                        {
                            if (_latestPowerSourceEvent is not PowerSourceKind queued)
                                break;
                            pending = queued;
                            _latestPowerSourceEvent = null;
                        }

                        ApplyPowerSourceTransition(pending);
                    }
                }
                finally
                {
                    Volatile.Write(ref _powerSourceUpdateQueued, 0);
                    PowerSourceKind? again;
                    lock (_powerSourceEventLock)
                        again = _latestPowerSourceEvent;
                    if (again is PowerSourceKind pending && !_disposed)
                        QueuePowerSourceChange(pending);
                }
            });
        }

        private byte? _prePowerLossAcMode;

        internal void ApplyPowerSourceTransition(PowerSourceKind source)
        {
            if (_isRestoringSession)
            {
                _powerSourceDuringRestore = source;
                return;
            }
            bool? previousAcState = _lastAcState;
            bool onAc = UpdatePowerSourceState(source);
            if (source == PowerSourceKind.Unknown)
            {
                _lastAcState = null;
                return;
            }

            bool transitionedAcToBattery = previousAcState == true && !onAc;
            bool transitionedBatteryToAc = previousAcState == false && onAc;

            if (previousAcState.HasValue && previousAcState.Value != onAc)
            {
                NotifyModeSelectionsChanged();
                ApplyAutoRefreshForPower(onAc);
            }

            _lastAcState = onAc;

            if (onAc)
            {
                if (IsOneTimeFullChargeActive)
                {
                    var sysPower = NitroController.Battery.BatteryPowerReader.ReadSystemPowerInfo();
                    if (sysPower.IsValid && sysPower.BatteryPercent is float pct && pct >= 99.0f)
                        CompleteOneTimeFullChargeReset();
                }

                if (IsBatteryLimitEnabled)
                {
                    if (!IsOneTimeFullChargeActive && !IsBatteryCalibrationRunning)
                    {
                        _ = Task.Run(() =>
                        {
                            try { _hw.SetBatteryChargeLimit(1); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                        });
                    }
                }
                if (IsBatteryEnergySaverEnabled)
                {
                    _ = _energySaverWorker.Submit(false);
                }

                if (transitionedBatteryToAc && _prePowerLossAcMode is byte savedAcMode)
                {
                    _prePowerLossAcMode = null;
                    AppLogger.Log($"AC power restored; restoring pre-outage mode 0x{savedAcMode:X2}.");
                    _ = SetModeAsync(savedAcMode);
                    return;
                }
            }
            else
            {
                if (IsOneTimeFullChargeActive)
                {
                    CompleteOneTimeFullChargeReset();
                }

                if (IsBatteryEnergySaverEnabled)
                {
                    _ = _energySaverWorker.Submit(true);
                }

                // Opt-in safe power-loss downgrade: protect battery runtime when AC drops under heavy load
                // while keeping the user's fan settings untouched.
                if (transitionedAcToBattery && IsAutoDowngradeOnPowerLossEnabled && ActivePowerMode is 4 or 5)
                {
                    _prePowerLossAcMode = (byte)ActivePowerMode;
                    AppLogger.Log($"AC power lost while in mode 0x{ActivePowerMode:X2}; auto-downgrading to Balanced (preserving fan settings).");
                    _ = SetModeAsync((byte)1);
                    DiagnosticMessage = "AC power lost: switched to Balanced to protect battery.";
                    return;
                }
            }

            AppLogger.Log($"Power source transition: {source}; applying {(onAc ? "AC" : "battery")} profile.");
            ApplyPowerProfileForSource(source);
        }

        public MainViewModel(IHardwareService hw)
        {
            _hw = hw;
            _lightingWorker = new(ApplyLightingRequest, MergeLightingRequests);
            _isLightTheme = ThemeManager.LoadAndApply();
            _isGlassEffectEnabled = ThemeManager.IsGlassEffectEnabled;
            _selectedGlassBackdropStyle = GlassBackdropModeToLabel(ThemeManager.GlassBackdropMode);
            _glassOpacityPercent = ThemeManager.GlassOpacityPercent;
            AttachSessionLifecycleHooks();

            _dispatcher = Dispatcher.CurrentDispatcher;
            _hw.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _turboKeyWatcher = new TurboKeyWatcher();
            _turboKeyWatcher.TurboKeyPressed += OnTurboKeyPressed;
            _turboKeyWatcher.PowerSourceReceived += OnAcerPowerSourceReceived;
            _turboKeyWatcher.HotKeyReceived += OnAcerWmiHotKeyReceived;
            if (_hw is not MockHardwareService)
            {
                _turboKeyWatcher.Start();
            }
            // Firmware changes illumination; mirror Fn steps into the editor and saved profile.
            _hidModeKeyWatcher = new HidModeKeyWatcher(HandleModeKeyPressed,
                delta => HandleFnBrightness(delta, "HID"));

            InitializeCompetitiveFeatures();

            UpdateFanDemand();

            _ = RefreshStartupPreferenceAsync();

            try
            {
                var cfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent();
                _isHardwareTuningEnabled = cfg.General.HardwareTuningEnabled && cfg.Tuning.HasFactoryDefaults;

                var boostProfile = cfg.Session.ActivePowerMode switch
                {
                    0 => cfg.Tuning.Quiet,
                    1 => cfg.Tuning.Balanced,
                    4 => cfg.Tuning.Performance,
                    5 => cfg.Tuning.Turbo,
                    6 => cfg.Tuning.Eco,
                    _ => cfg.Tuning.Balanced
                };
                CpuBoostMode = boostProfile.EffectiveCpuBoostMode ?? 1;
                CpuBoostModeName = GetCpuBoostModeName(CpuBoostMode);

                // JSON preference paints the UI immediately; reconcile against live
                // SCM state and enforce debloat if preference is enabled ("durdur gelsin").
                IsAcerServicesDebloated = cfg.General.AcerServicesDebloated;
                DebloaterStatusText = IsAcerServicesDebloated
                    ? "Acer OEM Services: Stopped & Disabled (~400MB Saved)"
                    : "Acer OEM Services: Active";
                _ = Task.Run(() =>
                {
                    if (cfg.General.AcerServicesDebloated)
                    {
                        try { AcerServiceDebloater.StopAndDisableAll(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    }
                    bool acerDisabled = AcerServiceDebloater.IsShownAsDisabled(cfg.General.AcerServicesDebloated);
                    _dispatcher.InvokeAsync(() =>
                    {
                        if (_disposed)
                            return;
                        IsAcerServicesDebloated = acerDisabled;
                        DebloaterStatusText = acerDisabled
                            ? "Acer OEM Services: Stopped & Disabled (~400MB Saved)"
                            : "Acer OEM Services: Active";
                    });
                });
            }
            catch
            {
                IsHardwareTuningEnabled = false;
            }

            ActiveGpuMuxMode = -1;
            GpuMuxModeName = GetGpuModeName(ActiveGpuMuxMode);

            LoadCoverLightingSettings();
            LoadRgbSettings();
            LoadTuningProfilesFromJson();
            LoadSessionPreferences();
            UpdateModeName(ActivePowerMode);

            NotifyModeSelectionsChanged();
            NotifyGpuSelectionsChanged();
            NotifyRefreshRateChanged();
            // Lighting is loaded from JSON and applied once at session start — do not rewrite it here.
            PersistSessionSettings(includeLighting: false);

            int startupPl1 = ActivePowerMode switch
            {
                0x05 => CustomTurboPl1,
                0x04 => CustomPerfPl1,
                0x01 => CustomBalancedPl1,
                0x06 => CustomEcoPl1,
                _ => CustomQuietPl1
            };
            int startupPl2 = ActivePowerMode switch
            {
                0x05 => CustomTurboPl2,
                0x04 => CustomPerfPl2,
                0x01 => CustomBalancedPl2,
                0x06 => CustomEcoPl2,
                _ => CustomQuietPl2
            };
            Pl1Watts = startupPl1;
            Pl2Watts = startupPl2;
            TauSeconds = TauForMode(ActivePowerMode);

            _ = InitializeTuningAndSessionAsync();
            SmartBoost.SetBaseMode(CpuBoostMode);
            TelemetryCoordinator.SnapshotAvailable += OnSmartBoostTelemetry;
            TelemetryCoordinator.SnapshotAvailable += OnHeatWarningTelemetry;
            TelemetryCoordinator.SnapshotAvailable += OnGameSummaryTelemetry;
            UpdateSmartBoostDemand();
            if (_hw is MockHardwareService)
                InitializeMockHardwareDiscovery();
            else
                _ = InitializeHardwareDiscoveryAsync();
        }

        private void InitializeMockHardwareDiscovery()
        {
            bool ddsUnsupported = false;
            try
            {
                if (_hw.IsDdsAvailable && _hw.IsDdsSupported())
                {
                    var status = _hw.GetDdsStatus();
                    if (status is { IsSupported: true })
                    {
                        ApplyDdsStatus(status);
                        GpuMuxModeName = GetGpuModeName(ActiveGpuMuxMode);
                        NotifyGpuSelectionsChanged();
                    }
                    else if (status is { IsSupported: false })
                    {
                        ddsUnsupported = true;
                    }
                }
                else
                {
                    ddsUnsupported = true;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            SetDdsConfirmedUnsupported(ddsUnsupported);
            try { IsBiosDiscreteGpuActive = _hw.IsBiosDiscreteGpuActive; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try { IsFirmwareGpuMuxSupported = _hw.GetGpuMuxMode() is 0 or 1 or 2; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            try
            {
                IsBootSoundEnabled = _hw.GetBootSound();
                IsBootSoundSupported = true;
            }
            catch { IsBootSoundSupported = false; }
            try { SetUsbChargingSupported(_hw.GetUsbChargingLevel() >= 0); }
            catch { SetUsbChargingSupported(false); }
            InitializeRefreshRates();
        }

        private async Task InitializeHardwareDiscoveryAsync()
        {
            int revision = Volatile.Read(ref _gpuDisplayRevision);
            var result = await Task.Run(() =>
            {
                int? liveDdsMode = null;
                DdsStatus? liveDdsStatus = null;
                bool ddsUnsupported = false;
                bool? biosDiscrete = null;
                bool? firmwareMuxSupported = null;
                bool? igpuOnly = null;
                System.Collections.Generic.List<int>? rates = null;
                int refreshRate = 0;
                bool? bootSoundEnabled = null;
                bool? usbChargingSupported = null;
                try
                {
                    (liveDdsStatus, ddsUnsupported) = DdsStartupProbe.Read(_hw);
                    if (liveDdsStatus is { IsSupported: true } status)
                        liveDdsMode = status.IsAutomatic ? 1 : status.ActiveMux == DdsActiveMux.dGPU ? 2 : 0;
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
                string? hardwareKey = DdsSupport.HardwareKey(CurrentSystemModel, Core.Hardware.AcerModel.BiosVersion,
                    NitroController.Helpers.DeviceHelper.GetDisplayDriverId("VEN_10DE"));
                try { biosDiscrete = _hw.IsBiosDiscreteGpuActive; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { firmwareMuxSupported = _hw.GetGpuMuxMode() is 0 or 1 or 2; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { igpuOnly = _hw.IsDiscreteGpuDisabled; } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try
                {
                    rates = _hw.GetSupportedRefreshRates();
                    refreshRate = _hw.GetDisplayRefreshRate();
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { bootSoundEnabled = _hw.GetBootSound(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { usbChargingSupported = _hw.GetUsbChargingLevel() >= 0; } catch { usbChargingSupported = false; }
                return (liveDdsMode, liveDdsStatus, ddsUnsupported, biosDiscrete, firmwareMuxSupported, igpuOnly, rates, refreshRate, bootSoundEnabled, usbChargingSupported, integratedDisplay: IsIntegratedGpuDrivingDisplay(), hardwareKey);
            });

            if (_disposed) return;
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed || revision != Volatile.Read(ref _gpuDisplayRevision)) return;
                RecallDdsSupport(result.hardwareKey);
                if (result.liveDdsMode.HasValue)
                {
                    ActiveGpuMuxMode = result.liveDdsMode.Value;
                    GpuMuxModeName = GetGpuModeName(ActiveGpuMuxMode);
                    NotifyGpuSelectionsChanged();
                }
                if (result.biosDiscrete.HasValue)
                    IsBiosDiscreteGpuActive = result.biosDiscrete.Value;
                if (result.firmwareMuxSupported.HasValue)
                    IsFirmwareGpuMuxSupported = result.firmwareMuxSupported.Value;
                ApplyStartupGpuState(result.biosDiscrete, result.igpuOnly, result.liveDdsStatus, result.ddsUnsupported, result.integratedDisplay);
                ApplyRefreshRateOptions(result.rates, result.refreshRate);
                IsBootSoundSupported = result.bootSoundEnabled.HasValue;
                if (result.bootSoundEnabled.HasValue)
                    IsBootSoundEnabled = result.bootSoundEnabled.Value;
                if (result.usbChargingSupported.HasValue)
                    SetUsbChargingSupported(result.usbChargingSupported.Value);
                RefreshAttachedMonitors();
            });

            if (_disposed) return;
            _ = Task.Run(RefreshLcdOverdriveState);
            _ = RefreshDtsStateAsync();
            _ = RunStartupDeviceVerificationAsync();
            // At logon Windows may not list the NVIDIA GPU yet, so a missing one is looked for again too.
            if (IsGpuModeUnknown && (!_isDdsConfirmedUnsupported || _isNvidiaGpuMissing))
                _startupGpuModeSearch ??= SearchGpuModeAtStartupAsync(TimeSpan.FromSeconds(3), maxChecks: 6);
            if (!IsFirmwareGpuMuxSupported)
                _ = ConfirmFirmwareGpuMuxAsync(TimeSpan.FromSeconds(3), maxChecks: 3);
        }

        internal void ApplyStartupGpuState(bool? biosDiscrete, bool? igpuOnly, DdsStatus? dds, bool ddsUnsupported, bool integratedDisplay)
        {
            _isNvidiaGpuMissing = igpuOnly is null;
            IsGpuIgpuOnlyActive = igpuOnly == true && !IsBiosDiscreteGpuActive;
            if (IsGpuIgpuOnlyActive)
            {
                GpuMuxModeName = "iGPU Only";
                NotifyGpuSelectionsChanged();
            }
            SetDdsConfirmedUnsupported(ddsUnsupported && !IsGpuIgpuOnlyActive && !IsBiosDiscreteGpuActive);
            ApplyDdsStatus(dds);
            // Later checks need a display change or an awake NVIDIA GPU, so with a sleeping one this is the only chance.
            UpdateHybridWithoutDds(biosDiscrete != false, igpuOnly, integratedDisplay);
            NotifyGpuSelectionsChanged();
        }

        internal Func<bool>? IsKeyboardHookInstalledProvider { get; set; }
        public NitroController.Core.Diagnostics.DeviceVerificationResult? LastDeviceVerification { get; private set; }

        internal async Task RunStartupDeviceVerificationAsync()
        {
            if (_disposed) return;
            try
            {
                var verification = await Task.Run(() =>
                {
                    string? prevFingerprint = null;
                    bool hasCalibration = false;
                    try
                    {
                        var cfg = NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent();
                        prevFingerprint = cfg.General.LastVerifiedHardwareFingerprint;
                        hasCalibration = cfg.Fans.Calibration is { IsCalibrated: true };
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }

                    bool hookInstalled = false;
                    try { hookInstalled = IsKeyboardHookInstalledProvider?.Invoke() ?? false; } catch (Exception ignored) { AppLogger.Ignored(ignored); }

                    var input = new NitroController.Core.Diagnostics.DeviceStartupCheckInput(
                        ModelName: AcerModel.ProductName,
                        BaseBoardProduct: AcerModel.BaseBoardProduct,
                        BiosVersion: AcerModel.BiosVersion,
                        EcVersion: AcerModel.EcVersion,
                        WmiApgeSubscribed: _turboKeyWatcher.IsApgeSubscribed,
                        WmiGenericSubscribed: _turboKeyWatcher.IsGenericSubscribed,
                        HidModeKeyReaders: _hidModeKeyWatcher.ActiveReaderCount,
                        KeyboardHookInstalled: hookInstalled,
                        IsRgbSupported: IsRgbControlSupported,
                        HasFanCalibration: hasCalibration,
                        PreviousHardwareFingerprint: prevFingerprint,
                        RunningConflictingServices: NitroController.Core.Services.AcerServiceDebloater.GetRunningConflictingServices());

                    return NitroController.Core.Diagnostics.DeviceStartupVerifier.Verify(_hw, input);
                });

                if (_disposed) return;
                LastDeviceVerification = verification;
                AppLogger.Log(verification.DetailedLogReport);

                await _dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    RefreshStartupVerificationBanner();
                });

                if (Views.WelcomeWindow.IsNeeded(NitroController.Core.Configuration.ConfigurationService.Instance.GetCurrent().General))
                    _ = _dispatcher.InvokeAsync(() => WelcomeHandler?.Invoke(verification));

                if (verification.IsFirstRunOrHardwareChanged)
                {
                    try
                    {
                        NitroController.Core.Configuration.ConfigurationService.Instance.Update(
                            cfg => cfg.General.LastVerifiedHardwareFingerprint = verification.HardwareFingerprint);
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }

                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (_disposed) return;
                        DiagnosticMessage = verification.SummaryLine;
                    });
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"[DeviceVerify] Startup verification failed: {ex.Message}");
            }
        }

        internal Action<NitroController.Core.Diagnostics.DeviceVerificationResult>? WelcomeHandler { get; set; }

        private void OnPowerModeChanged(object? sender, byte mode)
        {
            App.Current?.Dispatcher?.InvokeAsync(async () => await ReconcilePowerModeChangeAsync(mode));
        }

        private bool ShouldIgnorePowerModeChange(byte mode) =>
            _disposed || IsBusy || _isRestoringSession || _modeSwitchGate.CurrentCount == 0
            || IsModeSelectionPending()
            || (DateTime.UtcNow - _lastPhysicalModeKeyUtc).TotalMilliseconds < AcerOperatingModeTiming.TransitionMilliseconds
            || ActivePowerMode == mode;

        internal async Task ReconcilePowerModeChangeAsync(byte mode)
        {
            // Ignore local-switch echoes before scheduling another native ACPI read.
            if (ShouldIgnorePowerModeChange(mode)) return;
            bool confirmed = await Task.Run(() => _hw.TryGetPowerMode(out byte actual) && actual == mode);
            // A local selection or shutdown can happen while native readback is in flight.
            if (!confirmed || ShouldIgnorePowerModeChange(mode)) return;
            if (IsHardwareTuningEnabled)
            {
                // ApplyModeSwitchCoreAsync already calls RestoreFanMode after the switch.
                await ApplyModeSwitchAsync(mode);
                return;
            }
            NotifyConfirmedPowerMode(mode);
            await ApplyCpuBoostForModeAsync(mode);
            await Task.Run(RestoreFanMode);
            PersistSessionSettings();
        }

        private void OnTurboKeyPressed(object? sender, HotKeyEventArgs e) => HandleModeKeyPressed();
        private void OnAcerWmiHotKeyReceived(object? sender, HotKeyEventArgs e) => AcerWmiHotKeyReceived?.Invoke(this, e);

        public void Dispose()
        {
            if (_disposed) return;
            StopGameMode();
            PersistSessionSettings(includeLighting: false);
            SetMainWindowTelemetryVisible(false);
            // Capture the last edit, including a mode still waiting on the trailing apply.
            // Only explicit shutdown waits: the worker never awaits the dispatcher.
            _lightingDebouncer.Cancel();
            _ = QueueLighting(LightingWork.Save);
            _lightingWorker.StopAsync(drainPending: true).GetAwaiter().GetResult();
            StopExtendedLightingAsync().GetAwaiter().GetResult();
            _disposed = true;
            DrainAndDisposeModeSwitchGate();
            _applicationReady.TrySetResult();
            TelemetryCoordinator.SnapshotAvailable -= OnSmartBoostTelemetry;
            TelemetryCoordinator.SnapshotAvailable -= OnHeatWarningTelemetry;
            TelemetryCoordinator.SnapshotAvailable -= OnGameSummaryTelemetry;
            TelemetryCoordinator.SetDemand(TelemetryDemand.GameSummary, false);
            UpdateHeatWarningDemand();
            ReleaseCpuFrequencyCap();
            TelemetryCoordinator.SetDemand(TelemetryDemand.SmartBoost, false);
            SmartBoost.Reset();
            DisposeFanTelemetry();
            ReleaseFansForExit();
            NitroController.Core.Hardware.CpuDriverRuntime.Dispose();
            DetachSessionLifecycleHooks();
            _hw.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            DisposeDisplaySettingsWatcher();
            _turboKeyWatcher.TurboKeyPressed -= OnTurboKeyPressed;
            _turboKeyWatcher.PowerSourceReceived -= OnAcerPowerSourceReceived;
            _turboKeyWatcher.HotKeyReceived -= OnAcerWmiHotKeyReceived;
            _turboKeyWatcher.Dispose();
            DisposeCompetitiveFeatures();
            _hidModeKeyWatcher.Dispose();
            _lightingDebouncer.Dispose();
            CancelPendingResumeReapply();
            _smartBoostWorker?.StopAsync(drainPending: true).GetAwaiter().GetResult();
            _energySaverWorker.StopAsync().GetAwaiter().GetResult();
            if (_coverSyncFrameHooked && _hw is ProductionHardwareService hooked)
            {
                hooked.LightingEngine.IdleStateChanged -= OnLightingEngineIdleStateChanged;
                _coverSyncFrameHooked = false;
            }
            if (_hw is IDisposable disposableHardware)
                disposableHardware.Dispose();
            GC.SuppressFinalize(this);
        }

        private void OnSmartBoostTelemetry(TelemetrySnapshot snapshot)
        {
            if (_disposed || !snapshot.IsValid || !IsEffectiveSmartBoostEnabled)
                return;

            var limits = _hw.GetThermalLimits();
            SmartBoost.ProcessTelemetry(snapshot.CpuTemp, cpuThrottleLimitC: limits.CpuLimitC);

            bool shouldDriveAutoAntiThrottle;
            lock (_fanControlGate)
            {
                shouldDriveAutoAntiThrottle = !_fanSnapshotsSubscribed
                    && IsEffectiveSmartBoostEnabled
                    && _runningFanProfile?.ControlMode == FanControlMode.Auto;
            }
            if (shouldDriveAutoAntiThrottle)
                ProcessFanCurves(snapshot.ToHardwareTelemetry());
        }

        private string GetModeTitle(byte mode) => LocalizationService.Translate(mode switch
        {
            0x00 => "Quiet",
            0x01 => "Balanced",
            0x04 => "Performance",
            0x05 => "Turbo",
            0x06 => "Eco",
            _ => "N/A"
        });
    }
}
