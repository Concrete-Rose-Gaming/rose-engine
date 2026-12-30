using System.Buffers.Binary;
using System.Text;
using Rose.Serialization;

namespace Rose.Net;

/// <summary>First byte of every decrypted payload.</summary>
internal enum MessageKind : byte
{
    /// <summary>S→C reliable: varuint clientId, double tickRate, varuint serverTick.</summary>
    Welcome = 1,
    /// <summary>S→C unreliable: one piece of a snapshot (see <see cref="SnapshotFragments"/>).</summary>
    SnapshotFragment = 2,
    /// <summary>C→S unreliable: varuint newest applied snapshot tick.</summary>
    Ack = 3,
    /// <summary>Either way: varuint RPC id, then the message.</summary>
    Rpc = 4,
    /// <summary>C→S unreliable: the input stream (see <see cref="InputSender{T}"/>).</summary>
    Input = 5,
    /// <summary>C→S reliable, first message: proves the client holds the session keys. Nothing else is accepted before it.</summary>
    Hello = 6,
}

/// <summary>Why a server refused or dropped a client. Sent in plain text with the LiteNetLib reject or disconnect.</summary>
public enum NetRefusal : byte
{
    None = 0,
    BadRequest = 1,
    WrongProtocol = 2,
    /// <summary>Client and server were built from different replication or RPC schemas.</summary>
    BuildMismatch = 3,
    InvalidToken = 4,
    TokenExpired = 5,
    TokenInUse = 6,
    ServerFull = 7,
    /// <summary>The client sent something malformed or broke the protocol.</summary>
    ProtocolViolation = 8,
    Kicked = 9,
    ServerShutdown = 10,
    /// <summary>The same account joined from somewhere else.</summary>
    AccountInUse = 11,
    /// <summary>What the server remembers of this player could not be read just now, so it did not let them in as if they were new.</summary>
    PlayerNotLoaded = 12,
}

/// <summary>Wire constants and the plaintext connect request.</summary>
public static class NetProtocol
{
    /// <summary>Bump when the transport's own framing changes.</summary>
    public const byte Version = 2;
    public const int SaltSize = 16;
    private static ReadOnlySpan<byte> Magic => "ROSE"u8;

    private const int RequestHeader = 4 + 1 + 8 + 8 + 4 + 4 + SaltSize;

    /// <param name="salt">Fresh random bytes per connection attempt: the session keys are derived from the token's keys and this.</param>
    internal static byte[] WriteConnectRequest(ConnectToken token, uint schemaFingerprint, uint rpcFingerprint, ReadOnlySpan<byte> salt)
    {
        if (salt.Length != SaltSize) throw new ArgumentException("Bad salt", nameof(salt));
        var bytes = new byte[RequestHeader + ConnectToken.SealedSize];
        Magic.CopyTo(bytes);
        bytes[4] = Version;
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(5), token.ProtocolId);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(13), token.ExpiresUnixSeconds);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(21), schemaFingerprint);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(25), rpcFingerprint);
        salt.CopyTo(bytes.AsSpan(29));
        token.Sealed.CopyTo(bytes, RequestHeader);
        return bytes;
    }

    internal readonly ref struct ConnectRequest(ulong protocolId, long expires, uint schema, uint rpc, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> sealedPart)
    {
        public readonly ReadOnlySpan<byte> Salt = salt;
        public readonly ulong ProtocolId = protocolId;
        public readonly long Expires = expires;
        public readonly uint SchemaFingerprint = schema;
        public readonly uint RpcFingerprint = rpc;
        public readonly ReadOnlySpan<byte> Sealed = sealedPart;
    }

    internal static bool TryReadConnectRequest(ReadOnlySpan<byte> data, out ConnectRequest request)
    {
        request = default;
        if (data.Length != RequestHeader + ConnectToken.SealedSize || !data[..4].SequenceEqual(Magic)) return false;
        if (data[4] != Version) return false;
        request = new ConnectRequest(
            BinaryPrimitives.ReadUInt64LittleEndian(data[5..]),
            BinaryPrimitives.ReadInt64LittleEndian(data[13..]),
            BinaryPrimitives.ReadUInt32LittleEndian(data[21..]),
            BinaryPrimitives.ReadUInt32LittleEndian(data[25..]),
            data.Slice(29, SaltSize),
            data.Slice(RequestHeader, ConnectToken.SealedSize));
        return true;
    }

    /// <summary>Reason byte, then a short human-readable message.</summary>
    internal static byte[] WriteRefusal(NetRefusal reason, string message)
    {
        var text = Encoding.UTF8.GetBytes(message.Length > 200 ? message[..200] : message);
        var bytes = new byte[1 + text.Length];
        bytes[0] = (byte)reason;
        text.CopyTo(bytes, 1);
        return bytes;
    }

    internal static (NetRefusal Reason, string Message) ReadRefusal(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return (NetRefusal.None, "");
        var reason = data[0] <= (byte)NetRefusal.PlayerNotLoaded ? (NetRefusal)data[0] : NetRefusal.None;
        string message;
        try { message = Encoding.UTF8.GetString(data[1..Math.Min(data.Length, 201)]); }
        catch (ArgumentException) { message = ""; }
        return (reason, message);
    }

    /// <summary>Plaintext header shared by every message: the kind.</summary>
    internal static void Begin(BitWriter writer, MessageKind kind)
    {
        writer.Reset();
        writer.WriteByte((byte)kind);
    }
}
