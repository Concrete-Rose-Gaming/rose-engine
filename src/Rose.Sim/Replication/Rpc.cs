using Rose.Serialization;

namespace Rose.Sim;

/// <summary>How an RPC travels.</summary>
public enum RpcDelivery : byte
{
    /// <summary>Arrives once, in order with the other reliable RPCs. The default.</summary>
    Reliable = 0,
    /// <summary>May be lost; never retried. For things that are stale by the time a resend would land.</summary>
    Unreliable = 1,
}

/// <summary>Which way an RPC goes.</summary>
public enum RpcDirection : byte
{
    /// <summary>Client to server: a request the server checks before acting on it.</summary>
    ToServer = 0,
    /// <summary>Server to client: an event the client shows.</summary>
    ToClient = 1,
}

/// <summary>
/// Marks a struct as a message a client sends to the server. The struct must be <c>partial</c>; the
/// Rose source generator writes its serializer. Fields follow the <see cref="ReplicatedAttribute"/>
/// rules (bool, integers, enums, float, double, Vector2, Vector3, NetId; <see cref="QuantizeAttribute"/>).
/// The server treats every field as untrusted.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class ServerRpcAttribute : Attribute
{
    public RpcDelivery Delivery { get; set; } = RpcDelivery.Reliable;
    /// <summary>Wire id. 0 (default) derives a stable id from the type's full name.</summary>
    public ushort Id { get; set; }
}

/// <summary>Marks a struct as a message the server sends to clients. See <see cref="ServerRpcAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class ClientRpcAttribute : Attribute
{
    public RpcDelivery Delivery { get; set; } = RpcDelivery.Reliable;
    /// <summary>Wire id. 0 (default) derives a stable id from the type's full name.</summary>
    public ushort Id { get; set; }
}

/// <summary>Implemented by the source generator for every <see cref="ServerRpcAttribute"/> and <see cref="ClientRpcAttribute"/> struct.</summary>
public interface IRpcMessage<T> where T : unmanaged, IRpcMessage<T>
{
    static abstract ushort RpcId { get; }
    static abstract string RpcName { get; }
    static abstract uint RpcLayoutHash { get; }
    static abstract RpcDirection RpcDirection { get; }
    static abstract RpcDelivery RpcDelivery { get; }
    static abstract void RpcWrite(BitWriter writer, in T value);
    /// <summary>Throws <see cref="InvalidDataException"/> on a malformed payload.</summary>
    static abstract void RpcRead(ref BitReader reader, out T value);
}

/// <summary>
/// The RPC messages both ends agree on. Register the same set on client and server (the generator
/// emits <c>RpcMessages.Register</c> per assembly) and compare <see cref="Fingerprint"/> in the handshake.
/// </summary>
public sealed class RpcSchema
{
    private readonly Dictionary<ushort, (string Name, uint Layout, RpcDirection Direction, RpcDelivery Delivery)> _types = new();
    private uint? _fingerprint;

    public RpcSchema Register<T>() where T : unmanaged, IRpcMessage<T>
    {
        if (_fingerprint is not null) throw new InvalidOperationException("The RPC schema is frozen: register every message before reading the fingerprint");
        var id = T.RpcId;
        if (id == 0) throw new InvalidOperationException($"{T.RpcName} has RPC id 0");
        if (_types.TryGetValue(id, out var existing))
        {
            if (existing.Name == T.RpcName) return this;
            throw new InvalidOperationException($"RPC id collision: {existing.Name} and {T.RpcName} both use {id}. Give one an explicit Id");
        }
        _types[id] = (T.RpcName, T.RpcLayoutHash, T.RpcDirection, T.RpcDelivery);
        return this;
    }

    public int Count => _types.Count;

    public bool Contains<T>() where T : unmanaged, IRpcMessage<T> =>
        _types.TryGetValue(T.RpcId, out var t) && t.Name == T.RpcName;

    /// <summary>The name of a message by its wire id.</summary>
    public string NameOf(ushort id) => _types.TryGetValue(id, out var t) ? t.Name : $"RPC {id}";

    /// <summary>Hash of every message's id, name, layout, direction and delivery. Freezes the schema.</summary>
    public uint Fingerprint
    {
        get
        {
            if (_fingerprint is { } f) return f;
            var hash = 2166136261u;
            foreach (var (id, t) in _types.OrderBy(p => p.Key))
            {
                hash = StableHash.Combine(hash, id);
                hash = StableHash.Fnv1a32(t.Name, hash);
                hash = StableHash.Combine(hash, t.Layout);
                hash = StableHash.Combine(hash, (uint)t.Direction << 8 | (uint)t.Delivery);
            }
            _fingerprint = hash;
            return hash;
        }
    }
}

/// <summary>Who sent an RPC: a client's connection id on the server, 0 (the server) on a client.</summary>
public readonly record struct RpcSender(uint ClientId)
{
    public static RpcSender Server => default;
    public bool IsServer => ClientId == 0;
}

public delegate void RpcHandler<T>(RpcSender sender, in T message) where T : unmanaged, IRpcMessage<T>;

/// <summary>
/// Decodes RPCs by wire id and calls the handler registered for that type. A server's table only
/// accepts <see cref="RpcDirection.ToServer"/> messages and a client's only <see cref="RpcDirection.ToClient"/>,
/// so a client can never trigger a server-to-client message on the server.
/// </summary>
public sealed class RpcHandlers(RpcDirection accepts)
{
    private abstract class Entry
    {
        public abstract string Name { get; }
        public abstract void Invoke(RpcSender sender, ref BitReader reader);
    }

    private sealed class Entry<T>(RpcHandler<T> handler) : Entry where T : unmanaged, IRpcMessage<T>
    {
        public override string Name => T.RpcName;
        public override void Invoke(RpcSender sender, ref BitReader reader)
        {
            T.RpcRead(ref reader, out var message);
            handler(sender, message);
        }
    }

    private readonly Dictionary<ushort, Entry> _entries = new();

    public RpcDirection Accepts { get; } = accepts;

    /// <summary>Handle every <typeparamref name="T"/> that arrives. One handler per type.</summary>
    public RpcHandlers On<T>(RpcHandler<T> handler) where T : unmanaged, IRpcMessage<T>
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (T.RpcDirection != Accepts)
            throw new InvalidOperationException($"{T.RpcName} is a {T.RpcDirection} message; this table handles {Accepts} messages");
        if (_entries.TryGetValue(T.RpcId, out var existing) && existing.Name != T.RpcName)
            throw new InvalidOperationException($"RPC id collision: {existing.Name} and {T.RpcName} both use {T.RpcId}");
        _entries[T.RpcId] = new Entry<T>(handler);
        return this;
    }

    public bool Handles(ushort id) => _entries.ContainsKey(id);

    /// <summary>
    /// Decode one message and call its handler. Returns false for an id nobody handles (the caller
    /// decides whether that is an error). Throws <see cref="InvalidDataException"/> on a malformed body.
    /// </summary>
    public bool Dispatch(RpcSender sender, ushort id, ref BitReader reader)
    {
        if (!_entries.TryGetValue(id, out var entry)) return false;
        entry.Invoke(sender, ref reader);
        return true;
    }

    /// <summary>Write the header (id) and body of one message. The transport frames it.</summary>
    public static void Write<T>(BitWriter writer, in T message) where T : unmanaged, IRpcMessage<T>
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteVarUInt(T.RpcId);
        T.RpcWrite(writer, message);
    }

    /// <summary>Read the header written by <see cref="Write{T}"/>.</summary>
    public static ushort ReadId(ref BitReader reader)
    {
        var id = reader.ReadVarUInt();
        return id is 0 or > ushort.MaxValue ? throw new InvalidDataException("Bad RPC id") : (ushort)id;
    }
}
