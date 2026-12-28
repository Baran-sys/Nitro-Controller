namespace NitroController.Core.Input;

/// <summary>
/// Tells a new key press from its auto-repeat. Windows hides the release of a key from the app while the
/// lock screen or a UAC prompt is showing, so a key that has not repeated for a while counts as released.
/// </summary>
public struct HeldKey
{
    /// <summary>Longer than the slowest auto-repeat delay Windows offers (1 second).</summary>
    public const int MissedReleaseMs = 1500;

    private long _lastPressMs;

    public bool IsDown { get; private set; }

    /// <summary>Notes a key-down. Returns true for a new press, false for an auto-repeat.</summary>
    public bool Press(long nowMs)
    {
        bool isNew = !IsDownWithin(MissedReleaseMs, nowMs);
        IsDown = true;
        _lastPressMs = nowMs;
        return isNew;
    }

    public void Release() => IsDown = false;

    public readonly bool IsDownWithin(int limitMs, long nowMs) => IsDown && nowMs - _lastPressMs <= limitMs;
}
