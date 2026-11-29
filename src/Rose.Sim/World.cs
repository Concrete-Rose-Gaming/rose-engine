using System.Runtime.CompilerServices;

namespace Rose.Sim;

/// <summary>
/// The entity world: entities are index + generation, components are plain structs held in one
/// sparse set per type. The same class runs on the server (authoritative), on the client (fed by
/// replication), and in tests. Not thread-safe; one world belongs to one simulation thread.
/// </summary>
/// <remarks>
/// Structural changes (create, destroy, add or remove a component) while iterating a query are
/// allowed only for the entity being visited: destroying it, or removing one of its components.
/// Anything else (spawning, adding components) belongs after the loop or in a <see cref="CommandBuffer"/>.
/// </remarks>
public sealed class World
{
    private uint[] _generations = new uint[64];
    private bool[] _alive = new bool[64];
    private readonly Stack<uint> _free = new();
    private uint _highWater;
    private IComponentStore?[] _stores = new IComponentStore?[16];
    private readonly List<IComponentStore> _storeList = new();

    // NetIds live outside the generic component API, so nothing but AssignNetId, BindNetId and Destroy can change them.
    private readonly ComponentStore<NetId> _netIds = new();
    private readonly Dictionary<uint, Entity> _byNetId = new();
    private uint _nextNetId = 1;

    public int Count { get; private set; }

    /// <summary>Every store this world has created, in creation order.</summary>
    public IReadOnlyList<IComponentStore> Stores => _storeList;

    // ---- entities ----

    public Entity Create()
    {
        uint index;
        if (_free.Count > 0)
        {
            index = _free.Pop();
        }
        else
        {
            index = _highWater++;
            if (index >= _generations.Length)
            {
                Array.Resize(ref _generations, _generations.Length * 2);
                Array.Resize(ref _alive, _alive.Length * 2);
            }
            _generations[index] = 1;
        }
        _alive[index] = true;
        Count++;
        return new Entity(index, _generations[index]);
    }

    public bool IsAlive(Entity entity) =>
        entity.Generation != 0 && entity.Index < _highWater && _alive[entity.Index] && _generations[entity.Index] == entity.Generation;

    /// <summary>Destroy an entity and every component on it. Returns false if it was already gone.</summary>
    public bool Destroy(Entity entity)
    {
        if (!IsAlive(entity)) return false;
        if (_netIds.TryGetSlot(entity.Index, out var netSlot)) _byNetId.Remove(_netIds.ValueAt(netSlot).Value);
        _netIds.Remove(entity.Index);
        foreach (var store in _storeList) store.Remove(entity.Index);
        _alive[entity.Index] = false;
        var next = _generations[entity.Index] + 1;
        _generations[entity.Index] = next == 0 ? 1 : next;
        _free.Push(entity.Index);
        Count--;
        return true;
    }

    /// <summary>All live entities, in index order. Allocates nothing; do not change structure while enumerating.</summary>
    public IEnumerable<Entity> Entities()
    {
        for (uint i = 0; i < _highWater; i++)
            if (_alive[i]) yield return new Entity(i, _generations[i]);
    }

    // ---- components ----

    public ComponentStore<T> Store<T>() where T : struct
    {
        NotNetId<T>();
        var id = ComponentTypeId<T>.Value;
        if (id >= _stores.Length) Array.Resize(ref _stores, Math.Max(id + 1, _stores.Length * 2));
        if (_stores[id] is ComponentStore<T> existing) return existing;
        var store = new ComponentStore<T>();
        _stores[id] = store;
        _storeList.Add(store);
        return store;
    }

    /// <summary>The store if this world has ever used <typeparamref name="T"/>, without creating it.</summary>
    public ComponentStore<T>? TryStore<T>() where T : struct
    {
        NotNetId<T>();
        var id = ComponentTypeId<T>.Value;
        return id < _stores.Length ? _stores[id] as ComponentStore<T> : null;
    }

    /// <summary>Add or overwrite a component.</summary>
    public void Set<T>(Entity entity, in T value) where T : struct
    {
        ThrowIfDead(entity);
        Store<T>().Set(entity, value);
    }

    /// <summary>Add a component; throws if the entity already has one.</summary>
    public void Add<T>(Entity entity, in T value) where T : struct
    {
        ThrowIfDead(entity);
        if (Has<T>(entity)) throw new InvalidOperationException($"{entity} already has {typeof(T).Name}");
        Set(entity, value);
    }

    public bool Has<T>(Entity entity) where T : struct =>
        typeof(T) == typeof(NetId) ? GetNetId(entity).IsValid
        : IsAlive(entity) && TryStore<T>() is { } store && store.Contains(entity.Index);

    /// <summary>Reference to the component, for reading and writing in place. Throws if missing.</summary>
    public ref T Get<T>(Entity entity) where T : struct
    {
        ThrowIfDead(entity);
        var store = TryStore<T>();
        if (store is not null)
        {
            ref var value = ref store.Get(entity.Index);
            if (!Unsafe.IsNullRef(ref value)) return ref value;
        }
        throw new InvalidOperationException($"{entity} has no {typeof(T).Name}");
    }

    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        if (IsAlive(entity) && TryStore<T>() is { } store && store.TryGetSlot(entity.Index, out var slot))
        {
            value = store.ValueAt(slot);
            return true;
        }
        value = default;
        return false;
    }

    public bool Remove<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) return false;
        return TryStore<T>() is { } store && store.Remove(entity.Index);
    }

    // ---- queries ----

    public Query<T1> Query<T1>() where T1 : struct => new(Store<T1>());
    public Query<T1, T2> Query<T1, T2>() where T1 : struct where T2 : struct => new(Store<T1>(), Store<T2>());
    public Query<T1, T2, T3> Query<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct =>
        new(Store<T1>(), Store<T2>(), Store<T3>());

    // ---- network identity ----

    /// <summary>Server side: give an entity a fresh NetId so it replicates. Ids are never reused.</summary>
    public NetId AssignNetId(Entity entity)
    {
        ThrowIfDead(entity);
        if (_netIds.TryGetSlot(entity.Index, out var slot)) return _netIds.ValueAt(slot);
        // Skip ids already taken by BindNetId (a world can mix both, e.g. listen mode).
        while (_nextNetId != 0 && _byNetId.ContainsKey(_nextNetId)) _nextNetId++;
        if (_nextNetId == 0) throw new InvalidOperationException("NetId space exhausted");
        var id = new NetId(_nextNetId++);
        _byNetId.Add(id.Value, entity);
        _netIds.Set(entity, id);
        return id;
    }

    /// <summary>Client side: tie a local entity to the NetId the server chose.</summary>
    public void BindNetId(Entity entity, NetId id)
    {
        ThrowIfDead(entity);
        if (!id.IsValid) throw new ArgumentException("Invalid NetId", nameof(id));
        if (_netIds.Contains(entity.Index)) throw new InvalidOperationException($"{entity} already has a NetId");
        if (_byNetId.ContainsKey(id.Value)) throw new InvalidOperationException($"{id} is already bound");
        _byNetId.Add(id.Value, entity);
        _netIds.Set(entity, id);
    }

    public bool TryGetEntity(NetId id, out Entity entity) => _byNetId.TryGetValue(id.Value, out entity);

    /// <summary>The entity's NetId, or the invalid NetId if it has none.</summary>
    public NetId GetNetId(Entity entity) =>
        IsAlive(entity) && _netIds.TryGetSlot(entity.Index, out var slot) ? _netIds.ValueAt(slot) : default;

    /// <summary>Entities with a NetId, parallel to <see cref="NetIdValues"/>. Read-only: valid until the next structural change.</summary>
    public ReadOnlySpan<Entity> NetEntities => _netIds.Entities;
    public ReadOnlySpan<NetId> NetIdValues => _netIds.Values;

    public int NetEntityCount => _byNetId.Count;

    private static void NotNetId<T>()
    {
        if (typeof(T) == typeof(NetId))
            throw new InvalidOperationException("NetIds are managed by the world: use AssignNetId, BindNetId, GetNetId and TryGetEntity");
    }

    private void ThrowIfDead(Entity entity)
    {
        if (!IsAlive(entity)) throw new InvalidOperationException($"{entity} is not alive");
    }
}

/// <summary>Records structural changes during a query and applies them afterwards, in order.</summary>
public sealed class CommandBuffer
{
    private readonly List<Action<World>> _commands = new();

    public void Destroy(Entity entity) => _commands.Add(w => w.Destroy(entity));
    public void Set<T>(Entity entity, T value) where T : struct => _commands.Add(w => { if (w.IsAlive(entity)) w.Set(entity, value); });
    public void Remove<T>(Entity entity) where T : struct => _commands.Add(w => w.Remove<T>(entity));
    public void Spawn(Action<World, Entity> init) => _commands.Add(w => init(w, w.Create()));

    public int Count => _commands.Count;

    public void Playback(World world)
    {
        // Commands may enqueue more commands; run until drained. If one throws, the ones already run
        // (and the one that threw) are dropped, so a retry never repeats them.
        var i = 0;
        try
        {
            for (; i < _commands.Count; i++) _commands[i](world);
            _commands.Clear();
        }
        catch
        {
            _commands.RemoveRange(0, Math.Min(i + 1, _commands.Count));
            throw;
        }
    }
}
