namespace NitroController.Core.Services;

/// <summary>Averages are weighted by time. A value that was never read is null.</summary>
public sealed record GameSummaryResult(string Game, DateTime EndedAt, int Seconds,
    int? CpuAverageC, int? CpuMaximumC, int? GpuAverageC, int? GpuMaximumC, int? CpuAverageWatts, int? GpuAverageWatts);

/// <summary>Collects temperatures and power while a game runs. Sleep and other gaps between readings are left out.</summary>
public sealed class GameSummaryRecorder
{
    public const int MinSeconds = 60;
    private const int MaxGapMs = 15_000;
    private const int MaxPauseMs = 10 * 60_000;
    private readonly object _gate = new();
    private string? _game;
    private long? _lastMs, _pausedMs;
    private long _playedMs;
    private readonly Series _cpuTemp = new(), _gpuTemp = new(), _cpuPower = new(), _gpuPower = new();

    public void Begin(string game, long nowMs)
    {
        lock (_gate)
        {
            bool sameRun = _game == game && (_pausedMs is not long paused || nowMs - paused <= MaxPauseMs);
            _pausedMs = null;
            if (sameRun) return; // Reported again after waking up or saving the games.
            _game = game;
            _lastMs = null;
            _playedMs = 0;
            foreach (var series in new[] { _cpuTemp, _gpuTemp, _cpuPower, _gpuPower }) series.Clear();
        }
    }

    /// <summary>Nobody watches the game for now. It continues if the same game is reported again soon.</summary>
    public void Pause(long nowMs)
    {
        lock (_gate)
        {
            _pausedMs ??= nowMs;
            _lastMs = null;
        }
    }

    public void Add(double? cpuTemp, double? gpuTemp, double? cpuWatts, double? gpuWatts, long nowMs)
    {
        lock (_gate)
        {
            if (_game is null || _pausedMs is not null) return;
            long step = _lastMs is long last ? nowMs - last : 0;
            _lastMs = nowMs;
            if (step is <= 0 or > MaxGapMs) return;
            _playedMs += step;
            _cpuTemp.Add(cpuTemp, step);
            _gpuTemp.Add(gpuTemp, step);
            _cpuPower.Add(cpuWatts, step);
            _gpuPower.Add(gpuWatts, step);
        }
    }

    /// <summary>Null for a game that ran for less than a minute.</summary>
    public GameSummaryResult? End(DateTime endedAt)
    {
        lock (_gate)
        {
            string? game = _game;
            _game = null;
            _pausedMs = null;
            if (game is null || _playedMs < MinSeconds * 1000) return null;
            return new(game, endedAt, (int)(_playedMs / 1000), _cpuTemp.Average, _cpuTemp.Maximum,
                _gpuTemp.Average, _gpuTemp.Maximum, _cpuPower.Average, _gpuPower.Average);
        }
    }

    private sealed class Series
    {
        private double _sum, _time, _maximum;
        public int? Average => _time > 0 ? (int)Math.Round(_sum / _time) : null;
        public int? Maximum => _time > 0 ? (int)Math.Round(_maximum) : null;
        public void Clear() => _sum = _time = _maximum = 0;
        public void Add(double? value, long ms)
        {
            if (value is not > 0 || !double.IsFinite(value.Value)) return; // 0 is a sleeping GPU or a failed reading.
            _sum += value.Value * ms;
            _time += ms;
            _maximum = Math.Max(_maximum, value.Value);
        }
    }
}
