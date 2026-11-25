namespace Rose;

/// <summary>
/// Opaque reference to a resource owned by a <see cref="HandlePool{T}"/> (design constraint 2).
/// Index plus generation: a stale handle is detectable rather than silently wrong.
/// Generation 0 is never issued, so <c>default</c> is always the invalid handle.
/// </summary>
public readonly record struct Handle<T>(uint Index, uint Generation)
{
    public bool IsValid => Generation != 0;
    public static Handle<T> Invalid => default;
    public override string ToString() => IsValid ? $"{typeof(T).Name}#{Index}.{Generation}" : $"{typeof(T).Name}#invalid";
}

/// <summary>
/// Slot table resolving handles to values. Replacing a slot in place (hot reload) keeps every
/// outstanding handle pointing at the new value; freeing a slot bumps its generation so old
/// handles stop resolving.
/// </summary>
public sealed class HandlePool<T> where T : class
{
    private T?[] _items = new T?[16];
    private uint[] _generations = new uint[16];
    private readonly Stack<uint> _free = new();
    private uint _count;

    public int Count { get; private set; }

    public Handle<T> Add(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        uint index;
        if (_free.Count > 0)
        {
            index = _free.Pop();
        }
        else
        {
            index = _count++;
            if (index >= _items.Length)
            {
                Array.Resize(ref _items, _items.Length * 2);
                Array.Resize(ref _generations, _generations.Length * 2);
            }
            _generations[index] = 1;
        }
        _items[index] = item;
        Count++;
        return new Handle<T>(index, _generations[index]);
    }

    public bool TryGet(Handle<T> handle, out T value)
    {
        if (handle.Generation != 0 && handle.Index < _count && _generations[handle.Index] == handle.Generation && _items[handle.Index] is { } item)
        {
            value = item;
            return true;
        }
        value = null!;
        return false;
    }

    public T Get(Handle<T> handle) =>
        TryGet(handle, out var value) ? value : throw new InvalidOperationException($"Stale or invalid handle {handle}");

    public bool Contains(Handle<T> handle) => TryGet(handle, out _);

    /// <summary>Swap the value behind a live handle. Used by hot reload: nothing else needs patching.</summary>
    public T Replace(Handle<T> handle, T newValue)
    {
        ArgumentNullException.ThrowIfNull(newValue);
        var old = Get(handle);
        _items[handle.Index] = newValue;
        return old;
    }

    public T Remove(Handle<T> handle)
    {
        var old = Get(handle);
        _items[handle.Index] = null;
        // Skip 0 on wrap so a recycled slot can never produce the invalid generation.
        var next = _generations[handle.Index] + 1;
        _generations[handle.Index] = next == 0 ? 1 : next;
        _free.Push(handle.Index);
        Count--;
        return old;
    }

    public IEnumerable<(Handle<T> Handle, T Value)> Entries()
    {
        for (uint i = 0; i < _count; i++)
        {
            if (_items[i] is { } item)
                yield return (new Handle<T>(i, _generations[i]), item);
        }
    }
}
