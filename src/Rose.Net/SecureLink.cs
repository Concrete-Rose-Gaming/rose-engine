using LiteNetLib;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Net;

/// <summary>One peer's encrypted send and receive, shared by the server's connections and the client.</summary>
internal sealed class SecureLink : IDisposable
{
    /// <summary>Largest decrypted message accepted (a reliable RPC; LiteNetLib fragments it on the wire).</summary>
    public const int MaxMessageBytes = 16 * 1024;

    private readonly PacketCipher _cipher;
    private readonly LinkConditioner? _conditioner;
    private byte[] _sealed = new byte[2048];

    public SecureLink(LiteNetPeer peer, PacketCipher cipher, LinkConditioner? conditioner)
    {
        Peer = peer;
        _cipher = cipher;
        _conditioner = conditioner is { IsActive: true } ? conditioner : null;
    }

    public LiteNetPeer Peer { get; }
    public long Rejected => _cipher.Rejected;
    public long BytesSent { get; private set; }
    public long BytesReceived { get; private set; }

    public void Send(Lane lane, ReadOnlySpan<byte> plain)
    {
        if (plain.Length > MaxMessageBytes) throw new ArgumentException($"Message of {plain.Length} bytes is over the {MaxMessageBytes}-byte limit");
        var needed = plain.Length + PacketCipher.Overhead;
        if (_sealed.Length < needed) Array.Resize(ref _sealed, Math.Max(needed, _sealed.Length * 2));
        var length = _cipher.Seal(lane, plain, _sealed);
        var packet = _sealed.AsSpan(0, length);
        BytesSent += length;
        if (lane == Lane.Reliable) Peer.Send(packet, DeliveryMethod.ReliableOrdered);
        else if (_conditioner is not null) _conditioner.Send(Peer, packet);
        else Peer.Send(packet, DeliveryMethod.Unreliable);
    }

    public void Send(Lane lane, BitWriter writer) => Send(lane, writer.AsSpan());

    /// <summary>Decrypt into <paramref name="buffer"/>; false for anything forged, replayed or oversized.</summary>
    public bool TryOpen(DeliveryMethod method, ReadOnlySpan<byte> packet, byte[] buffer, out int length)
    {
        length = 0;
        Lane lane;
        if (method == DeliveryMethod.ReliableOrdered) lane = Lane.Reliable;
        else if (method == DeliveryMethod.Unreliable) lane = Lane.Unreliable;
        else return false;
        if (packet.Length > MaxMessageBytes + PacketCipher.Overhead) return false;
        BytesReceived += packet.Length;
        return _cipher.TryOpen(lane, packet, buffer, out length);
    }

    public static Lane LaneOf(RpcDelivery delivery) => delivery == RpcDelivery.Unreliable ? Lane.Unreliable : Lane.Reliable;

    public void Dispose()
    {
        _conditioner?.Forget(Peer);
        _cipher.Dispose();
    }
}
