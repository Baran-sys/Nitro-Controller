using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;

namespace NitroController.Core.Services;

public sealed class CliIpcService : IDisposable
{
    public const string DefaultPipeName = "PreySense_CLI_IPC_v1";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly TimeSpan DefaultClientIoTimeout = TimeSpan.FromSeconds(5);

    private readonly string _pipeName;
    private readonly TimeSpan _clientIoTimeout;
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _serverTask;
    private bool _disposed;

    public CliIpcService(string? pipeName = null)
        : this(pipeName, DefaultClientIoTimeout)
    {
    }

    internal CliIpcService(string? pipeName, TimeSpan clientIoTimeout)
    {
        _clientIoTimeout = clientIoTimeout;
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName;
    }

    public string PipeName => _pipeName;

    public void StartServer(Func<CliCommand, Task<string>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_serverTask is not null && !_serverTask.IsCompleted)
            {
                return;
            }

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;
            _serverTask = Task.Run(() => AcceptLoopAsync(handler, token), token);
        }
    }

    public static async Task<(bool Connected, string Response)> SendCommandAsync(
        CliCommand command,
        string? pipeName = null,
        int timeoutMs = 2000)
    {
        ArgumentNullException.ThrowIfNull(command);

        string targetPipe = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName;
        int effectiveTimeout = Math.Max(100, timeoutMs);

        using NamedPipeClientStream client = new(
            ".",
            targetPipe,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        using CancellationTokenSource cts = new(effectiveTimeout);

        try
        {
            await client.ConnectAsync(effectiveTimeout, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return (false, string.Empty);
        }

        try
        {
            string serialized = CliCommandParser.Serialize(command);
            await WriteFrameAsync(client, serialized, cts.Token).ConfigureAwait(false);
            string response = await ReadFrameAsync(client, cts.Token).ConfigureAwait(false);
            return (true, response);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            return (true, $"ERROR: {ex.Message}");
        }
    }

    private async Task AcceptLoopAsync(Func<CliCommand, Task<string>> handler, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using NamedPipeServerStream server = new(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                await HandleClientAsync(server, handler, _clientIoTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected abruptly; continue listening for the next connection.
            }
            catch (Exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private static async Task HandleClientAsync(
        NamedPipeServerStream server,
        Func<CliCommand, Task<string>> handler,
        TimeSpan ioTimeout,
        CancellationToken cancellationToken)
    {
        // Clients are served one at a time, so one that connects and then stalls must not block the rest.
        string line;
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            readCts.CancelAfter(ioTimeout);
            line = await ReadFrameAsync(server, readCts.Token).ConfigureAwait(false);
        }
        CliCommand command = CliCommandParser.Deserialize(line);

        string response;
        try
        {
            response = await handler(command).ConfigureAwait(false) ?? string.Empty;
        }
        catch (Exception ex)
        {
            response = $"ERROR: {ex.Message}";
        }

        using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        writeCts.CancelAfter(ioTimeout);
        await WriteFrameAsync(server, response, writeCts.Token).ConfigureAwait(false);
    }

    private static async Task WriteFrameAsync(Stream stream, string payload, CancellationToken cancellationToken)
    {
        byte[] body = Utf8NoBom.GetBytes(payload ?? string.Empty);
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);

        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        const int maxFrameBytes = 1024 * 1024;

        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > maxFrameBytes)
        {
            throw new IOException($"Invalid IPC frame length: {length}.");
        }

        if (length == 0)
        {
            return string.Empty;
        }

        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return Utf8NoBom.GetString(body);
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        Task? serverTask;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            cts = _cts;
            serverTask = _serverTask;
            _cts = null;
            _serverTask = null;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (serverTask is not null)
        {
            try
            {
                serverTask.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
            }
        }

        cts?.Dispose();
    }
}
