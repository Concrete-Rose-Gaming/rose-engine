namespace Rose.Sim;

internal abstract class SnapshotColumn
{
    public abstract void Resize(int capacity);
}

internal sealed class SnapshotColumn<T>(int capacity) : SnapshotColumn where T : unmanaged
{
    private T[]? _values;
    private int _capacity = capacity;

    /// <summary>Made when the first entity has one: most kinds of component are on few entities, and many snapshots are kept.</summary>
    public T[] Values => _values ??= new T[_capacity];

    public override void Resize(int capacity)
    {
        _capacity = capacity;
        if (_values is not null) Array.Resize(ref _values, capacity);
    }
}

/// <summary>
/// The replicated state of a world at one tick, as one viewer may see it: entities sorted by NetId,
/// a component mask per entity, and quantized component values in one column per schema type.
/// Snapshots don't change once built; they are the baselines deltas are encoded against.
/// </summary>
public sealed class Snapshot
{
    private NetId[] _ids;
    private ulong[] _masks;
    private bool[] _owned;
    internal readonly SnapshotColumn[] Columns;

    internal Snapshot(ReplicationSchema schema, uint tick, int capacity)
    {
        Schema = schema;
        Tick = tick;
        capacity = Math.Max(capacity, 4);
        _ids = new NetId[capacity];
        _masks = new ulong[capacity];
        _owned = new bool[capacity];
        var types = schema.Ordered;
        Columns = new SnapshotColumn[types.Length];
        for (var i = 0; i < types.Length; i++) Columns[i] = types[i].CreateColumn(capacity);
    }

    public ReplicationSchema Schema { get; }
    public uint Tick { get; private set; }
    public int Count { get; private set; }

    public NetId IdAt(int row) => _ids[row];
    public ulong MaskAt(int row) => _masks[row];
    /// <summary>True if the viewer this snapshot was built for owns the entity.</summary>
    public bool OwnedAt(int row) => _owned[row];

    /// <summary>Use the memory of a snapshot nobody needs any more for a new one.</summary>
    internal void Reuse(uint tick)
    {
        Tick = tick;
        Count = 0;
    }

    internal int AddRow(NetId id, bool owned)
    {
        if (Count == _ids.Length)
        {
            var capacity = _ids.Length * 2;
            Array.Resize(ref _ids, capacity);
            Array.Resize(ref _masks, capacity);
            Array.Resize(ref _owned, capacity);
            foreach (var c in Columns) c.Resize(capacity);
        }
        var row = Count++;
        _ids[row] = id;
        _masks[row] = 0;
        _owned[row] = owned;
        return row;
    }

    internal void SetMask(int row, ulong mask) => _masks[row] = mask;

    /// <summary>Row of <paramref name="id"/>, or -1.</summary>
    public int IndexOf(NetId id)
    {
        int lo = 0, hi = Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var v = _ids[mid].Value;
            if (v == id.Value) return mid;
            if (v < id.Value) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    public bool TryGet<T>(NetId id, out T value) where T : unmanaged, IReplicatedComponent<T>
    {
        var row = IndexOf(id);
        var type = Schema.IndexOf<T>();
        if (row >= 0 && type >= 0 && (_masks[row] & (1UL << type)) != 0)
        {
            value = ((SnapshotColumn<T>)Columns[type]).Values[row];
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>True if the two rows replicate identically (ownership, component set and values).</summary>
    internal static bool RowsEqual(Snapshot a, int rowA, Snapshot b, int rowB)
    {
        if (a._owned[rowA] != b._owned[rowB]) return false;
        var mask = a._masks[rowA];
        if (mask != b._masks[rowB]) return false;
        var types = a.Schema.Ordered;
        for (var t = 0; t < types.Length; t++)
            if ((mask & types[t].Bit) != 0 && !types[t].Equal(a.Columns[t], rowA, b.Columns[t], rowB))
                return false;
        return true;
    }

    /// <summary>Copy a row (all columns) from another snapshot of the same schema.</summary>
    internal int CopyRowFrom(Snapshot source, int sourceRow)
    {
        var row = AddRow(source._ids[sourceRow], source._owned[sourceRow]);
        var mask = source._masks[sourceRow];
        _masks[row] = mask;
        var types = Schema.Ordered;
        for (var t = 0; t < types.Length; t++)
            if ((mask & types[t].Bit) != 0) types[t].Copy(source.Columns[t], sourceRow, Columns[t], row);
        return row;
    }
}
