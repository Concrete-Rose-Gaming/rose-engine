using Rose.Serialization;

namespace Rose.Sim;

/// <summary>Thrown when a delta names a baseline tick the receiver no longer holds.</summary>
public sealed class MissingBaselineException(uint tick) : Exception($"Baseline snapshot for tick {tick} is not available")
{
    public uint BaselineTick { get; } = tick;
}

/// <summary>
/// Delta snapshot wire format. A delta against no baseline is a full snapshot.
/// <code>
/// varuint tick, varuint baselineTick (0 = none)
/// varuint despawnCount, despawnCount x varuint NetId gap (ascending)
/// records, each: varuint NetId gap (0 ends the list), bit spawn, bit owned,
///   spawn:    mask (one bit per schema type), then each present component in full
///   existing: bit maskChanged [+ mask], then per present component:
///             in baseline -> bit changed [+ field delta]; newly added -> full
/// </code>
/// Entities whose replicated state is unchanged since the baseline are not written at all.
/// </summary>
public static class SnapshotCodec
{
    /// <summary>Upper bound on entities in one decoded snapshot, so a hostile payload cannot exhaust memory.</summary>
    public const int MaxEntities = 1 << 20;

    public static void Encode(Snapshot current, Snapshot? baseline, BitWriter writer)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(writer);
        if (baseline is not null && !ReferenceEquals(baseline.Schema, current.Schema))
            throw new ArgumentException("Baseline uses a different schema", nameof(baseline));
        if (current.Tick == 0) throw new ArgumentException("Tick 0 is reserved for 'no baseline'", nameof(current));
        var types = current.Schema.Ordered;

        writer.WriteVarUInt(current.Tick);
        writer.WriteVarUInt(baseline?.Tick ?? 0);

        // Despawns: in the baseline, gone from current.
        var despawns = 0;
        if (baseline is not null)
        {
            for (int b = 0, c = 0; b < baseline.Count; b++)
            {
                var id = baseline.IdAt(b).Value;
                while (c < current.Count && current.IdAt(c).Value < id) c++;
                if (c >= current.Count || current.IdAt(c).Value != id) despawns++;
            }
        }
        writer.WriteVarUInt((ulong)despawns);
        if (despawns > 0)
        {
            uint prev = 0;
            for (int b = 0, c = 0; b < baseline!.Count; b++)
            {
                var id = baseline.IdAt(b).Value;
                while (c < current.Count && current.IdAt(c).Value < id) c++;
                if (c < current.Count && current.IdAt(c).Value == id) continue;
                writer.WriteVarUInt(id - prev);
                prev = id;
            }
        }

        // Records.
        uint prevId = 0;
        var baseRow = 0;
        for (var row = 0; row < current.Count; row++)
        {
            var id = current.IdAt(row).Value;
            var inBase = false;
            if (baseline is not null)
            {
                while (baseRow < baseline.Count && baseline.IdAt(baseRow).Value < id) baseRow++;
                inBase = baseRow < baseline.Count && baseline.IdAt(baseRow).Value == id;
            }
            if (inBase && Snapshot.RowsEqual(current, row, baseline!, baseRow)) continue;

            writer.WriteVarUInt(id - prevId);
            prevId = id;
            writer.WriteBool(!inBase);
            writer.WriteBool(current.OwnedAt(row));
            var mask = current.MaskAt(row);
            if (!inBase)
            {
                WriteMask(writer, mask, types.Length);
                for (var t = 0; t < types.Length; t++)
                    if ((mask & types[t].Bit) != 0) types[t].WriteFull(writer, current.Columns[t], row);
                continue;
            }

            var baseMask = baseline!.MaskAt(baseRow);
            writer.WriteBool(mask != baseMask);
            if (mask != baseMask) WriteMask(writer, mask, types.Length);
            for (var t = 0; t < types.Length; t++)
            {
                if ((mask & types[t].Bit) == 0) continue;
                if ((baseMask & types[t].Bit) != 0)
                {
                    var changed = !types[t].Equal(current.Columns[t], row, baseline.Columns[t], baseRow);
                    writer.WriteBool(changed);
                    if (changed) types[t].WriteDelta(writer, current.Columns[t], row, baseline.Columns[t], baseRow);
                }
                else
                {
                    types[t].WriteFull(writer, current.Columns[t], row);
                }
            }
        }
        writer.WriteVarUInt(0);
    }

    /// <summary>Read just the tick and baseline tick, without decoding.</summary>
    public static (uint Tick, uint BaselineTick) PeekHeader(ReadOnlySpan<byte> payload)
    {
        var reader = new BitReader(payload);
        return (reader.ReadVarUInt32(), reader.ReadVarUInt32());
    }

    /// <summary>
    /// Decode a payload. <paramref name="findBaseline"/> resolves the baseline tick to a snapshot this
    /// side holds. Throws <see cref="InvalidDataException"/> on malformed input and
    /// <see cref="MissingBaselineException"/> when the baseline is gone.
    /// </summary>
    public static Snapshot Decode(ReplicationSchema schema, ReadOnlySpan<byte> payload, Func<uint, Snapshot?> findBaseline, NetTraffic? traffic = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(findBaseline);
        var types = schema.Ordered;
        var reader = new BitReader(payload);

        var tick = reader.ReadVarUInt32();
        var baselineTick = reader.ReadVarUInt32();
        if (tick == 0) throw new InvalidDataException("Snapshot tick 0");
        if (baselineTick >= tick && baselineTick != 0) throw new InvalidDataException("Baseline is not older than the snapshot");
        Snapshot? baseline = null;
        if (baselineTick != 0)
        {
            baseline = findBaseline(baselineTick) ?? throw new MissingBaselineException(baselineTick);
            if (!ReferenceEquals(baseline.Schema, schema)) throw new ArgumentException("Baseline uses a different schema");
            if (baseline.Tick != baselineTick) throw new InvalidOperationException("findBaseline returned the wrong tick");
        }
        var baseCount = baseline?.Count ?? 0;

        var despawnCount = reader.ReadVarUInt();
        if (despawnCount > (ulong)baseCount) throw new InvalidDataException("More despawns than baseline entities");
        var despawns = new uint[(int)despawnCount];
        uint prev = 0;
        for (var i = 0; i < despawns.Length; i++)
        {
            var gap = reader.ReadVarUInt32();
            if (gap == 0 || gap > uint.MaxValue - prev) throw new InvalidDataException("Bad despawn id");
            prev += gap;
            despawns[i] = prev;
        }

        var result = new Snapshot(schema, tick, baseCount + 8);
        var baseRow = 0;
        var despawnIndex = 0;

        // Copy baseline rows with id < limit into the result, dropping despawned ones.
        void CopyBaselineBelow(ulong limit)
        {
            while (baseRow < baseCount && baseline!.IdAt(baseRow).Value < limit)
            {
                var id = baseline.IdAt(baseRow).Value;
                if (despawnIndex < despawns.Length && despawns[despawnIndex] < id)
                    throw new InvalidDataException($"Despawn of Net#{despawns[despawnIndex]}, which is not in the baseline");
                if (despawnIndex < despawns.Length && despawns[despawnIndex] == id) despawnIndex++;
                else AddChecked(result).CopyRowFrom(baseline, baseRow);
                baseRow++;
            }
        }

        if (traffic is { IsOn: false }) traffic = null;
        long componentBits = 0, from = 0;
        void Count(ReplicatedType type, long to)
        {
            traffic!.Add(new NetTraffic.Kind(type.Name, false, false), to - from);
            componentBits += to - from;
        }

        uint prevId = 0;
        while (true)
        {
            var gap = reader.ReadVarUInt32();
            if (gap == 0) break;
            if (gap > uint.MaxValue - prevId) throw new InvalidDataException("NetId overflow");
            var id = prevId + gap;
            prevId = id;

            CopyBaselineBelow(id);
            var spawn = reader.ReadBool();
            var owned = reader.ReadBool();
            var inBase = baseRow < baseCount && baseline!.IdAt(baseRow).Value == id;
            if (despawnIndex < despawns.Length && despawns[despawnIndex] == id)
                throw new InvalidDataException($"Net#{id} is both updated and despawned");

            if (spawn)
            {
                if (inBase) throw new InvalidDataException($"Spawn of Net#{id}, which the baseline already has");
                var mask = ReadMask(ref reader, types.Length);
                var row = AddChecked(result).AddRow(new NetId(id), owned);
                result.SetMask(row, mask);
                for (var t = 0; t < types.Length; t++)
                {
                    if ((mask & types[t].Bit) == 0) continue;
                    from = reader.BitPosition;
                    types[t].ReadFull(ref reader, result.Columns[t], row);
                    if (traffic is not null) Count(types[t], reader.BitPosition);
                }
            }
            else
            {
                if (!inBase) throw new InvalidDataException($"Update of Net#{id}, which is not in the baseline");
                var baseMask = baseline!.MaskAt(baseRow);
                var mask = reader.ReadBool() ? ReadMask(ref reader, types.Length) : baseMask;
                var row = AddChecked(result).AddRow(new NetId(id), owned);
                result.SetMask(row, mask);
                for (var t = 0; t < types.Length; t++)
                {
                    if ((mask & types[t].Bit) == 0) continue;
                    from = reader.BitPosition;
                    if ((baseMask & types[t].Bit) == 0) types[t].ReadFull(ref reader, result.Columns[t], row);
                    else if (reader.ReadBool()) types[t].ReadDelta(ref reader, result.Columns[t], row, baseline.Columns[t], baseRow);
                    else
                    {
                        types[t].Copy(baseline.Columns[t], baseRow, result.Columns[t], row);
                        continue;
                    }
                    if (traffic is not null) Count(types[t], reader.BitPosition);
                }
                baseRow++;
            }
        }
        CopyBaselineBelow(ulong.MaxValue);
        if (despawnIndex != despawns.Length)
            throw new InvalidDataException($"Despawn of Net#{despawns[despawnIndex]}, which is not in the baseline");
        if (reader.BitsRemaining >= 8 || (reader.BitsRemaining > 0 && reader.ReadBits((int)reader.BitsRemaining) != 0))
            throw new InvalidDataException("Trailing data after the snapshot");
        traffic?.Add(NetTraffic.Ids, payload.Length * 8L - componentBits);
        return result;
    }

    private static Snapshot AddChecked(Snapshot s) =>
        s.Count >= MaxEntities ? throw new InvalidDataException("Too many entities in snapshot") : s;

    private static void WriteMask(BitWriter writer, ulong mask, int bits)
    {
        writer.WriteBits((uint)mask, Math.Min(bits, 32));
        if (bits > 32) writer.WriteBits((uint)(mask >> 32), bits - 32);
    }

    private static ulong ReadMask(ref BitReader reader, int bits)
    {
        ulong mask = reader.ReadBits(Math.Min(bits, 32));
        if (bits > 32) mask |= (ulong)reader.ReadBits(bits - 32) << 32;
        return mask;
    }
}
