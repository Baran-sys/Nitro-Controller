using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PreySense.Helpers;

namespace PreySense.Core.Services;

/// <summary>
/// Out-of-process FanGuard watchdog:
/// - The main PreySense process runs <see cref="FanGuardHost"/> and sends a named-pipe heartbeat every 1s.
/// - A lightweight child instance (`PreySense.exe --fanguard &lt;parentPid&gt; &lt;pipeName&gt;`) runs
///   <see cref="FanGuardClient.Run"/> and restores EC fans to Auto if the parent crashes or misses
///   heartbeats for 5 seconds. Normal shutdown sends "BYE" so the watchdog exits without touching fans.
/// </summary>
public sealed class FanGuardHost : IDisposable
{
    public const string PipePrefix = "PreySense_FanGuard_";
    private const int HeartbeatIntervalMs = 1000;

    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeServerStream? _server;
    private Process? _childProcess;
    private Task? _heartbeatTask;
    private bool _disposed;

    public string PipeName => _pipeName;
    public bool IsRunning => _childProcess is { HasExited: false };

    public FanGuardHost(int? ownerPid = null)
    {
        _pipeName = $"{PipePrefix}{ownerPid ?? Environment.ProcessId}";
    }

    public bool TryStart(string? executablePath = null)
    {
        if (_disposed) return false;
        string? exe = executablePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;

        // Never spawn watchdog child processes from dotnet test / testhost.
        string fileName = Path.GetFileNameWithoutExtension(exe);
        if (fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("vstest", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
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
                _server.Dispose();
                _server = null;
                return false;
            }

            _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_cts.Token));
            AppLogger.Log($"[FanGuard] Started watchdog child PID {_childProcess.Id} on pipe {_pipeName}.");
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Could not start watchdog: {ex.Message}");
            CleanupResources();
            return false;
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        if (_server is null) return;
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(5));
            await _server.WaitForConnectionAsync(connectCts.Token).ConfigureAwait(false);

            byte[] ping = Encoding.ASCII.GetBytes("PING\n");
            while (!ct.IsCancellationRequested && _server.IsConnected)
            {
                await _server.WriteAsync(ping, ct).ConfigureAwait(false);
                await _server.FlushAsync(ct).ConfigureAwait(false);
                await Task.Delay(HeartbeatIntervalMs, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (Exception ex)
        {
            AppLogger.Log($"[FanGuard] Heartbeat loop ended: {ex.Message}");
        }
    }

    public void SendGracefulShutdown()
    {
        try
        {
            if (_server is { IsConnected: true })
            {
                byte[] bye = Encoding.ASCII.GetBytes("BYE\n");
                _server.Write(bye, 0, bye.Length);
                _server.Flush();
            }
        }
        catch { }
    }

    private void CleanupResources()
    {
        try { _server?.Dispose(); } catch { }
        _server = null;
        try { _childProcess?.Dispose(); } catch { }
        _childProcess = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SendGracefulShutdown();
        try { _cts.Cancel(); } catch { }
        try { _heartbeatTask?.Wait(TimeSpan.FromMilliseconds(500)); } catch { }
        _cts.Dispose();
        CleanupResources();
    }
}

public static class FanGuardClient
{
    public const int DefaultHeartbeatTimeoutMs = 5000;

    /// <summary>
    /// Runs the watchdog loop until either "BYE" is received (clean exit) or heartbeat/parent fails
    /// (invokes <paramref name="restoreFansToAuto"/>).
    /// </summary>
    public static bool Run(
        int parentPid,
        string pipeName,
        Action restoreFansToAuto,
        int heartbeatTimeoutMs = DefaultHeartbeatTimeoutMs)
    {
        bool gracefulBye = false;
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In, PipeOptions.Asynchronous);
            client.Connect(Math.Min(heartbeatTimeoutMs, 5000));
            using var reader = new StreamReader(client, Encoding.ASCII);

            while (true)
            {
                if (!IsParentAlive(parentPid))
                    break;

                var readTask = reader.ReadLineAsync();
                if (!readTask.Wait(heartbeatTimeoutMs))
                    break; // Lease expired: parent hung or crashed.

                string? line = readTask.Result;
                if (line is null)
                    break; // Pipe closed unexpectedly.

                if (string.Equals(line.Trim(), "BYE", StringComparison.OrdinalIgnoreCase))
                {
                    gracefulBye = true;
                    break;
                }
            }
        }
        catch
        {
            // Any pipe error before BYE indicates abnormal termination.
        }

        if (!gracefulBye)
        {
            try { restoreFansToAuto(); } catch { }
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
            var candidate = PreySense.Core.Hardware.CompalDirectEcFanController.FindCandidateProfile(
                PreySense.Core.Hardware.AcerModel.ProductName,
                PreySense.Core.Hardware.AcerModel.BaseBoardProduct,
                PreySense.Core.Hardware.AcerModel.EcVersion);
            if (candidate is not null)
            {
                var mmio = PreySense.Core.Hardware.CpuDriverRuntime.DirectEcMmioBackend;
                if (mmio is not null)
                {
                    var qual = PreySense.Core.Hardware.CompalDirectEcFanController.TryCreate(
                        mmio,
                        PreySense.Core.Hardware.AcerModel.ProductName,
                        PreySense.Core.Hardware.AcerModel.BaseBoardProduct,
                        PreySense.Core.Hardware.AcerModel.EcVersion,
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
