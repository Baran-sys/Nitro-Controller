using CommunityToolkit.Mvvm.ComponentModel;
using NitroController.Core.Hardware;
using System.Threading.Tasks;

namespace NitroController.Frontend.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProchotActivationLabel))]
    [NotifyPropertyChangedFor(nameof(TjMaxLabel))]
    private int? _prochotOffsetCelsius;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProchotActivationLabel))]
    [NotifyPropertyChangedFor(nameof(TjMaxLabel))]
    private int? _tjMaxCelsius;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProchotOffset))]
    private bool _isProchotOffsetEnabled;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProchotOffset))]
    [NotifyPropertyChangedFor(nameof(CanToggleProchotOffset))]
    [NotifyPropertyChangedFor(nameof(ProchotActivationLabel))]
    private bool _isProchotOffsetLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProchotOffset))]
    [NotifyPropertyChangedFor(nameof(CanToggleProchotOffset))]
    private bool _isProchotOffsetAvailable;

    /// <summary>The driver can read the offset but refuses to change it, as the bundled PawnIO module does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProchotOffset))]
    [NotifyPropertyChangedFor(nameof(CanToggleProchotOffset))]
    [NotifyPropertyChangedFor(nameof(ProchotActivationLabel))]
    private bool _isProchotOffsetReadOnly;

    public bool CanToggleProchotOffset => IsProchotOffsetAvailable && !IsProchotOffsetLocked && !IsProchotOffsetReadOnly;
    public bool CanEditProchotOffset => CanToggleProchotOffset && IsProchotOffsetEnabled;

    public string ProchotActivationLabel
    {
        get
        {
            string label = ResolveTjMaxCelsius() is int tjMaxCelsius && TuningEditorProchotOffset is int offsetCelsius
                ? $"PROCHOT {tjMaxCelsius - offsetCelsius}°C"
                : "PROCHOT N/A";
            if (IsProchotOffsetLocked) return $"{label} - {Services.LocalizationService.Translate("Locked")}";
            return IsProchotOffsetReadOnly ? $"{label} - {Services.LocalizationService.Translate("Read only")}" : label;
        }
    }

    public string TjMaxLabel =>
        ResolveTjMaxCelsius() is int tjMaxCelsius ? $"Tj-Max {tjMaxCelsius}°C" : string.Empty;

    private int? ResolveTjMaxCelsius() =>
        TjMaxCelsius ?? TuningStore.GetCurrent().Tuning.FactoryTjMaxCelsius;

    internal void UpdateProchotLockState(CpuProchotController.Snapshot? snapshot, bool readOnly = false)
    {
        IsProchotOffsetReadOnly = snapshot.HasValue && readOnly;
        IsProchotOffsetAvailable = snapshot.HasValue;
        IsProchotOffsetLocked = snapshot?.Locked == true;
        TjMaxCelsius = snapshot?.TjMaxCelsius ?? TuningStore.GetCurrent().Tuning.FactoryTjMaxCelsius;
        if (!CanToggleProchotOffset) IsProchotOffsetEnabled = false;
        OnPropertyChanged(nameof(ProchotActivationLabel));
        OnPropertyChanged(nameof(TjMaxLabel));
    }

    internal async Task RefreshProchotLockStateAsync()
    {
        if (CpuVendorHelper.IsAmd)
        {
            if (!_disposed) UpdateProchotLockState(null);
            return;
        }

        var (snapshot, readOnly) = await Task.Run(() =>
        {
            var backend = CpuDriverRuntime.Backend;
            if (backend is null) return ((CpuProchotController.Snapshot?)null, false);
            var controller = new CpuProchotController(backend);
            return (controller.Read(), !controller.IsWritable);
        });
        if (!_disposed)
        {
            bool autoEnabled = false;
            if (snapshot is { } value)
            {
                TuningStore.Update(cfg =>
                {
                    bool firstDiscovery = !value.Locked && !readOnly
                        && cfg.Tuning.FactoryProchotOffsetCelsius is null
                        && cfg.Tuning.ProchotOffsetCelsius is null
                        && !cfg.Tuning.ApplyProchotOffset;
                    cfg.Tuning.FactoryProchotOffsetLocked = value.Locked;
                    cfg.Tuning.FactoryProchotOffsetCelsius ??= value.OffsetCelsius;
                    cfg.Tuning.FactoryTjMaxCelsius ??= value.TjMaxCelsius;
                    if (firstDiscovery)
                    {
                        cfg.Tuning.ProchotOffsetCelsius = value.OffsetCelsius;
                        cfg.Tuning.ApplyProchotOffset = true;
                        autoEnabled = true;
                    }
                });
            }
            UpdateProchotLockState(snapshot, readOnly);
            if (autoEnabled && snapshot is { Locked: false } unlocked)
            {
                ProchotOffsetCelsius = unlocked.OffsetCelsius;
                IsProchotOffsetEnabled = true;
            }
        }
    }
}
