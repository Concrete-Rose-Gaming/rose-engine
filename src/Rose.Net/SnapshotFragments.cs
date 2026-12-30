using Rose.Serialization;

namespace Rose.Net;

/// <summary>
/// Snapshots travel unreliable, and a crowded one is bigger than one UDP packet. Each is cut into
/// at most <see cref="MaxFragments"/> pieces: <c>[kind][varuint tick][varuint lastInput][u8 index][u8 count][bytes]</c>.
/// Losing any piece loses that snapshot, which is fine: the next one is still encoded against the
/// last acknowledged state. (An <see cref="InterestGrid"/> is what keeps snapshots small.)
/// </summary>
public static class SnapshotFragments
{
    public const int MaxFragments = 255;
    /// <summary>Worst-case fragment header: kind, two 5-byte varints, index, count.</summary>
    internal const int MaxHeader = 1 + 5 + 5 + 1 + 1;

    /// <summary>Bytes of snapshot per fragment for a given maximum unreliable packet size.</summary>
    public static int ChunkSize(int maxPacket) => Math.Max(64, maxPacket - PacketCipher.Overhead - MaxHeader);

    internal static int CountFor(int snapshotBytes, int chunk) => Math.Max(1, (snapshotBytes + chunk - 1) / chunk);

    /// <summary>Write fragment <paramref name="index"/> of <paramref name="snapshot"/> into <paramref name="writer"/>.</summary>
    internal static void Write(BitWriter writer, uint tick, uint lastInput, int index, int count, ReadOnlySpan<byte> chunk)
    {
        NetProtocol.Begin(writer, MessageKind.SnapshotFragment);
        writer.WriteVarUInt(tick);
        writer.WriteVarUInt(lastInput);
        writer.WriteByte((byte)index);
        writer.WriteByte((byte)count);
        writer.WriteBytes(chunk);
    }
}

/// <summary>
/// Puts fragmented snapshots back together on the client. Keeps a few ticks in flight, delivers a
/// tick the moment its last piece lands, and forgets anything older than what it has delivered.
/// Every field comes off the network, so every field is checked.
/// </summary>
public sealed class SnapshotAssembler(int maxFragmentBytes = 4096, int maxPending = 4)
{
    private sealed class Pending(uint tick, uint lastInput, int count)
    {
        public readonly uint Tick = tick;
        public readonly uint LastInput = lastInput;
        public readonly byte[]?[] Parts = new byte[]?[count];
        public int Received;
        public int Bytes;
    }

    private readonly List<Pending> _pending = new();
    private uint _newestDelivered;

    /// <summary>Fragments thrown away: malformed, duplicate, stale or evicted with an incomplete tick.</summary>
    public long Discarded { get; private set; }
    /// <summary>Ticks given up on because a newer one completed first or too many were in flight.</summary>
    public long Abandoned { get; private set; }

    /// <summary>
    /// Read one fragment message (after its kind byte). Returns true when it completes a snapshot,
    /// with the whole payload and the input sequence the server had processed for this client.
    /// Throws <see cref="InvalidDataException"/> if the header itself is malformed.
    /// </summary>
    public bool Add(ref BitReader reader, out byte[] snapshot, out uint tick, out uint lastInput)
    {
        snapshot = [];
        tick = reader.ReadVarUInt32();
        lastInput = reader.ReadVarUInt32();
        var index = reader.ReadByte();
        var count = reader.ReadByte();
        if (reader.BitsRemaining % 8 != 0) throw new InvalidDataException("Fragment is not byte aligned");
        var length = (int)(reader.BitsRemaining / 8);
        if (tick == 0 || count == 0 || index >= count || length == 0 || length > maxFragmentBytes)
            throw new InvalidDataException("Bad snapshot fragment header");
        if (tick <= _newestDelivered) { Discarded++; return false; }

        Pending? p = null;
        foreach (var candidate in _pending)
            if (candidate.Tick == tick) { p = candidate; break; }
        if (p is null)
        {
            p = new Pending(tick, lastInput, count);
            _pending.Add(p);
            if (_pending.Count > maxPending)
            {
                // Drop the oldest incomplete tick.
                var oldest = 0;
                for (var i = 1; i < _pending.Count; i++) if (_pending[i].Tick < _pending[oldest].Tick) oldest = i;
                if (ReferenceEquals(_pending[oldest], p)) { _pending.RemoveAt(oldest); Discarded++; return false; }
                Abandoned++;
                _pending.RemoveAt(oldest);
            }
        }
        else if (p.Parts.Length != count || p.LastInput != lastInput)
        {
            throw new InvalidDataException("Fragments of one snapshot disagree");
        }
        if (p.Parts[index] is not null) { Discarded++; return false; }

        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        p.Parts[index] = bytes;
        p.Received++;
        p.Bytes += length;
        if (p.Received < count) return false;

        snapshot = new byte[p.Bytes];
        var at = 0;
        foreach (var part in p.Parts)
        {
            part!.CopyTo(snapshot, at);
            at += part.Length;
        }
        _newestDelivered = tick;
        lastInput = p.LastInput;
        // This tick and everything older is settled.
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].Tick > tick) continue;
            if (_pending[i].Tick < tick) Abandoned++;
            _pending.RemoveAt(i);
        }
        return true;
    }
}
