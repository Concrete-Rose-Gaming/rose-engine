using Rose.Serialization;

namespace Rose.Sim;

/// <summary>
/// The list of replicated component types both ends agree on. Register the same types on client and
/// server (the generator emits a <c>RegisterReplicatedComponents</c> helper per assembly), then compare
/// <see cref="Fingerprint"/> in the handshake. Types are ordered by wire id, so registration order
/// does not matter. The schema freezes the first time a snapshot uses it.
/// </summary>
public sealed class ReplicationSchema
{
    /// <summary>Component presence travels as a 64-bit mask per entity.</summary>
    public const int MaxTypes = 64;

    private readonly List<ReplicatedType> _pending = new();
    private ReplicatedType[] _types = [];
    private readonly Dictionary<ushort, int> _indexById = new();
    private readonly List<uint> _content = new();
    private bool _frozen;
    private uint _fingerprint;

    public ReplicationSchema Register<T>() where T : unmanaged, IReplicatedComponent<T>
    {
        if (_frozen) throw new InvalidOperationException("The schema is frozen: register every component before the first snapshot");
        var id = T.ReplicationId;
        if (id == 0) throw new InvalidOperationException($"{T.ReplicationName} has replication id 0");
        foreach (var existing in _pending)
        {
            if (existing.Id != id) continue;
            if (existing.Name == T.ReplicationName) return this; // registered twice: harmless
            throw new InvalidOperationException(
                $"Replication id collision: {existing.Name} and {T.ReplicationName} both use {id}. Give one an explicit [Replicated(Id = ...)]");
        }
        if (_pending.Count == MaxTypes) throw new InvalidOperationException($"At most {MaxTypes} replicated component types");
        _pending.Add(new ReplicatedType<T>());
        return this;
    }

    /// <summary>
    /// Fold shared content into <see cref="Fingerprint"/>, such as a map's hash: a client that predicts against
    /// other walls than the server's is then refused at the door instead of being corrected forever.
    /// </summary>
    public ReplicationSchema RequireContent(uint contentHash)
    {
        if (_frozen) throw new InvalidOperationException("The schema is frozen: add content before the first snapshot");
        _content.Add(contentHash);
        return this;
    }

    public int Count { get { Freeze(); return _types.Length; } }

    /// <summary>Hash of every type's id, name, scope and field layout, and any required content. Different on either end means incompatible builds.</summary>
    public uint Fingerprint { get { Freeze(); return _fingerprint; } }

    public IEnumerable<(ushort Id, string Name, ReplicationScope Scope)> Types()
    {
        Freeze();
        return _types.Select(t => (t.Id, t.Name, t.Scope));
    }

    internal ReadOnlySpan<ReplicatedType> Ordered { get { Freeze(); return _types; } }

    internal int IndexOf<T>() where T : unmanaged, IReplicatedComponent<T>
    {
        Freeze();
        return _indexById.TryGetValue(T.ReplicationId, out var i) ? i : -1;
    }

    internal void Freeze()
    {
        if (_frozen) return;
        _frozen = true;
        _types = _pending.OrderBy(t => t.Id).ToArray();
        var hash = 2166136261u;
        for (var i = 0; i < _types.Length; i++)
        {
            var t = _types[i];
            t.Index = i;
            _indexById[t.Id] = i;
            hash = StableHash.Combine(hash, t.Id);
            hash = StableHash.Fnv1a32(t.Name, hash);
            hash = StableHash.Combine(hash, (uint)t.Scope);
            hash = StableHash.Combine(hash, t.LayoutHash);
        }
        foreach (var content in _content) hash = StableHash.Combine(hash, content);
        _fingerprint = hash;
    }
}

/// <summary>Type-erased operations on one replicated component type, implemented once generically.</summary>
internal abstract class ReplicatedType
{
    public abstract ushort Id { get; }
    public abstract string Name { get; }
    public abstract ReplicationScope Scope { get; }
    public abstract uint LayoutHash { get; }
    public int Index { get; set; }
    public ulong Bit => 1UL << Index;

    public abstract SnapshotColumn CreateColumn(int capacity);
    /// <summary>Copy the (quantized) component into the column row. False if the entity lacks it.</summary>
    public abstract bool Capture(World world, Entity entity, SnapshotColumn column, int row);
    public abstract bool Equal(SnapshotColumn a, int rowA, SnapshotColumn b, int rowB);
    public abstract void Copy(SnapshotColumn source, int sourceRow, SnapshotColumn target, int targetRow);
    public abstract void WriteFull(BitWriter writer, SnapshotColumn column, int row);
    public abstract void WriteDelta(BitWriter writer, SnapshotColumn column, int row, SnapshotColumn baseline, int baselineRow);
    public abstract void ReadFull(ref BitReader reader, SnapshotColumn column, int row);
    public abstract void ReadDelta(ref BitReader reader, SnapshotColumn column, int row, SnapshotColumn baseline, int baselineRow);
    public abstract void ApplyTo(World world, Entity entity, SnapshotColumn column, int row);
    public abstract void RemoveFrom(World world, Entity entity);
    public abstract bool Has(World world, Entity entity);
}

internal sealed class ReplicatedType<T> : ReplicatedType where T : unmanaged, IReplicatedComponent<T>
{
    public override ushort Id => T.ReplicationId;
    public override string Name => T.ReplicationName;
    public override ReplicationScope Scope => T.ReplicationScope;
    public override uint LayoutHash => T.ReplicationLayoutHash;

    private static T[] V(SnapshotColumn c) => ((SnapshotColumn<T>)c).Values;

    public override SnapshotColumn CreateColumn(int capacity) => new SnapshotColumn<T>(capacity);

    public override bool Capture(World world, Entity entity, SnapshotColumn column, int row)
    {
        if (!world.TryGet(entity, out T value)) return false;
        V(column)[row] = T.Quantize(value);
        return true;
    }

    public override bool Equal(SnapshotColumn a, int rowA, SnapshotColumn b, int rowB) => T.ReplicatedEquals(V(a)[rowA], V(b)[rowB]);
    public override void Copy(SnapshotColumn source, int sourceRow, SnapshotColumn target, int targetRow) => V(target)[targetRow] = V(source)[sourceRow];
    public override void WriteFull(BitWriter writer, SnapshotColumn column, int row) => T.WriteDelta(writer, V(column)[row], default);
    public override void WriteDelta(BitWriter writer, SnapshotColumn column, int row, SnapshotColumn baseline, int baselineRow) =>
        T.WriteDelta(writer, V(column)[row], V(baseline)[baselineRow]);

    public override void ReadFull(ref BitReader reader, SnapshotColumn column, int row)
    {
        var value = default(T);
        T.ReadDelta(ref reader, ref value);
        V(column)[row] = value;
    }

    public override void ReadDelta(ref BitReader reader, SnapshotColumn column, int row, SnapshotColumn baseline, int baselineRow)
    {
        var value = V(baseline)[baselineRow];
        T.ReadDelta(ref reader, ref value);
        V(column)[row] = value;
    }

    public override void ApplyTo(World world, Entity entity, SnapshotColumn column, int row) => world.Set(entity, V(column)[row]);
    public override void RemoveFrom(World world, Entity entity) => world.Remove<T>(entity);
    public override bool Has(World world, Entity entity) => world.Has<T>(entity);
}
