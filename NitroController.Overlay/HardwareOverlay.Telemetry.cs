using NitroController.Core.Services;

namespace NitroController.Overlay;

/// <summary>
/// Hands telemetry over to the window's own thread. The shared timer runs on a pool thread; painting
/// there raced with settings changes (columns, graph list, brushes, fonts) made on the UI thread.
/// </summary>
public partial class HardwareOverlay
{
    private const int SnapshotMessage = 0x8000 + 92;
    private const int TickMessage = 0x8000 + 93;

    private readonly object _pendingSnapshotGate = new();
    private TelemetrySnapshot _pendingSnapshot;
    private int _snapshotQueued, _tickQueued;

    private void OnTelemetrySnapshot(TelemetrySnapshot snapshot)
    {
        if (!_active) return;
        if (Handle == 0) { ApplyTelemetrySnapshot(snapshot); return; }
        lock (_pendingSnapshotGate) _pendingSnapshot = snapshot;
        QueueMessage(SnapshotMessage, ref _snapshotQueued);
    }

    private void QueueTick()
    {
        if (_active && Handle != 0) QueueMessage(TickMessage, ref _tickQueued);
    }

    private void QueueMessage(int message, ref int queued)
    {
        if (Interlocked.Exchange(ref queued, 1) == 0 && !PostMessage(Handle, message, 0, 0))
            Interlocked.Exchange(ref queued, 0);
    }

    private void ResetTelemetryMessages()
    {
        Interlocked.Exchange(ref _snapshotQueued, 0);
        Interlocked.Exchange(ref _tickQueued, 0);
    }

    private bool HandleTelemetryMessage(int message)
    {
        if (message is not (SnapshotMessage or TickMessage)) return false;
        try
        {
            if (message == TickMessage)
            {
                Interlocked.Exchange(ref _tickQueued, 0);
                Tick();
            }
            else
            {
                Interlocked.Exchange(ref _snapshotQueued, 0);
                TelemetrySnapshot snapshot;
                lock (_pendingSnapshotGate) snapshot = _pendingSnapshot;
                ApplyTelemetrySnapshot(snapshot);
            }
        }
        catch (Exception ex) { AppLogger.Error($"Overlay update failed: {ex}"); } // Must not end the UI thread.
        return true;
    }
}
