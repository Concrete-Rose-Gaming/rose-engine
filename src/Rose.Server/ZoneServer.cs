using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>
/// A game's rules for one zone: the simulation, plus what happens when a player joins, leaves or
/// sends input. Runs only on the server (or the listen-mode host); clients never see it.
/// </summary>
public interface IZoneRules<TInput> : ISimulation where TInput : unmanaged, IRpcMessage<TInput>
{
    /// <summary>Called once, before <see cref="ISimulation.Init"/>: register RPC handlers on <paramref name="net"/> and keep it for sending.</summary>
    void Attach(IZoneNet net);
    /// <summary>Create the player's entity. The zone gives it a NetId and a <see cref="NetOwner"/> afterwards if it has none.</summary>
    Entity SpawnPlayer(NetConnection connection);
    /// <summary>The player left (or was dropped). Usually destroys the entity.</summary>
    void DespawnPlayer(NetConnection connection, Entity player);
    /// <summary>Apply one input to the player. At most one per player per tick; never trust its contents.</summary>
    void ApplyInput(NetConnection connection, Entity player, in TInput input, in Time time);
}

/// <summary>Anything the server command line can run.</summary>
public interface IZoneHost : IDisposable
{
    NetServer Net { get; }
    /// <summary>Who and what is on the server right now, for its log.</summary>
    string Status { get; }
    /// <summary>Keep what players have there (see <see cref="IRemembersPlayers{TSave}"/>). Before the server starts; not disposed with it.</summary>
    void RememberPlayers(IPlayerStore store);
    /// <summary>An account was deleted: drop the player if they are here, and what was saved for them. From any thread.</summary>
    void Forget(ulong account);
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
    private readonly IZoneRules<TInput> _rules;
    private readonly Arrivals _arrivals;
    private Zone<TInput> _zone;
    private bool _started;

    public ZoneServer(IZoneRules<TInput> rules, ReplicationSchema schema, RpcSchema rpcSchema, NetServerOptions options, int maxBufferedInputs = 4)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
        _zone = new Zone<TInput>(rules, maxBufferedInputs);
        MaxBufferedInputs = maxBufferedInputs;
        Net = new NetServer(schema, rpcSchema, options);
        _arrivals = new Arrivals(Net, (c, saved) =>
        {
            if (!_zone.TryRead(c, saved, out var save)) return false;
            _zone.Join(c, save);
            return true;
        });
        Net.Connected += _arrivals.Add;
        Net.Disconnected += (c, _) => _zone.Leave(c);
        Net.InputReceived = OnInput;
        rules.Attach(Net);
    }

    public NetServer Net { get; }
    public World World => _zone.World;
    public IZoneRules<TInput> Rules => _zone.Rules;
    public int MaxBufferedInputs { get; }
    public int PlayerCount => _zone.PlayerCount;
    public string Status => $"{Net.Connections.Count} player(s), {World.NetEntityCount} entities";
    public long Ticks { get; private set; }

    public void RememberPlayers(IPlayerStore store)
    {
        if (_started) throw new InvalidOperationException("Before the zone starts");
        _arrivals.RememberPlayers(store);
        _zone = new Zone<TInput>(_rules, MaxBufferedInputs, _arrivals.Keeper);
    }

    public void Forget(ulong account) => _arrivals.Forget(account);

    /// <summary>The player entity for a connection, if it has joined.</summary>
    public bool TryGetPlayer(NetConnection connection, out Entity player) => _zone.TryGetPlayer(connection, out player);

    public InputQueue<TInput>? InputsOf(NetConnection connection) => _zone.InputsOf(connection);

    public void Start()
    {
        if (_started) return;
        _started = true;
        _zone.Init();
        Net.Start();
    }

    /// <summary>One server tick: receive, apply inputs, simulate, send snapshots.</summary>
    public void Tick(in Time time)
    {
        if (!_started) throw new InvalidOperationException("Start the zone first");
        Net.Poll();
        _arrivals.Poll();
        _zone.Tick(Net.Connections, time);
        Net.SendSnapshots(World, (uint)time.Tick);
        Ticks++;
    }

    public void Shutdown()
    {
        if (!_started) return;
        _started = false;
        _zone.SaveAll(Net.Connections);
        Net.Stop();
        _arrivals.Finish();
        _zone.Rules.Shutdown();
    }

    /// <summary>Run as a dedicated server until cancelled (or <see cref="HeadlessOptions.MaxTicks"/>).</summary>
    public HeadlessStats Run(HeadlessOptions options, Action<Time>? afterTick = null, CancellationToken cancel = default) =>
        HeadlessLoop.Run(new Driver(this), options, afterTick, cancel);

    public void Dispose()
    {
        Shutdown();
        _arrivals.Finish();
        Net.Dispose();
    }

    private void OnInput(NetConnection c, ref Rose.Serialization.BitReader reader)
    {
        // A player who is still being looked up may well press a key already.
        if (!_zone.Receive(c, ref reader) && !_arrivals.IsWaiting(c)) throw new InvalidDataException("input before joining");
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
