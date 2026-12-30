namespace Rose;

/// <summary>
/// Opaque reference to a resource owned by a <see cref="HandlePool{T}"/> (design constraint 2).
/// Index plus generation: a stale handle is detectable rather than silently wrong.
/// Generation 0 is never issued, so <c>default</c> is always the invalid handle.
/// </summary>
/// <param name="Index">Which place in the pool.</param>
/// <param name="Generation">How often that place was used, so that an old handle to it is noticed.</param>
public readonly record struct Handle<T>(uint Index, uint Generation)
{
    /// <summary>Whether it was given out by a pool. It may still be stale: ask the pool with <see cref="HandlePool{T}.Contains"/>.</summary>
    public bool IsValid => Generation != 0;
    /// <summary>A handle to nothing.</summary>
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

    /// <summary>How many things are in the pool.</summary>
    public int Count { get; private set; }

    /// <summary>Put something into the pool.</summary>
    /// <param name="item">What to keep. The pool holds on to it until <see cref="Remove"/>.</param>
    /// <returns>The handle to get it back with.</returns>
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

    /// <summary>Get what a handle stands for, without an error when it is gone.</summary>
    /// <param name="handle">A handle that <see cref="Add"/> gave.</param>
    /// <param name="value">What it stands for, when the result is true.</param>
    /// <returns>False when the handle is stale or invalid.</returns>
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

    /// <summary>Get what a handle stands for. Throws an InvalidOperationException when it is stale or invalid.</summary>
    /// <param name="handle">A handle that <see cref="Add"/> gave.</param>
    public T Get(Handle<T> handle) =>
        TryGet(handle, out var value) ? value : throw new InvalidOperationException($"Stale or invalid handle {handle}");

    /// <summary>Whether what the handle stands for is still in the pool.</summary>
    /// <param name="handle">The handle to ask about.</param>
    public bool Contains(Handle<T> handle) => TryGet(handle, out _);

    /// <summary>Swap the value behind a live handle. Used by hot reload: nothing else needs patching.</summary>
    /// <param name="handle">The handle, which goes on working and stands for the new value.</param>
    /// <param name="newValue">What it stands for from now on.</param>
    /// <returns>What it stood for before. Free that yourself if it has to be.</returns>
    public T Replace(Handle<T> handle, T newValue)
    {
        ArgumentNullException.ThrowIfNull(newValue);
        var old = Get(handle);
        _items[handle.Index] = newValue;
        return old;
    }

    /// <summary>Take something out of the pool. Its handles are stale from then on. Throws when the handle was stale already.</summary>
    /// <param name="handle">The handle of what to take out.</param>
    /// <returns>What was taken out. Free it yourself if it has to be.</returns>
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

    /// <summary>Everything in the pool, with its handle. Do not add or remove while going through it.</summary>
    public IEnumerable<(Handle<T> Handle, T Value)> Entries()
    {
        for (uint i = 0; i < _count; i++)
        {
            if (_items[i] is { } item)
                yield return (new Handle<T>(i, _generations[i]), item);
        }
    }
}
