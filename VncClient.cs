using System.Buffers.Binary;
using System.Net.Sockets;

namespace LiteEmu;

/// <summary>
/// Minimal RFB 3.8 client for QEMU's loopback-only VNC server.
/// Supports unauthenticated connections and raw 32-bit framebuffer rectangles.
/// </summary>
public sealed class VncClient : IDisposable
{
    readonly TcpClient tcp = new();
    readonly SemaphoreSlim writeGate = new(1, 1);
    readonly CancellationTokenSource stop = new();
    NetworkStream? stream;
    byte[] framebuffer = Array.Empty<byte>();
    int width, height;
    bool disposed;

    public event Action<int, int, byte[]>? FramebufferUpdated;
    public event Action<string>? Disconnected;
    public int Width => width;
    public int Height => height;

    public async Task ConnectAsync(int port, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(25));
        await tcp.ConnectAsync("127.0.0.1", port, linked.Token);
        stream = tcp.GetStream();

        var version = new byte[12];
        await ReadExact(version, linked.Token);
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes("RFB 003.008\n"), linked.Token);

        var count = new byte[1];
        await ReadExact(count, linked.Token);
        if (count[0] == 0)
            throw new IOException("QEMU VNC server rejected the connection.");
        var security = new byte[count[0]];
        await ReadExact(security, linked.Token);
        if (!security.Contains((byte)1))
            throw new IOException("This VNC server requires authentication that LiteEmu does not support.");
        await stream.WriteAsync(new byte[] { 1 }, linked.Token);

        var result = new byte[4];
        await ReadExact(result, linked.Token);
        if (BinaryPrimitives.ReadUInt32BigEndian(result) != 0)
            throw new IOException("VNC security handshake failed.");

        await stream.WriteAsync(new byte[] { 1 }, linked.Token); // shared session
        // ServerInit contains width, height, a 16-byte pixel format, then
        // a 32-bit server-name length and that many name bytes.
        var init = new byte[24];
        await ReadExact(init, linked.Token);
        var nameLengthBytes = new byte[4];
        await ReadExact(nameLengthBytes, linked.Token);
        uint nameLength = BinaryPrimitives.ReadUInt32BigEndian(nameLengthBytes);
        if (nameLength > 1_048_576)
            throw new IOException("QEMU returned an invalid VNC server name.");
        if (nameLength > 0)
            await ReadExact(new byte[(int)nameLength], linked.Token);

        width = BinaryPrimitives.ReadUInt16BigEndian(init.AsSpan(0, 2));
        height = BinaryPrimitives.ReadUInt16BigEndian(init.AsSpan(2, 2));
        if (width < 1 || height < 1 || width > 4096 || height > 4096)
            throw new IOException("QEMU returned an invalid screen size.");
        framebuffer = new byte[checked(width * height * 4)];

        // Request little-endian 32-bit true-colour pixels in B,G,R,X byte order.
        var pixelFormat = new byte[]
        {
            0, 0, 0, 0, 32, 24, 0, 1,
            0, 255, 0, 255, 0, 255, 16, 8, 0, 0, 0, 0
        };
        await stream.WriteAsync(pixelFormat, linked.Token); // SetPixelFormat (message type 0)
        var encodings = new byte[] { 2, 0, 0, 1, 0, 0, 0, 0 }; // SetEncodings: raw
        await stream.WriteAsync(encodings, linked.Token);
        await RequestUpdate(false, linked.Token);
        _ = Task.Run(() => ReadLoop(stop.Token));
    }

    async Task ReadExact(byte[] buffer, CancellationToken token)
    {
        if (stream == null) throw new IOException("VNC is not connected.");
        await stream.ReadExactlyAsync(buffer.AsMemory(), token);
    }

    async Task RequestUpdate(bool incremental, CancellationToken token)
    {
        if (stream == null) return;
        var msg = new byte[10];
        msg[0] = 3;
        msg[1] = incremental ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(6, 2), (ushort)width);
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(8, 2), (ushort)height);
        await Write(msg, token);
    }

    async Task Write(byte[] data, CancellationToken token)
    {
        if (stream == null) return;
        await writeGate.WaitAsync(token);
        try { await stream.WriteAsync(data, token); }
        finally { writeGate.Release(); }
    }

    async Task ReadLoop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var type = new byte[1];
                await ReadExact(type, token);
                switch (type[0])
                {
                    case 0:
                        await ReadFramebufferUpdate(token);
                        await RequestUpdate(true, token);
                        break;
                    case 1:
                    {
                        var header = new byte[5];
                        await ReadExact(header, token);
                        int entries = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3, 2));
                        var colours = new byte[checked(entries * 6)];
                        await ReadExact(colours, token);
                        break;
                    }
                    case 2: // Bell
                        break;
                    case 3:
                    {
                        var header = new byte[7];
                        await ReadExact(header, token);
                        uint length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(3, 4));
                        if (length > 1_048_576) throw new IOException("VNC clipboard message is too large.");
                        var text = new byte[(int)length];
                        await ReadExact(text, token);
                        break;
                    }
                    default:
                        throw new IOException("Unsupported VNC server message: " + type[0]);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                Log.Write("VNC display stopped: " + ex.Message);
                Disconnected?.Invoke(ex.Message);
            }
        }
    }

    async Task ReadFramebufferUpdate(CancellationToken token)
    {
        var header = new byte[3];
        await ReadExact(header, token);
        int rectangles = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1, 2));
        for (int r = 0; r < rectangles; r++)
        {
            var rect = new byte[12];
            await ReadExact(rect, token);
            int x = BinaryPrimitives.ReadUInt16BigEndian(rect.AsSpan(0, 2));
            int y = BinaryPrimitives.ReadUInt16BigEndian(rect.AsSpan(2, 2));
            int w = BinaryPrimitives.ReadUInt16BigEndian(rect.AsSpan(4, 2));
            int h = BinaryPrimitives.ReadUInt16BigEndian(rect.AsSpan(6, 2));
            int encoding = BinaryPrimitives.ReadInt32BigEndian(rect.AsSpan(8, 4));
            if (encoding != 0) throw new IOException("QEMU sent an unsupported VNC rectangle encoding.");
            if (x + w > width || y + h > height || (long)w * h > 16_777_216)
                throw new IOException("QEMU sent an invalid framebuffer rectangle.");

            var pixels = new byte[checked(w * h * 4)];
            await ReadExact(pixels, token);
            for (int row = 0; row < h; row++)
            {
                int source = row * w * 4;
                int target = ((y + row) * width + x) * 4;
                Buffer.BlockCopy(pixels, source, framebuffer, target, w * 4);
                for (int col = 0; col < w; col++)
                    framebuffer[target + col * 4 + 3] = 255;
            }
        }
        FramebufferUpdated?.Invoke(width, height, (byte[])framebuffer.Clone());
    }

    public async Task SendPointerAsync(int x, int y, byte buttons, CancellationToken token = default)
    {
        if (width == 0 || height == 0) return;
        var msg = new byte[6];
        msg[0] = 5;
        msg[1] = buttons;
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(2, 2), (ushort)Math.Clamp(x, 0, width - 1));
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(4, 2), (ushort)Math.Clamp(y, 0, height - 1));
        await Write(msg, token);
    }

    public async Task SendKeyAsync(uint keySym, bool down, CancellationToken token = default)
    {
        var msg = new byte[8];
        msg[0] = 4;
        msg[1] = down ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32BigEndian(msg.AsSpan(4, 4), keySym);
        await Write(msg, token);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stop.Cancel();
        try { tcp.Close(); } catch { }
        stream?.Dispose();
        stop.Dispose();
        writeGate.Dispose();
    }
}
