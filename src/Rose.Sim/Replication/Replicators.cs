using Rose.Serialization;

namespace Rose.Sim;

/// <summary>Client-side tag: the server says this entity belongs to the local player.</summary>
public struct LocallyOwned;

/// <summary>
/// Captures what one viewer may see of a world. Owner-only components go to the owning client only;
/// server-only components never leave. Interest management (M5) narrows the entity set here.
/// </summary>
public static class SnapshotCapture
{
    /// <summary>Capture every entity with a NetId. <paramref name="viewer"/> 0 sees no owner-only data.</summary>
    public static Snapshot Capture(ReplicationSchema schema, World world, uint tick, uint viewer)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(world);
        var types = schema.Ordered;
        var ids = world.NetIdValues;
        var entities = world.NetEntities;
        var count = ids.Length;
        var order = new (uint Id, Entity Entity)[count];
        for (var i = 0; i < count; i++) order[i] = (ids[i].Value, entities[i]);
        Array.Sort(order, static (a, b) => a.Id.CompareTo(b.Id));

        var snapshot = new Snapshot(schema, tick, count);
        foreach (var (id, entity) in order)
        {
            var owned = viewer != 0 && world.TryGet(entity, out NetOwner owner) && owner.ClientId == viewer;
            var row = snapshot.AddRow(new NetId(id), owned);
            ulong mask = 0;
            foreach (var type in types)
            {
                if (type.Scope == ReplicationScope.ServerOnly) continue;
                if (type.Scope == ReplicationScope.OwnerOnly && !owned) continue;
                if (type.Capture(world, entity, snapshot.Columns[type.Index], row)) mask |= type.Bit;
            }
            snapshot.SetMask(row, mask);
        }
        return snapshot;
    }
}

/// <summary>
/// Server end of one client's replication. Each tick, <see cref="WriteSnapshot"/> captures the world
/// for this client and encodes it against the newest snapshot the client acknowledged (or in full
/// when there is none). Snapshots are meant for an unreliable channel: a lost one costs nothing,
/// because the next is still encoded against the last acknowledged state.
/// </summary>
public sealed class ServerReplicator
{
    private readonly ReplicationSchema _schema;
    private readonly Snapshot?[] _history;
    private uint _lastTick;

    public ServerReplicator(ReplicationSchema schema, uint clientId, int historySize = 64)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 2);
        _schema = schema;
        ClientId = clientId;
        _history = new Snapshot?[historySize];
    }

    public uint ClientId { get; }
    /// <summary>Newest tick the client confirmed it decoded. 0 until the first ack.</summary>
    public uint AckedTick { get; private set; }
    public int LastPayloadBytes { get; private set; }
    public bool LastWasFull { get; private set; }
    public long TotalBytes { get; private set; }

    /// <summary>Capture and encode the world for this client. Ticks must increase.</summary>
    public void WriteSnapshot(World world, uint tick, BitWriter writer)
    {
        if (tick <= _lastTick) throw new ArgumentOutOfRangeException(nameof(tick), $"Tick {tick} is not after {_lastTick}");
        _lastTick = tick;
        var current = SnapshotCapture.Capture(_schema, world, tick, ClientId);
        var baseline = Find(AckedTick);
        writer.Reset();
        SnapshotCodec.Encode(current, baseline, writer);
        _history[tick % (uint)_history.Length] = current;
        LastPayloadBytes = writer.ByteLength;
        LastWasFull = baseline is null;
        TotalBytes += LastPayloadBytes;
    }

    /// <summary>The client decoded <paramref name="tick"/>. Old, unknown or duplicate acks are ignored.</summary>
    public void Acknowledge(uint tick)
    {
        if (tick > AckedTick && Find(tick) is not null) AckedTick = tick;
    }

    private Snapshot? Find(uint tick)
    {
        if (tick == 0) return null;
        var s = _history[tick % (uint)_history.Length];
        return s is not null && s.Tick == tick ? s : null;
    }
}

public enum ReceiveResult
{
    /// <summary>Decoded and applied to the world.</summary>
    Applied,
    /// <summary>Older than (or the same as) what was already applied: ignored.</summary>
    Stale,
    /// <summary>Encoded against a baseline this client no longer holds: ignored; the next full one will land.</summary>
    MissingBaseline,
}

/// <summary>
/// Client end of replication. Decodes snapshots, keeps recent ones as baselines (and for
/// interpolation), and mirrors the newest into the client's world: spawning and destroying local
/// entities by NetId, and setting or removing replicated components. Client-only components on
/// those entities are left alone.
/// </summary>
public sealed class ClientReplicator
{
    private readonly ReplicationSchema _schema;
    private readonly Snapshot?[] _history;

    public ClientReplicator(ReplicationSchema schema, World world, int historySize = 128)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 2);
        _schema = schema;
        World = world;
        _history = new Snapshot?[historySize];
    }

    public World World { get; }
    /// <summary>The newest snapshot applied to the world.</summary>
    public Snapshot? Latest { get; private set; }
    /// <summary>The snapshot applied before <see cref="Latest"/>, for interpolation.</summary>
    public Snapshot? Previous { get; private set; }
    /// <summary>The tick to acknowledge to the server.</summary>
    public uint AckTick => Latest?.Tick ?? 0;

    public event Action<Entity, NetId>? Spawned;
    public event Action<Entity, NetId>? Despawning;

    /// <summary>Throws <see cref="InvalidDataException"/> on a malformed payload (the caller should drop the connection).</summary>
    public ReceiveResult Receive(ReadOnlySpan<byte> payload)
    {
        var (tick, _) = SnapshotCodec.PeekHeader(payload);
        if (Latest is not null && tick <= Latest.Tick) return ReceiveResult.Stale;
        Snapshot snapshot;
        try
        {
            snapshot = SnapshotCodec.Decode(_schema, payload, Find);
        }
        catch (MissingBaselineException)
        {
            return ReceiveResult.MissingBaseline;
        }
        _history[tick % (uint)_history.Length] = snapshot;
        Apply(snapshot);
        Previous = Latest;
        Latest = snapshot;
        return ReceiveResult.Applied;
    }

    public Snapshot? Find(uint tick)
    {
        if (tick == 0) return null;
        var s = _history[tick % (uint)_history.Length];
        return s is not null && s.Tick == tick ? s : null;
    }

    private void Apply(Snapshot next)
    {
        var world = World;
        var types = _schema.Ordered;
        var prev = Latest;
        var prevCount = prev?.Count ?? 0;
        var p = 0;
        for (var row = 0; row < next.Count; row++)
        {
            var id = next.IdAt(row);
            // Entities that were in the previous snapshot but not this one: destroy.
            while (p < prevCount && prev!.IdAt(p).Value < id.Value) Despawn(prev.IdAt(p++));
            var inPrev = p < prevCount && prev!.IdAt(p).Value == id.Value;

            if (!world.TryGetEntity(id, out var entity))
            {
                // New, or destroyed locally since: (re)create it from the full row.
                entity = world.Create();
                world.BindNetId(entity, id);
                ApplyRow(next, row, entity, types, null, -1);
                Spawned?.Invoke(entity, id);
            }
            else if (!inPrev || !Snapshot.RowsEqual(next, row, prev!, p) || !InSync(next, row, entity, types))
            {
                ApplyRow(next, row, entity, types, inPrev ? prev : null, inPrev ? p : -1);
            }
            if (inPrev) p++;
        }
        while (p < prevCount) Despawn(prev!.IdAt(p++));
    }

    private void ApplyRow(Snapshot next, int row, Entity entity, ReadOnlySpan<ReplicatedType> types, Snapshot? prev, int prevRow)
    {
        var world = World;
        var mask = next.MaskAt(row);
        var prevMask = prev?.MaskAt(prevRow) ?? 0;
        for (var t = 0; t < types.Length; t++)
        {
            var type = types[t];
            if ((mask & type.Bit) != 0)
            {
                // A component the local code removed (or never had) is restored even if the value did not change.
                if (prev is not null && (prevMask & type.Bit) != 0 && type.Equal(next.Columns[t], row, prev.Columns[t], prevRow) && type.Has(world, entity))
                    continue;
                type.ApplyTo(world, entity, next.Columns[t], row);
            }
            else if (prev is null || (prevMask & type.Bit) != 0)
            {
                type.RemoveFrom(world, entity);
            }
        }
        if (next.OwnedAt(row)) world.Set(entity, default(LocallyOwned));
        else world.Remove<LocallyOwned>(entity);
    }

    // Unchanged on the wire, but local code may have removed a replicated component or the ownership tag.
    private bool InSync(Snapshot next, int row, Entity entity, ReadOnlySpan<ReplicatedType> types)
    {
        var mask = next.MaskAt(row);
        for (var t = 0; t < types.Length; t++)
            if ((mask & types[t].Bit) != 0 && !types[t].Has(World, entity)) return false;
        return next.OwnedAt(row) == World.Has<LocallyOwned>(entity);
    }

    private void Despawn(NetId id)
    {
        if (!World.TryGetEntity(id, out var entity)) return;
        Despawning?.Invoke(entity, id);
        World.Destroy(entity);
    }
}
