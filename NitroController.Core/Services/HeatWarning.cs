namespace NitroController.Core.Services;

/// <summary>Says when the CPU has been very hot for a while, not on every short peak, and not again right after.</summary>
public sealed class HeatWarning
{
    public const int LimitC = 95;
    public const int SustainedMs = 30_000;
    public const int RepeatAfterMs = 10 * 60_000;
    /// <summary>A longer gap means sleep or paused readings, so the time before it does not count.</summary>
    private const int MaxGapMs = 15_000;

    private long? _hotSinceMs;
    private long? _lastWarningMs;
    private long _lastReadingMs;

    public bool Process(int? cpuTemp, long nowMs)
    {
        bool gap = nowMs - _lastReadingMs > MaxGapMs;
        if (cpuTemp is null) return false; // A missed reading is neither hot nor cool.
        _lastReadingMs = nowMs;
        if (cpuTemp < LimitC) { _hotSinceMs = null; return false; }
        if (_hotSinceMs is null || gap) { _hotSinceMs = nowMs; return false; }
        if (nowMs - _hotSinceMs < SustainedMs) return false;
        if (_lastWarningMs is long last && nowMs - last < RepeatAfterMs) return false;
        _lastWarningMs = nowMs;
        return true;
    }
}
