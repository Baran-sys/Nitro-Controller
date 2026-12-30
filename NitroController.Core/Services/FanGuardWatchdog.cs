using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NitroController.Helpers;

namespace NitroController.Core.Services;

/// <summary>The part of a child process the host needs, so tests can run without starting one.</summary>
internal interface IFanGuardChild : IDisposable
{
    int Id { get; }
    bool HasExited { get; }
    void Kill();
}

internal sealed class FanGuardChildProcess(Process process) : IFanGuardChild
{
    public int Id => process.Id;
    public bool HasExited => process.HasExited;
    public void Kill() => process.Kill();
    public void Dispose() => process.Dispose();

    /// <summary>Prefers a watchdog that outlives a forced end of this process and everything it started.</summary>
    public static IFanGuardChild? StartIndependent(string exe, string arguments) =>
        FirstStarted(exe, arguments, FanGuardTaskLauncher.Start, Start);

    internal static IFanGuardChild? FirstStarted(string exe, string arguments, params Func<string, string, IFanGuardChild?>[] ways)
    {
        foreach (var way in ways)
        {
            if (way(exe, arguments) is { } child)
                return child;
        }
        return null;
    }

    private static IFanGuardChild? Start(string exe, string arguments)
    {
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        return process is null ? null : new FanGuardChildProcess(process);
    }
}

/// <summary>
/// Tells whether the fan loop still completes its passes. Checked once per heartbeat without taking a lock, because
/// a hung hardware call may hold every lock of the fan loop.
/// </summary>
public sealed class FanLoopProgressMonitor
{
    /// <summary>Well above the slowest polling interval (5 s) plus the retries of a busy EC.</summary>
    internal const long StallMs = 30_000;
    // The heartbeat asks every second. A longer gap means this process was frozen as well, for example by sleep.
    internal const long MaxCheckGapMs = 5_000;

    private long _passes;
    private long _seenPasses;
    private long _progressAtMs;
    private long? _lastCheckMs;
    private int _stalled;

    public void ReportPass() => Interlocked.Increment(ref _passes);

    /// <summary>True once after a stall was reported.</summary>
    public bool TakeStalled() => Interlocked.Exchange(ref _stalled, 0) != 0;

    /// <param name="expected">False while no pass is due: no fan demand, sleep or calibration.</param>
    /// <param name="nowMs">Current time in milliseconds.</param>
    public bool IsProgressing(bool expected, long nowMs)
    {
        long passes = Interlocked.Read(ref _passes);
        if (!expected || passes != _seenPasses || _lastCheckMs is not long last || nowMs - last > MaxCheckGapMs)
        {
            _seenPasses = passes;
            _progressAtMs = nowMs;
        }
        _lastCheckMs = nowMs;
        if (nowMs - _progressAtMs < StallMs)
            return true;
        Volatile.Write(ref _stalled, 1);
        return false;
    }
}

/// <summary>
/// Out-of-process FanGuard watchdog:
/// - The main Nitro-Controller process runs <see cref="FanGuardHost"/> and sends a named-pipe heartbeat every 1s.
/// - A lightweight child instance (`NitroController.exe --fanguard &lt;parentPid&gt; &lt;pipeName&gt;`) runs
///   <see cref="FanGuardClient.Run"/> and restores EC fans to Auto if the parent crashes or misses
///   heartbeats for 5 seconds.
/// - Normal shutdown cancels the heartbeat loop, waits for it to finish, then sends "BYE".
/// - Sleep/Modern Standby sends "PAUSE" / "RESUME" so S0ix suspension does not falsely trigger recovery.
/// - "SAFE 1" / "SAFE 0" with every heartbeat tells the child the parent's current Anti-Cheat Safe Mode, which can
///   change after the child was started and decides whether the recovery may use the kernel driver.
/// </summary>
public sealed class FanGuardHost : IDisposable
{
    public const string PipePrefix = "PreySense_FanGuard_";
    private const int HeartbeatIntervalMs = 1000;
    private const int FastRespawns = 3;
    private const int StableConnectionMs = 60_000;

    private readonly string _pipeName;
    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private NamedPipeServerStream? _server;
    private IFanGuardChild? _childProcess;
    private Task? _heartbeatTask;
    private string? _executablePath;
    private int _respawnCount;
    private bool _wanted;
    // Changes with every start and stop, so a respawn that was scheduled before does nothing.
    private int _generation;
    private volatile bool _sleeping;
    private bool _disposed;

    internal Func<string, string, IFanGuardChild?> StartProcess { get; set; } = FanGuardChildProcess.StartIndependent;
    // A cold start at logon can take far longer than the usual second.
    internal int ConnectTimeoutMs { get; set; } = 30_000;
    // Retry quickly at first, then keep trying at a rate that costs nothing.
    internal Func<int, int> RespawnDelayMs { get; set; } = attempt => attempt <= FastRespawns ? 1500 : 300_000;

    /// <summary>
    /// Asked before every heartbeat. While it returns false no heartbeat is sent, so the child returns the fans to Auto.
    /// </summary>
    public Func<bool>? IsFanLoopAlive { get; set; }

    public string PipeName => _pipeName;
    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
                return !_disposed && IsChildAliveLocked();
        }
    }

    internal bool HasPipe { get { lock (_lifecycleLock) return _server is not null; } }

    private bool IsChildAliveLocked()
    {
        try { return _childProcess is { HasExited: false }; }
        catch (Exception ignored) { AppLogger.Ignored(ignored); return false; }
    }

    public FanGuardHost(int? ownerPid = null)
    {
        _pipeName = $"{PipePrefix}{ownerPid ?? Environment.ProcessId}";
        NitroController.Core.Hardware.HardwareSecurityPolicy.AntiCheatSafeModeChanged += OnSafeModeChanged;
    }

    public bool TryStart(string? executablePath = null)
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return false;
            if (IsChildAliveLocked())
                return true;

            string? exe = executablePath ?? _executablePath ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;

            // Never spawn watchdog child processes from dotnet test / testhost.
            string fileName = Path.GetFileNameWithoutExtension(exe);
            if (fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("vstest", StringComparison.OrdinalIgnoreCase))
                return false;

            _executablePath = exe;
            _wanted = true;
            // A pipe whose child is gone protects nothing.
            try { _cts?.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            CleanupChildLocked();
            if (StartChildLocked(exe))
                return true;
            ScheduleRespawnLocked();
            return false;
        }
    }

    private bool StartChildLocked(string exe)
    {
        _generation++;
        try
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _server = CreatePipe(_pipeName);
            _childProcess = StartProcess(exe, $"--fanguard {Environment.ProcessId} {_pipeName}");

            if (_childProcess is null)
            {
                CleanupChildLocked();
                return false;
            }

            var token = _cts.Token;
            var server = _server;
            var child = _childProcess;
            _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(server, child, token));
            AppLogger.Log($"[FanGuard] Started watchdog child PID {_childProcess.Id} on pipe {_pipeName}.");
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Could not start watchdog: {ex.Message}");
            CleanupChildLocked();
            return false;
        }
    }

    /// <summary>Windows can hold the pipe of the previous child for a moment after it was closed.</summary>
    private static NamedPipeServerStream CreatePipe(string name)
    {
        const int maxAttempts = 10;
        for (int attempt = 1; ; attempt++)
        {
            try { return new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous); }
            catch (IOException) when (attempt < maxAttempts) { Thread.Sleep(20); }
        }
    }

    // Do not leave the child on the old value until the next heartbeat; the parent may be killed before that.
    private void OnSafeModeChanged(bool enabled) => TryWriteControlLineSync(enabled ? "SAFE 1\n" : "SAFE 0\n");

    public void NotifySleep()
    {
        _sleeping = true;
        TryWriteControlLineSync("PAUSE\n");
    }

    public void NotifyResume()
    {
        _sleeping = false;
        TryWriteControlLineSync("RESUME\n");
    }

    private async Task<bool> WaitForChildAsync(NamedPipeServerStream server, IFanGuardChild child, CancellationToken ct)
    {
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(ConnectTimeoutMs);
        Task connect = server.WaitForConnectionAsync(connectCts.Token);
        try
        {
            while (await Task.WhenAny(connect, Task.Delay(500, ct)).ConfigureAwait(false) != connect)
            {
                ct.ThrowIfCancellationRequested();
                if (child.HasExited && !connect.IsCompleted)
                    connectCts.Cancel();
            }
            await connect.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task HeartbeatLoopAsync(NamedPipeServerStream server, IFanGuardChild child, CancellationToken ct)
    {
        bool unexpectedDisconnect = false;
        long? connectedAt = null;
        bool stallLogged = false;
        try
        {
            if (await WaitForChildAsync(server, child, ct).ConfigureAwait(false))
            {
                connectedAt = Environment.TickCount64;
                // A PAUSE sent before the child connected was lost.
                if (_sleeping)
                    TryWriteControlLineSync("PAUSE\n");
            }
            else
            {
                unexpectedDisconnect = true;
            }

            byte[] pingSafeOff = Encoding.ASCII.GetBytes("SAFE 0\nPING\n");
            byte[] pingSafeOn = Encoding.ASCII.GetBytes("SAFE 1\nPING\n");
            while (connectedAt.HasValue && !ct.IsCancellationRequested && server.IsConnected)
            {
                bool alive = _sleeping || IsFanLoopAlive?.Invoke() != false;
                if (!alive && !stallLogged)
                    AppLogger.Log("[FanGuard] The fan loop makes no progress; heartbeat stopped so the watchdog returns the fans to Auto.");
                stallLogged = !alive;
                if (!_sleeping && alive)
                {
                    await _writeLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        // A PING behind a PAUSE would wake the child again.
                        if (!_sleeping && !ct.IsCancellationRequested && server.IsConnected)
                        {
                            byte[] ping = NitroController.Core.Hardware.HardwareSecurityPolicy.IsAntiCheatSafeMode ? pingSafeOn : pingSafeOff;
                            await server.WriteAsync(ping, ct).ConfigureAwait(false);
                            await server.FlushAsync(ct).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        _writeLock.Release();
                    }
                }
                await Task.Delay(HeartbeatIntervalMs, ct).ConfigureAwait(false);
            }
            if (!ct.IsCancellationRequested && !server.IsConnected)
                unexpectedDisconnect = true;
        }
        catch (OperationCanceledException) { }
        catch (IOException)
        {
            if (!ct.IsCancellationRequested) unexpectedDisconnect = true;
        }
        catch (ObjectDisposedException)
        {
            if (!ct.IsCancellationRequested) unexpectedDisconnect = true;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Heartbeat loop ended: {ex.Message}");
            if (!ct.IsCancellationRequested) unexpectedDisconnect = true;
        }

        if (unexpectedDisconnect)
            RespawnAfterLoss(server, connectedAt);
    }

    private void RespawnAfterLoss(NamedPipeServerStream server, long? connectedAt)
    {
        lock (_lifecycleLock)
        {
            if (_disposed || !_wanted || !ReferenceEquals(_server, server))
                return;
            if (connectedAt is long since && Environment.TickCount64 - since >= StableConnectionMs)
                _respawnCount = 0;
            // A child that never connected would take the pipe of its successor. One that did connect may be
            // returning the fans to Auto right now, so it is left alone.
            if (connectedAt is null)
                KillChildLocked();
            CleanupChildLocked();
            ScheduleRespawnLocked();
        }
    }

    private void ScheduleRespawnLocked()
    {
        int attempt = ++_respawnCount;
        int generation = _generation;
        int delayMs = RespawnDelayMs(attempt);
        AppLogger.Log($"[FanGuard] No watchdog child is running; starting a new one in {delayMs / 1000.0:0.#}s (attempt {attempt}).");
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                lock (_lifecycleLock)
                {
                    if (_disposed || !_wanted || generation != _generation) return;
                    if (!StartChildLocked(_executablePath!))
                        ScheduleRespawnLocked();
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        });
    }

    private void KillChildLocked()
    {
        if (!IsChildAliveLocked()) return;
        try { _childProcess!.Kill(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private void TryWriteControlLineSync(string line)
    {
        NamedPipeServerStream? server;
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            server = _server;
        }
        if (server is null || !server.IsConnected) return;

        if (!_writeLock.Wait(250)) return;
        try
        {
            if (server.IsConnected)
            {
                byte[] bytes = Encoding.ASCII.GetBytes(line);
                server.Write(bytes, 0, bytes.Length);
                server.Flush();
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Stops the watchdog child process cleanly without disposing the host,
    /// allowing <see cref="TryStart"/> to relaunch it later if custom fan control resumes.
    /// </summary>
    public void Stop()
    {
        StopChildCore(disposing: false);
    }

    /// <summary>
    /// Ends the host without BYE, so the child returns the fans to Auto. For an exit whose own fan release failed;
    /// call it after this process has closed its driver.
    /// </summary>
    public void Abandon() => StopChildCore(disposing: true, dismiss: false);

    private void StopChildCore(bool disposing, bool dismiss = true)
    {
        Task? loop;
        NamedPipeServerStream? server;
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            if (disposing) _disposed = true;
            _wanted = false;
            _generation++;
            loop = _heartbeatTask;
            server = _server;
            cts = _cts;
            _heartbeatTask = null;
            _cts = null;
            _respawnCount = 0;
        }

        // Cancel the heartbeat loop FIRST so PING can never interleave with BYE.
        try { cts?.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        try { loop?.Wait(TimeSpan.FromMilliseconds(500)); } catch (Exception ignored) { AppLogger.Ignored(ignored); }

        // Now send BYE exclusively under _writeLock while pipe is still open.
        if (server is not null && dismiss)
        {
            bool locked = false;
            try
            {
                locked = _writeLock.Wait(300);
                if (server.IsConnected)
                {
                    byte[] bye = Encoding.ASCII.GetBytes("BYE\n");
                    server.Write(bye, 0, bye.Length);
                    server.Flush();
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            finally
            {
                if (locked) _writeLock.Release();
            }
        }

        try { cts?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        lock (_lifecycleLock)
        {
            // A child still on its way to the pipe cannot hear BYE and would reset the fans later.
            if (dismiss && server is { IsConnected: false })
                KillChildLocked();
            CleanupChildLocked();
        }
    }

    private void CleanupChildLocked()
    {
        try { _server?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        _server = null;
        try { _childProcess?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
        _childProcess = null;
    }

    public void Dispose()
    {
        // Harmless after Abandon: the core does nothing once disposed.
        NitroController.Core.Hardware.HardwareSecurityPolicy.AntiCheatSafeModeChanged -= OnSafeModeChanged;
        StopChildCore(disposing: true);
        try { _writeLock.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }
}

public static class FanGuardClient
{
    public const int DefaultHeartbeatTimeoutMs = 5000;

    /// <summary>
    /// Runs the watchdog loop until either "BYE" is received (clean exit) or heartbeat/parent fails
    /// (invokes <paramref name="restoreFansToAuto"/>).
    /// Supports "PAUSE" / "RESUME" messages so system sleep/Modern Standby does not cause false fan resets.
    /// </summary>
    public static bool Run(
        int parentPid,
        string pipeName,
        Action restoreFansToAuto,
        int heartbeatTimeoutMs = DefaultHeartbeatTimeoutMs,
        Action<bool>? applySafeMode = null)
    {
        bool? parentSafeMode = null;
        bool gracefulBye = false;
        bool pausedForSleep = false;
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In, PipeOptions.Asynchronous);
            client.Connect(Math.Min(heartbeatTimeoutMs, 5000));
            using var reader = new StreamReader(client, Encoding.ASCII);

            Task<string?>? pendingRead = null;
            while (true)
            {
                if (!IsParentAlive(parentPid))
                    break;

                pendingRead ??= reader.ReadLineAsync();
                int waitMs = pausedForSleep ? 2000 : heartbeatTimeoutMs;
                if (!pendingRead.Wait(waitMs))
                {
                    if (pausedForSleep)
                        continue; // Keep checking IsParentAlive while system is suspended.
                    break; // Lease expired: parent hung or crashed.
                }

                string? line = pendingRead.Result;
                pendingRead = null;
                if (line is null)
                    break; // Pipe closed unexpectedly.

                string cmd = line.Trim();
                if (string.Equals(cmd, "BYE", StringComparison.OrdinalIgnoreCase))
                {
                    gracefulBye = true;
                    break;
                }
                if (cmd.StartsWith("SAFE ", StringComparison.OrdinalIgnoreCase))
                {
                    parentSafeMode = cmd.EndsWith('1');
                    continue;
                }
                if (string.Equals(cmd, "PAUSE", StringComparison.OrdinalIgnoreCase))
                {
                    pausedForSleep = true;
                    continue;
                }
                if (string.Equals(cmd, "RESUME", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cmd, "PING", StringComparison.OrdinalIgnoreCase))
                {
                    pausedForSleep = false;
                }
            }
        }
        catch
        {
            // Any pipe error before BYE indicates abnormal termination.
        }

        if (!gracefulBye)
        {
            if (parentSafeMode is bool safeMode)
            {
                try { applySafeMode?.Invoke(safeMode); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
            try { restoreFansToAuto(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return true; // Recovery triggered.
        }

        return false; // Graceful exit, no recovery needed.
    }

    // The EC can ignore writes for most of a second. Kept short, so a restarted app does not lose fans it took back.
    private static readonly int[] ReleaseRetryWaitsMs = [100, 200, 400, 800];

    /// <summary>
    /// Nobody is left to try again after the watchdog, so a release that fails is repeated.
    /// The WMI reset follows each try: on hardware without Direct-EC it is the one that counts.
    /// </summary>
    internal static bool ReleaseWithRetries(Func<bool> releaseDirectEc, Action resetWmi, Action<int> wait)
    {
        for (int attempt = 0; ; attempt++)
        {
            bool released = releaseDirectEc();
            resetWmi();
            if (released || attempt == ReleaseRetryWaitsMs.Length)
                return released;
            wait(ReleaseRetryWaitsMs[attempt]);
        }
    }

    public static void RestoreSystemFansToAuto()
    {
        if (!ReleaseWithRetries(TryReleaseDirectEc, ResetWmiFans, Thread.Sleep))
            AppLogger.Error("[FanGuard] The Direct-EC fans could not be verified back in Auto.");
    }

    /// <summary>Returns false if a Direct-EC override may still be held.</summary>
    private static bool TryReleaseDirectEc()
    {
        bool released = true;
        // 1. Release any latched Compal Direct-EC override (INIT=0 / DirectOverrideBit=1) first,
        // because Compal ENE 8051 EC firmware ignores WMI SetFanBehavior(0) while INIT=0 is latched.
        try
        {
            var candidate = NitroController.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile(
                NitroController.Core.Hardware.AcerModel.ProductName,
                NitroController.Core.Hardware.AcerModel.BaseBoardProduct,
                NitroController.Core.Hardware.AcerModel.EcVersion);
            if (candidate is not null)
            {
                var mmio = NitroController.Core.Hardware.CpuDriverRuntime.DirectEcMmioBackend;
                if (mmio is not null)
                {
                    var qual = NitroController.Core.Hardware.CompalDirectEcFanController.TryCreate(
                        mmio,
                        NitroController.Core.Hardware.AcerModel.ProductName,
                        NitroController.Core.Hardware.AcerModel.BaseBoardProduct,
                        NitroController.Core.Hardware.AcerModel.EcVersion,
                        out var ecCtrl,
                        allowUnverifiedCandidateForQualification: true);
                    using (ecCtrl)
                    {
                        released = qual.Qualified && ecCtrl is not null;
                        if (qual.Qualified && ecCtrl is not null && ecCtrl.IsHardwareOverrideEngaged())
                        {
                            released = ecCtrl.RestoreAuto();
                            AppLogger.Log($"[FanGuard] Parent lost; Compal Direct-EC override detected and {(released ? "released to EC Auto" : "release failed")}.");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Direct-EC fan restore attempt failed: {ex.Message}");
            return false;
        }
        return released;
    }

    private static void ResetWmiFans()
    {
        // 2. Always restore Acer WMI fan behavior to Auto as well.
        try
        {
            using var wmi = new WmiController();
            wmi.SetFanBehavior(0);
            AppLogger.Log("[FanGuard] Parent lost; restored Acer EC fans to Auto (SetFanBehavior(0)).");
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] WMI fan restore failed: {ex.Message}");
        }
    }

    private static bool IsParentAlive(int parentPid)
    {
        if (parentPid <= 0) return true; // Unit-test sentinel.
        try
        {
            using var proc = Process.GetProcessById(parentPid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
