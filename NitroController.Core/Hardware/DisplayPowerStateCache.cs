using System;

namespace NitroController.Helpers;

/// <summary>
/// Short-TTL cache for Windows PnP display device power state queries so high-frequency
/// callers never trigger repeated SetupDi/CfgMgr lookups or wake a sleeping dGPU.
/// </summary>
internal sealed class DisplayPowerStateCache(Func<string, int?> query, TimeProvider? time = null, TimeSpan? ttl = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _ttl = ttl ?? TimeSpan.FromSeconds(1);
    private readonly object _gate = new();
    private string? _hardwareId;
    private int? _state;
    private long _sampleStarted;

    internal int? Read(string hardwareId)
    {
        lock (_gate)
        {
            long now = _time.GetTimestamp();
            if (string.Equals(_hardwareId, hardwareId, StringComparison.OrdinalIgnoreCase)
                && _time.GetElapsedTime(_sampleStarted, now) < _ttl)
                return _state;

            _state = query(hardwareId);
            _hardwareId = hardwareId;
            _sampleStarted = now;
            return _state;
        }
    }

    internal void Invalidate()
    {
        lock (_gate)
        {
            _hardwareId = null;
            _state = null;
            _sampleStarted = 0;
        }
    }
}
