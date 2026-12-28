using System;

namespace NitroController.Overlay;

public enum PresentSource { Dxgi, Kernel }

public readonly record struct FrameStats(
    double Fps,
    double AvgFrameTimeMs,
    double OnePercentLowFps,
    double PointOnePercentLowFps)
{
    public static readonly FrameStats None = new(double.NaN, double.NaN, double.NaN, double.NaN);
}

/// <summary>
/// Present timestamps of the one process the overlay measures. It has no Windows dependency,
/// so the FPS and low calculations can be tested without an ETW session.
/// </summary>
public sealed class FramePresentTracker(long ticksPerSecond)
{
    // ETW delivers asynchronously: at a one-second sample cadence the completed batch
    // can be one interval old, so it expires after the next interval.
    private const int MaxSampleAgeSeconds = 2;
    private const int AverageWindowSeconds = 1;
    // One second at 60 FPS holds 60 frames, where "the slowest 1%" is only the single worst frame.
    private const int LowWindowSeconds = 10;
    private const int MinimumAverageFrames = 10;
    // A longer gap is a loading screen or a minimized game, not a frame.
    private const int MaxFrameGapSeconds = 2;
    private const double MinimumFrameMs = 0.05;
    private const int Capacity = 10_240; // 10 s at 1000 FPS

    private readonly object _gate = new();
    private readonly object _sampleGate = new();
    private readonly long[] _times = new long[Capacity];
    private readonly long[] _ordered = new long[Capacity];
    private readonly double[] _deltas = new double[Capacity];
    private volatile int _targetPid;
    private int _head;
    private int _count;
    private PresentSource _source;
    private long _lastDxgiTicks;

    /// <summary>Changing the target drops the previous process's frames at once.</summary>
    public int TargetPid
    {
        get => _targetPid;
        set
        {
            lock (_gate)
            {
                if (_targetPid == value) return;
                _targetPid = value;
                _source = PresentSource.Kernel;
                _lastDxgiTicks = 0;
                _head = _count = 0;
            }
        }
    }

    public void Record(PresentSource source, int pid, long timestamp)
    {
        if (pid == 0 || pid != _targetPid) return;
        lock (_gate)
        {
            if (pid != _targetPid) return;
            if (source == PresentSource.Dxgi)
                _lastDxgiTicks = timestamp;
            else if (_source == PresentSource.Dxgi && timestamp - _lastDxgiTicks < MaxSampleAgeSeconds * ticksPerSecond)
                return; // The kernel reports the same frame again.

            if (source != _source)
            {
                _source = source;
                _head = _count = 0;
            }
            _times[_head] = timestamp;
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
    }

    public FrameStats Sample(long now)
    {
        lock (_sampleGate)
        {
            int count;
            lock (_gate)
            {
                count = _count;
                int start = (_head - count + Capacity) % Capacity;
                int firstPart = Math.Min(count, Capacity - start);
                Array.Copy(_times, start, _ordered, 0, firstPart);
                Array.Copy(_times, 0, _ordered, firstPart, count - firstPart);
            }
            if (count < 2) return FrameStats.None;

            // Buffers of different processors can arrive slightly out of order.
            for (int i = 1; i < count; i++)
            {
                if (_ordered[i] >= _ordered[i - 1]) continue;
                Array.Sort(_ordered, 0, count);
                break;
            }

            long newest = _ordered[count - 1];
            if (now - newest > MaxSampleAgeSeconds * ticksPerSecond) return FrameStats.None;

            long averageCutoff = newest - AverageWindowSeconds * ticksPerSecond;
            long lowCutoff = newest - LowWindowSeconds * ticksPerSecond;
            int frames = 0, averageFrames = 0;
            double averageSum = 0;
            long next = newest;
            for (int i = count - 2; i >= 0; i--)
            {
                long time = _ordered[i];
                if (time < lowCutoff || next - time >= MaxFrameGapSeconds * ticksPerSecond) break;
                double ms = (next - time) * 1000.0 / ticksPerSecond;
                if (ms <= MinimumFrameMs) continue; // Same frame reported twice; keep its time in the next delta.
                if (time >= averageCutoff || averageFrames < MinimumAverageFrames)
                {
                    averageSum += ms;
                    averageFrames++;
                }
                _deltas[frames++] = ms;
                next = time;
            }
            if (averageFrames == 0) return FrameStats.None;

            var lows = ComputeInPlace(_deltas.AsSpan(0, frames));
            double averageMs = averageSum / averageFrames;
            double fps = 1000.0 / averageMs;
            // The lows cover a longer window than the average; right after a drop they must not exceed it.
            return new FrameStats(fps, averageMs,
                Math.Min(lows.OnePercentLowFps, fps), Math.Min(lows.PointOnePercentLowFps, fps));
        }
    }

    /// <summary>Average FPS plus the mean of the slowest 1% and 0.1% of frames. Sorts the span.</summary>
    internal static FrameStats ComputeInPlace(Span<double> frameTimesMs)
    {
        if (frameTimesMs.Length == 0) return FrameStats.None;
        frameTimesMs.Sort();
        double sum = 0;
        foreach (double ms in frameTimesMs) sum += ms;
        double averageMs = sum / frameTimesMs.Length;
        return new FrameStats(1000.0 / averageMs, averageMs,
            SlowestFps(frameTimesMs, 0.01), SlowestFps(frameTimesMs, 0.001));
    }

    private static double SlowestFps(ReadOnlySpan<double> sorted, double share)
    {
        int slow = Math.Clamp((int)Math.Ceiling(sorted.Length * share), 1, sorted.Length);
        double sum = 0;
        foreach (double ms in sorted[^slow..]) sum += ms;
        return 1000.0 * slow / sum;
    }
}
