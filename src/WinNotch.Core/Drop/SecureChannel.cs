using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WinNotch.Core.Drop;

/// <summary>Something the other computer said that this version does not accept. The connection has to close.</summary>
public sealed class DropProtocolException(string message) : Exception(message);

public sealed class DropDisconnectedException(Exception inner) : IOException("The connection was lost.", inner);

/// <summary>Length-prefixed frames. See PROTOCOL.md.</summary>
public static class Frame
{
    public const int Max = 4 * 1024 * 1024, HandshakeMax = 4096;

    public static async Task WriteAsync(Stream stream, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        body.CopyTo(frame.AsMemory(4));
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
    }

    public static async Task<byte[]> ReadAsync(Stream stream, int max, CancellationToken ct)
    {
        var head = new byte[4];
        await stream.ReadExactlyAsync(head, ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32BigEndian(head);
        if (length <= 0 || length > max) throw new DropProtocolException("Frame length out of range");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct).ConfigureAwait(false);
        return body;
    }
}

/// <summary>An encrypted connection. Any number of callers may send; only one may receive.</summary>
public sealed class SecureChannel(Stream stream, byte[] sendKey, byte[] receiveKey) : IDisposable
{
    public const byte Message = 1, Data = 2, Input = 3;
    private const int Tag = 16;
    private readonly AesGcm _send = new(sendKey, Tag), _receive = new(receiveKey, Tag);
    private readonly SemaphoreSlim _gate = new(1);
    private ulong _sent, _received;

    /// <summary>Not cancellable: half a frame would make everything after it unreadable. Dispose the channel instead.</summary>
    public async Task SendAsync(byte kind, ReadOnlyMemory<byte> body)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var plain = new byte[1 + body.Length];
            plain[0] = kind;
            body.CopyTo(plain.AsMemory(1));
            var frame = new byte[4 + plain.Length + Tag];
            BinaryPrimitives.WriteInt32BigEndian(frame, plain.Length + Tag);
            _send.Encrypt(Nonce(_sent++), plain, frame.AsSpan(4, plain.Length), frame.AsSpan(4 + plain.Length));
            try { await stream.WriteAsync(frame).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { throw new DropDisconnectedException(e); }
        }
        finally { _gate.Release(); }
    }

    public async Task<(byte Kind, ReadOnlyMemory<byte> Body)> ReceiveAsync(CancellationToken ct)
    {
        var frame = await Frame.ReadAsync(stream, Frame.Max, ct).ConfigureAwait(false);
        if (frame.Length < Tag + 1) throw new DropProtocolException("Frame too short");
        var plain = new byte[frame.Length - Tag];
        _receive.Decrypt(Nonce(_received++), frame.AsSpan(0, plain.Length), frame.AsSpan(plain.Length), plain);
        return (plain[0], plain.AsMemory(1));
    }

    private static byte[] Nonce(ulong counter)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), counter);
        return nonce;
    }

    // The ciphers are left to the garbage collector, because a send on another thread may still be using one.
    public void Dispose() => stream.Dispose();
}
