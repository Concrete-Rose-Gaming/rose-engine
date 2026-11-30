using System.Runtime.CompilerServices;

namespace Rose.Sim;

/// <summary>Type-erased view of a store, so the world can strip a destroyed entity from every store.</summary>
public interface IComponentStore
{
    Type ComponentType { get; }
    int Count { get; }
    bool Contains(uint entityIndex);
    bool Remove(uint entityIndex);
}

/// <summary>Process-wide dense id per component type, used to index a world's store table.</summary>
internal static class ComponentTypeIds
{
    private static int _next;
    internal static int Next() => Interlocked.Increment(ref _next) - 1;
}

internal static class ComponentTypeId<T> where T : struct
{
    internal static readonly int Value = ComponentTypeIds.Next();
}

/// <summary>
/// Sparse-set storage for one component type. Values are packed densely (fast iteration, cache
/// friendly); a sparse array maps entity index to dense slot. Removal swaps the last value into the
/// hole, so iteration order is stable only between structural changes.
/// </summary>
public sealed class ComponentStore<T> : IComponentStore where T : struct
{
    // _sparse[entityIndex] = dense slot + 1; 0 means absent.
    private int[] _sparse = new int[64];
    private Entity[] _entities = new Entity[16];
    private T[] _values = new T[16];

    public Type ComponentType => typeof(T);
    public int Count { get; private set; }

    /// <summary>Entities holding this component, in dense order. Valid until the next structural change.</summary>
    public ReadOnlySpan<Entity> Entities => _entities.AsSpan(0, Count);
    /// <summary>Component values in dense order, parallel to <see cref="Entities"/>.</summary>
    public Span<T> Values => _values.AsSpan(0, Count);

    public bool Contains(uint entityIndex) => entityIndex < (uint)_sparse.Length && _sparse[entityIndex] != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetSlot(uint entityIndex, out int slot)
    {
        if (entityIndex < (uint)_sparse.Length)
        {
            slot = _sparse[entityIndex] - 1;
            return slot >= 0;
        }
        slot = -1;
        return false;
    }

    internal ref T ValueAt(int slot) => ref _values[slot];
    internal Entity EntityAt(int slot) => _entities[slot];

    /// <summary>Add or overwrite. Returns true if the component was newly added.</summary>
    internal bool Set(Entity entity, in T value)
    {
        if (TryGetSlot(entity.Index, out var slot))
        {
            _values[slot] = value;
            _entities[slot] = entity;
            return false;
        }
        if (entity.Index >= (uint)_sparse.Length)
            Array.Resize(ref _sparse, (int)Math.Max(entity.Index + 1, (uint)_sparse.Length * 2));
        if (Count == _values.Length)
        {
            Array.Resize(ref _values, _values.Length * 2);
            Array.Resize(ref _entities, _entities.Length * 2);
        }
        _values[Count] = value;
        _entities[Count] = entity;
        Count++;
        _sparse[entity.Index] = Count;
        return true;
    }

    internal ref T Get(uint entityIndex)
    {
        if (!TryGetSlot(entityIndex, out var slot)) return ref Unsafe.NullRef<T>();
        return ref _values[slot];
    }

    public bool Remove(uint entityIndex)
    {
        if (!TryGetSlot(entityIndex, out var slot)) return false;
        var last = Count - 1;
        if (slot != last)
        {
            _values[slot] = _values[last];
            _entities[slot] = _entities[last];
            _sparse[_entities[slot].Index] = slot + 1;
        }
        _values[last] = default;
        _entities[last] = default;
        _sparse[entityIndex] = 0;
        Count--;
        return true;
    }
}
