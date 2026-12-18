using System;
using System.Buffers.Binary;
using System.Drawing;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PreySense.Core.Rgb;

/// <summary>
/// Lightweight, zero-dependency OpenRGB SDK v3 TCP client (localhost:6742)
/// for optional color synchronization with external OpenRGB-compatible peripherals.
/// </summary>
public static class OpenRgbSdkClient
{
    public const int DefaultPort = 6742;
    public const int HeaderSize = 16;
    private const uint PacketSetClientName = 50;
    private const uint PacketRequestControllerCount = 0;

    /// <summary>
    /// Builds a standard 16-byte OpenRGB SDK binary packet header ("ORGB" magic + deviceIdx + packetId + payloadSize).
    /// </summary>
    public static byte[] BuildPacketHeader(uint deviceIndex, uint packetId, uint payloadLength)
    {
        byte[] header = new byte[HeaderSize];
        header[0] = (byte)'O';
        header[1] = (byte)'R';
        header[2] = (byte)'G';
        header[3] = (byte)'B';
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), deviceIndex);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), packetId);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), payloadLength);
        return header;
    }

    public static async Task<bool> IsServerAvailableAsync(int port = DefaultPort, int timeoutMs = 250, CancellationToken ct = default)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 50, 2000));
            await client.ConnectAsync("127.0.0.1", port, timeoutCts.Token).ConfigureAwait(false);

            var stream = client.GetStream();
            byte[] clientName = Encoding.ASCII.GetBytes("PreySense\0");
            byte[] nameHeader = BuildPacketHeader(0, PacketSetClientName, (uint)clientName.Length);
            await stream.WriteAsync(nameHeader, timeoutCts.Token).ConfigureAwait(false);
            await stream.WriteAsync(clientName, timeoutCts.Token).ConfigureAwait(false);

            byte[] countReq = BuildPacketHeader(0, PacketRequestControllerCount, 0);
            await stream.WriteAsync(countReq, timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
