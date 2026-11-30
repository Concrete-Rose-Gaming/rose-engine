using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>
/// A game's rules for one zone: the simulation, plus what happens when a player joins, leaves or
/// sends input. Runs only on the server (or the listen-mode host); clients never see it.
/// </summary>
public interface IZoneRules<TInput> : ISimulation where TInput : unmanaged, IRpcMessage<TInput>
{
    /// <summary>Called once, before <see cref="ISimulation.Init"/>: register RPC handlers on <paramref name="server"/>.</summary>
    void Attach(NetServer server);
    /// <summary>Create the player's entity. The zone gives it a NetId and a <see cref="NetOwner"/> afterwards if it has none.</summary>
    Entity SpawnPlayer(NetConnection connection);
    /// <summary>The player left (or was dropped). Usually destroys the entity; persistence (M4) saves it first.</summary>
    void DespawnPlayer(NetConnection connection, Entity player);
    /// <summary>Apply one input to the player. At most one per player per tick; never trust its contents.</summary>
    void ApplyInput(NetConnection connection, Entity player, in TInput input, in Time time);
}

/// <summary>Anything the server command line can run.</summary>
public interface IZoneHost : IDisposable
{
    NetServer Net { get; }
    World World { get; }
    HeadlessStats Run(HeadlessOptions options, Action<Time>? afterTick = null, CancellationToken cancel = default);
}

/// <summary>
/// One zone: the game's rules on a fixed tick, players joining through <see cref="NetServer"/>,
/// one input per player per tick, and a delta snapshot to everyone after each tick. A dedicated
/// server drives it with <see cref="Run"/> (the headless loop); a listen-mode client calls
/// <see cref="Start"/> once and <see cref="Tick"/> from its own fixed update.
/// </summary>
public sealed class ZoneServer<TInput> : IZoneHost where TInput : unmanaged, IRpcMessage<TInput>
{
    private sealed class Player(Entity entity, int maxBuffered)
    {
        public readonly Entity Entity = entity;
        public readonly InputQueue<TInput> Inputs = new(maxBuffered);
    }

    private readonly IZoneRules<TInput> _rules;
    private readonly Dictionary<uint, Player> _players = new();
    private bool _started;

    public ZoneServer(IZoneRules<TInput> rules, ReplicationSchema schema, RpcSchema rpcSchema, NetServerOptions options, int maxBufferedInputs = 4)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
        MaxBufferedInputs = maxBufferedInputs;
        Net = new NetServer(schema, rpcSchema, options);
        Net.Connected += OnConnected;
        Net.Disconnected += OnDisconnected;
        Net.InputReceived = OnInput;
        rules.Attach(Net);
    }

    public NetServer Net { get; }
    public World World => _rules.World;
    public IZoneRules<TInput> Rules => _rules;
    public int MaxBufferedInputs { get; }
    public int PlayerCount => _players.Count;
    public long Ticks { get; private set; }

    /// <summary>The player entity for a connection, if it has joined.</summary>
    public bool TryGetPlayer(NetConnection connection, out Entity player)
    {
        var found = _players.TryGetValue(connection.ClientId, out var p);
        player = found ? p!.Entity : default;
        return found;
    }

    public InputQueue<TInput>? InputsOf(NetConnection connection) =>
        _players.TryGetValue(connection.ClientId, out var p) ? p.Inputs : null;

    public void Start()
    {
        if (_started) return;
        _started = true;
        _rules.Init();
        Net.Start();
    }

    /// <summary>One server tick: receive, apply inputs, simulate, send snapshots.</summary>
    public void Tick(in Time time)
    {
        if (!_started) throw new InvalidOperationException("Start the zone first");
        Net.Poll();
        foreach (var c in Net.Connections)
        {
            if (!_players.TryGetValue(c.ClientId, out var p)) continue;
            if (p.Inputs.TryDequeue(out var input) && World.IsAlive(p.Entity))
                _rules.ApplyInput(c, p.Entity, input, time);
            c.LastProcessedInput = p.Inputs.LastProcessed;
        }
        _rules.Tick(time);
        Net.SendSnapshots(World, (uint)time.Tick);
        Ticks++;
    }

    public void Shutdown()
    {
        if (!_started) return;
        _started = false;
        Net.Stop();
        _rules.Shutdown();
    }

    /// <summary>Run as a dedicated server until cancelled (or <see cref="HeadlessOptions.MaxTicks"/>).</summary>
    public HeadlessStats Run(HeadlessOptions options, Action<Time>? afterTick = null, CancellationToken cancel = default) =>
        HeadlessLoop.Run(new Driver(this), options, afterTick, cancel);

    public void Dispose()
    {
        Shutdown();
        Net.Dispose();
    }

    private void OnConnected(NetConnection c)
    {
        var entity = _rules.SpawnPlayer(c);
        if (!World.IsAlive(entity)) throw new InvalidOperationException("SpawnPlayer returned a dead entity");
        if (!World.GetNetId(entity).IsValid) World.AssignNetId(entity);
        if (!World.Has<NetOwner>(entity)) World.Set(entity, new NetOwner(c.ClientId));
        _players[c.ClientId] = new Player(entity, MaxBufferedInputs);
        c.Tag = entity;
    }

    private void OnDisconnected(NetConnection c, string reason)
    {
        if (!_players.Remove(c.ClientId, out var p)) return;
        _rules.DespawnPlayer(c, p.Entity);
    }

    private void OnInput(NetConnection c, ref Rose.Serialization.BitReader reader)
    {
        if (!_players.TryGetValue(c.ClientId, out var p)) throw new InvalidDataException("input before joining");
        p.Inputs.Receive(ref reader);
    }

    /// <summary>Lets the headless loop drive the zone like any simulation.</summary>
    private sealed class Driver(ZoneServer<TInput> zone) : ISimulation
    {
        public World World => zone.World;
        public void Init() => zone.Start();
        public void Tick(in Time time) => zone.Tick(time);
        public void Shutdown() => zone.Shutdown();
    }
}
