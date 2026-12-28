namespace NitroController.Overlay;

/// <summary>
/// Decides when the FPS column is visible: after three seconds of frames, and for three more
/// seconds once they stop, so a short stall does not resize the overlay back and forth.
/// </summary>
public sealed class FpsReadout
{
    private const int ShowDelayMs = 3000;
    private const int HideDelayMs = 3000;

    private long? _framesSince;
    private long? _stalledSince;
    private bool _shown;

    public void Update(int fps, long nowMs)
    {
        if (fps > 0)
        {
            _stalledSince = null;
            _framesSince ??= nowMs;
        }
        else
        {
            _framesSince = null;
            _stalledSince ??= nowMs;
        }
    }

    public bool IsVisible(long nowMs)
    {
        if (_framesSince is long frames)
            _shown |= nowMs - frames >= ShowDelayMs;
        else
            _shown &= _stalledSince is long stalled && nowMs - stalled < HideDelayMs;
        return _shown;
    }

    public void Reset()
    {
        _framesSince = _stalledSince = null;
        _shown = false;
    }
}
