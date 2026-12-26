using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NitroController.Helpers;

namespace NitroController.Core.Services;

/// <summary>
/// Out-of-process FanGuard watchdog:
/// - The main Nitro-Controller process runs <see cref="FanGuardHost"/> and sends a named-pipe heartbeat every 1s.
/// - A lightweight child instance (`NitroController.exe --fanguard &lt;parentPid&gt; &lt;pipeName&gt;`) runs
///   <see cref="FanGuardClient.Run"/> and restores EC fans to Auto if the parent crashes or misses
///   heartbeats for 5 seconds.
/// - Normal shutdown cancels the heartbeat loop, waits for it to finish, then sends "BYE".
/// - Sleep/Modern Standby sends "PAUSE" / "RESUME" so S0ix suspension does not falsely trigger recovery.
/// </summary>
public sealed class FanGuardHost : IDisposable
{
    public const string PipePrefix = "PreySense_FanGuard_";
    private const int HeartbeatIntervalMs = 1000;
    private const int MaxRespawns = 3;

    private readonly string _pipeName;
    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private NamedPipeServerStream? _server;
    private Process? _childProcess;
    private Task? _heartbeatTask;
    private string? _executablePath;
    private int _respawnCount;
    private volatile bool _sleeping;
    private bool _disposed;

    public string PipeName => _pipeName;
    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
                return !_disposed && _childProcess is { HasExited: false };
        }
    }

    public FanGuardHost(int? ownerPid = null)
    {
        _pipeName = $"{PipePrefix}{ownerPid ?? Environment.ProcessId}";
    }

    public bool TryStart(string? executablePath = null)
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return false;
            if (_server is not null || _childProcess is { HasExited: false })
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
            return StartChildLocked(exe);
        }
    }

    private bool StartChildLocked(string exe)
    {
        try
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _server = new NamedPipeServerStream(_pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _childProcess = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"--fanguard {Environment.ProcessId} {_pipeName}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            if (_childProcess is null)
            {
                CleanupChildLocked();
                return false;
            }

            var token = _cts.Token;
            var server = _server;
            _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(server, token));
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

    private async Task HeartbeatLoopAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        bool unexpectedDisconnect = false;
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(5));
            await server.WaitForConnectionAsync(connectCts.Token).ConfigureAwait(false);

            byte[] ping = Encoding.ASCII.GetBytes("PING\n");
            while (!ct.IsCancellationRequested && server.IsConnected)
            {
                if (!_sleeping)
                {
                    await _writeLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (!ct.IsCancellationRequested && server.IsConnected)
                        {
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
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Heartbeat loop ended: {ex.Message}");
            if (!ct.IsCancellationRequested) unexpectedDisconnect = true;
        }

        if (unexpectedDisconnect && !_disposed)
            TryRespawnAfterUnexpectedExit();
    }

    private void TryRespawnAfterUnexpectedExit()
    {
        string? exe;
        lock (_lifecycleLock)
        {
            if (_disposed || _respawnCount >= MaxRespawns || string.IsNullOrWhiteSpace(_executablePath))
                return;
            _respawnCount++;
            exe = _executablePath;
            CleanupChildLocked();
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500).ConfigureAwait(false);
                lock (_lifecycleLock)
                {
                    if (_disposed || _server is not null) return;
                    AppLogger.Log($"[FanGuard] Watchdog child exited unexpectedly; respawning (attempt {_respawnCount}/{MaxRespawns}).");
                    StartChildLocked(exe!);
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        });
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

    private void StopChildCore(bool disposing)
    {
        Task? loop;
        NamedPipeServerStream? server;
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            if (disposing) _disposed = true;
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
        if (server is not null)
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
        int heartbeatTimeoutMs = DefaultHeartbeatTimeoutMs)
    {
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
            try { restoreFansToAuto(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return true; // Recovery triggered.
        }

        return false; // Graceful exit, no recovery needed.
    }

    public static void RestoreSystemFansToAuto()
    {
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
                        if (qual.Qualified && ecCtrl is not null && ecCtrl.IsHardwareOverrideEngaged())
                        {
                            bool ok = ecCtrl.RestoreAuto();
                            AppLogger.Log($"[FanGuard] Parent lost; Compal Direct-EC override detected and {(ok ? "released to EC Auto" : "release attempted")}.");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Direct-EC fan restore attempt failed: {ex.Message}");
        }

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
