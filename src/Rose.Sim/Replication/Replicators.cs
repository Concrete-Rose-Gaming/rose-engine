using Rose.Serialization;

namespace Rose.Sim;

/// <summary>Client-side tag: the server says this entity belongs to the local player.</summary>
public struct LocallyOwned;

/// <summary>
/// Captures what one viewer may see of a world. Owner-only components go to the owning client only;
/// server-only components never leave. An <see cref="InterestGrid"/> narrows it to the entities near the viewer.
/// </summary>
public static class SnapshotCapture
{
    /// <summary>Capture every entity with a NetId. <paramref name="viewer"/> 0 sees no owner-only data.</summary>
    public static Snapshot Capture(ReplicationSchema schema, World world, uint tick, uint viewer) => Capture(schema, world, tick, viewer, null);

    internal static Snapshot Capture(ReplicationSchema schema, World world, uint tick, uint viewer, Snapshot? reuse)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(world);
        var ids = world.NetIdValues;
        var entities = world.NetEntities;
        var count = ids.Length;
        var order = new (uint Id, Entity Entity)[count];
        for (var i = 0; i < count; i++) order[i] = (ids[i].Value, entities[i]);
        Array.Sort(order, static (a, b) => a.Id.CompareTo(b.Id));

        var snapshot = Take(reuse, schema, tick, count);
        foreach (var (id, entity) in order) AddRow(snapshot, world, new NetId(id), entity, viewer);
        return snapshot;
    }

    internal static Snapshot Capture(ReplicationSchema schema, World world, uint tick, uint viewer, List<InterestGrid.Seen> seen, Snapshot? before, Snapshot? reuse)
    {
        var snapshot = Take(reuse, schema, tick, seen.Count);
        foreach (var thing in seen)
        {
            if (thing.AsBefore) snapshot.CopyRowFrom(before!, before!.IndexOf(new NetId(thing.Id)));
            else AddRow(snapshot, world, new NetId(thing.Id), thing.Entity, viewer);
        }
        return snapshot;
    }

    private static Snapshot Take(Snapshot? reuse, ReplicationSchema schema, uint tick, int rows)
    {
        if (reuse is null) return new Snapshot(schema, tick, rows);
        reuse.Reuse(tick);
        return reuse;
    }

    private static void AddRow(Snapshot snapshot, World world, NetId id, Entity entity, uint viewer)
    {
        var owned = viewer != 0 && world.TryGet(entity, out NetOwner owner) && owner.ClientId == viewer;
        var row = snapshot.AddRow(id, owned);
        ulong mask = 0;
        foreach (var type in snapshot.Schema.Ordered)
        {
            if (type.Scope == ReplicationScope.ServerOnly) continue;
            if (type.Scope == ReplicationScope.OwnerOnly && !owned) continue;
            if (type.Capture(world, entity, snapshot.Columns[type.Index], row)) mask |= type.Bit;
        }
        snapshot.SetMask(row, mask);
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
    private readonly InterestGrid.Scratch _interest = new();
    private uint _lastTick;
    private System.Numerics.Vector3? _eye;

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

    /// <summary>Whether this client was sent an entity in the last snapshot. Tells who needs to hear of something that happened to it.</summary>
    public bool Sees(NetId id) => Find(_lastTick) is { } last && last.IndexOf(id) >= 0;

    /// <summary>Capture and encode the world for this client. Ticks must increase.</summary>
    /// <param name="interest">Only what is near <paramref name="player"/>, or near where they were last if they are nowhere now. Null for everything.</param>
    public void WriteSnapshot(World world, uint tick, BitWriter writer, InterestGrid? interest = null, Entity player = default)
    {
        if (tick <= _lastTick) throw new ArgumentOutOfRangeException(nameof(tick), $"Tick {tick} is not after {_lastTick}");
        var baseline = Find(AckedTick);
        var before = Find(_lastTick);
        // The one that drops out of the history now gives its memory to the new one, unless it is still being read from.
        var slot = tick % (uint)_history.Length;
        var reuse = _history[slot];
        if (ReferenceEquals(reuse, baseline) || ReferenceEquals(reuse, before)) reuse = null;
        Snapshot current;
        if (interest is null) current = SnapshotCapture.Capture(_schema, world, tick, ClientId, reuse);
        else
        {
            if (interest.TryGetPlace(world, player, out var eye)) _eye = eye;
            interest.Choose(world, ClientId, _eye, before, tick, _interest);
            current = SnapshotCapture.Capture(_schema, world, tick, ClientId, _interest.Result, before, reuse);
        }
        _lastTick = tick;
        writer.Reset();
        SnapshotCodec.Encode(current, baseline, writer);
        _history[slot] = current;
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
    private readonly NetTraffic? _traffic;

    public ClientReplicator(ReplicationSchema schema, World world, int historySize = 128, NetTraffic? traffic = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 2);
        _schema = schema;
        World = world;
        _history = new Snapshot?[historySize];
        _traffic = traffic;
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
            snapshot = SnapshotCodec.Decode(_schema, payload, Find, _traffic);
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

    /// <summary>
    /// The two received snapshots either side of <paramref name="renderTick"/> (a fractional server
    /// tick, usually a little behind the newest) and how far between them it falls, for drawing
    /// remote entities smoothly. Looks at most <paramref name="maxGap"/> ticks either way, so a
    /// lost snapshot or two is bridged. Past the newest snapshot it holds the newest (no extrapolation);
    /// before the oldest it holds the oldest.
    /// </summary>
    public bool TryGetBracket(double renderTick, out Snapshot from, out Snapshot to, out float t, int maxGap = 8)
    {
        from = to = null!;
        t = 0;
        if (Latest is null || double.IsNaN(renderTick)) return false;
        if (renderTick >= Latest.Tick)
        {
            from = to = Latest;
            t = 1;
            return true;
        }
        var floor = (uint)Math.Max(1, Math.Floor(renderTick));
        Snapshot? a = null, b = null;
        for (var k = 0; k <= maxGap && a is null && floor >= (uint)k + 1; k++) a = Find(floor - (uint)k);
        for (var k = 1; k <= maxGap + 1 && b is null; k++) b = Find(floor + (uint)k);
        if (a is null && b is null) return false;
        if (a is null) { from = to = b!; t = 1; return true; }
        if (b is null) { from = to = a; t = 1; return true; }
        from = a;
        to = b;
        t = (float)Math.Clamp((renderTick - a.Tick) / (b.Tick - a.Tick), 0, 1);
        return true;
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
