using System.Diagnostics;

namespace NitroController.Tests;

/// <summary>Waits for a result instead of a fixed time: a busy build machine can take seconds for what is instant on a laptop.</summary>
internal static class Eventually
{
    /// <summary>Returns as soon as the condition holds, or after the limit; the caller's own assert then explains the failure.</summary>
    public static async Task WaitAsync(Func<bool> condition, int limitMs = 15000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < limitMs)
            await Task.Delay(10);
    }
}
