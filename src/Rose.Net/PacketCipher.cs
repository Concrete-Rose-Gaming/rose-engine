using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Rose.Net;

/// <summary>The two kinds of traffic, each with its own nonce counter and replay rule.</summary>
public enum Lane : byte
{
    /// <summary>LiteNetLib reliable ordered: every packet arrives once, in send order.</summary>
    Reliable = 0,
    /// <summary>Unreliable: may be lost, duplicated or reordered.</summary>
    Unreliable = 1,
}

/// <summary>
/// AES-256-GCM for one connection's payloads, one key per direction (derived per session from the connect token, see <see cref="ForSession"/>).
/// Each sealed packet is <c>[u64 sequence][ciphertext][16-byte tag]</c>; the nonce is the sequence,
/// the direction and the lane, so a nonce never repeats under a key and a packet cannot be replayed
/// into the other direction or lane. Reliable packets must arrive in exact order; unreliable ones
/// pass a sliding replay window. Anything that fails is dropped without telling the sender why.
/// </summary>
public sealed class PacketCipher : IDisposable
{
    public const int Overhead = 8 + 16;
    private const int TagSize = 16;
    private const int WindowBits = 1024;

    private readonly AesGcm _send;
    private readonly AesGcm _receive;
    private readonly byte _sendDirection;
    private readonly byte _receiveDirection;
    private readonly ulong[] _sendSequence = new ulong[2];
    private ulong _nextReliable = 1;
    private ulong _newestUnreliable;
    private readonly ulong[] _window = new ulong[WindowBits / 64];

    /// <param name="isServer">The server sends with the server-to-client key; the client with the other.</param>
    public PacketCipher(ReadOnlySpan<byte> clientToServerKey, ReadOnlySpan<byte> serverToClientKey, bool isServer)
    {
        if (clientToServerKey.Length != ConnectToken.KeySize || serverToClientKey.Length != ConnectToken.KeySize)
            throw new ArgumentException($"Keys must be {ConnectToken.KeySize} bytes");
        _send = new AesGcm(isServer ? serverToClientKey : clientToServerKey, TagSize);
        _receive = new AesGcm(isServer ? clientToServerKey : serverToClientKey, TagSize);
        _sendDirection = isServer ? (byte)1 : (byte)0;
        _receiveDirection = isServer ? (byte)0 : (byte)1;
    }

    /// <summary>
    /// The cipher for one connection attempt. The token's keys are never used directly: each session's
    /// keys come from them and the client's fresh salt (HKDF-SHA256), so reusing a token (a reconnect)
    /// never reuses a nonce under a key, and packets recorded in one session mean nothing in another.
    /// </summary>
    public static PacketCipher ForSession(ReadOnlySpan<byte> clientToServerKey, ReadOnlySpan<byte> serverToClientKey, ReadOnlySpan<byte> salt, bool isServer)
    {
        Span<byte> c2s = stackalloc byte[ConnectToken.KeySize];
        Span<byte> s2c = stackalloc byte[ConnectToken.KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, clientToServerKey, c2s, salt, "rose session c2s"u8);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, serverToClientKey, s2c, salt, "rose session s2c"u8);
        try { return new PacketCipher(c2s, s2c, isServer); }
        finally
        {
            CryptographicOperations.ZeroMemory(c2s);
            CryptographicOperations.ZeroMemory(s2c);
        }
    }

    /// <summary>Packets that failed authentication or replay checks.</summary>
    public long Rejected { get; private set; }

    /// <summary>Encrypt <paramref name="plain"/> into <paramref name="output"/> (at least <c>plain.Length + Overhead</c>). Returns the sealed length.</summary>
    public int Seal(Lane lane, ReadOnlySpan<byte> plain, Span<byte> output)
    {
        var length = plain.Length + Overhead;
        if (output.Length < length) throw new ArgumentException("Output too small", nameof(output));
        var sequence = ++_sendSequence[(int)lane];
        BinaryPrimitives.WriteUInt64LittleEndian(output, sequence);
        Span<byte> nonce = stackalloc byte[12];
        MakeNonce(nonce, sequence, _sendDirection, lane);
        _send.Encrypt(nonce, plain, output.Slice(8, plain.Length), output.Slice(8 + plain.Length, TagSize));
        return length;
    }

    /// <summary>
    /// Authenticate and decrypt one packet into <paramref name="output"/>. False (and nothing written
    /// that matters) if it is forged, damaged, replayed or out of order on the reliable lane.
    /// </summary>
    public bool TryOpen(Lane lane, ReadOnlySpan<byte> packet, Span<byte> output, out int length)
    {
        length = 0;
        if (packet.Length < Overhead) { Rejected++; return false; }
        var sequence = BinaryPrimitives.ReadUInt64LittleEndian(packet);
        var bodyLength = packet.Length - Overhead;
        if (output.Length < bodyLength) throw new ArgumentException("Output too small", nameof(output));
        if (!Fresh(lane, sequence)) { Rejected++; return false; }
        Span<byte> nonce = stackalloc byte[12];
        MakeNonce(nonce, sequence, _receiveDirection, lane);
        try
        {
            _receive.Decrypt(nonce, packet.Slice(8, bodyLength), packet.Slice(8 + bodyLength, TagSize), output[..bodyLength]);
        }
        catch (AuthenticationTagMismatchException)
        {
            Rejected++;
            return false;
        }
        // Only an authentic packet moves the replay state.
        Mark(lane, sequence);
        length = bodyLength;
        return true;
    }

    private bool Fresh(Lane lane, ulong sequence)
    {
        if (sequence == 0) return false;
        if (lane == Lane.Reliable) return sequence == _nextReliable;
        if (sequence > _newestUnreliable) return true;
        if (_newestUnreliable - sequence >= WindowBits) return false;
        return (_window[(int)(sequence % WindowBits) / 64] & (1UL << (int)(sequence % 64))) == 0;
    }

    private void Mark(Lane lane, ulong sequence)
    {
        if (lane == Lane.Reliable)
        {
            _nextReliable++;
            return;
        }
        if (sequence > _newestUnreliable)
        {
            // Clear the bits of every sequence the window slides past.
            var advance = sequence - _newestUnreliable;
            if (advance >= WindowBits) Array.Clear(_window);
            else
                for (var s = _newestUnreliable + 1; s <= sequence; s++)
                    _window[(int)(s % WindowBits) / 64] &= ~(1UL << (int)(s % 64));
            _newestUnreliable = sequence;
        }
        _window[(int)(sequence % WindowBits) / 64] |= 1UL << (int)(sequence % 64);
    }

    private static void MakeNonce(Span<byte> nonce, ulong sequence, byte direction, Lane lane)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(nonce, sequence);
        nonce[8] = direction;
        nonce[9] = (byte)lane;
        nonce[10] = (byte)'R';
        nonce[11] = (byte)'N';
    }

    public void Dispose()
    {
        _send.Dispose();
        _receive.Dispose();
    }
}
