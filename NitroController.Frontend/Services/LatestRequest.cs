using System;
using System.Threading;
using System.Threading.Tasks;

namespace NitroController.Frontend.Services;

/// <summary>
/// Runs slow requests one at a time and keeps only the newest: requests overtaken while waiting are
/// skipped, and an overtaken one that already ran must not touch the screen.
/// </summary>
internal sealed class LatestRequest
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _newest;
    private int _pending;

    public bool IsBusy => Volatile.Read(ref _pending) != 0;

    /// <summary>Changes with every request; tells a reader whether its answer is already out of date.</summary>
    public int Version => Volatile.Read(ref _newest);

    public async Task<(bool IsNewest, T? Result)> RunAsync<T>(Func<T> work)
    {
        int id = Interlocked.Increment(ref _newest);
        Interlocked.Increment(ref _pending);
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (id != Version) return (false, default);
                T result = await Task.Run(work).ConfigureAwait(false);
                return (id == Version, result);
            }
            finally { _gate.Release(); }
        }
        finally { Interlocked.Decrement(ref _pending); }
    }
}
