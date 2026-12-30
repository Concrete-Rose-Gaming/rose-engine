using Rose.Net;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Server;

public sealed record LobbyOptions
{
    /// <summary>Most rooms open at once, waiting or playing.</summary>
    public int MaxRooms { get; init; } = 20;
    /// <summary>Most players in one room.</summary>
    public int RoomSize { get; init; } = 8;
    /// <summary>Wrong codes an account may try per minute, so nobody can guess their way into a room.</summary>
    public int WrongCodesPerMinute { get; init; } = 10;
}

/// <summary>
/// Private rooms on one server. A player creates a room and gets a <see cref="RoomCode"/>; friends join
/// with it; the leader (whoever has been there longest) starts the game. Each started room runs its own copy
/// of the game's rules in its own world, so rooms never see each other. Friends can join a game already
/// running, or come back to it with the same code. A room closes when its last player leaves.
/// The game's RPC schema must include <see cref="LobbyMessages"/>.
/// </summary>
public sealed class LobbyServer<TInput> : IZoneHost where TInput : unmanaged, IRpcMessage<TInput>
{
    private sealed class Room(LobbyServer<TInput> lobby, RoomCode code) : IZoneNet
    {
        public readonly RoomCode Code = code;
        /// <summary>In the order they joined: the first is the leader.</summary>
        public readonly List<NetConnection> Members = new();
        public Zone<TInput>? Zone;

        public RpcHandlers Rpcs { get; } = new(RpcDirection.ToServer);
        public IReadOnlyList<NetConnection> Connections => Members;
        public void Send<T>(NetConnection connection, in T message) where T : unmanaged, IRpcMessage<T> => lobby.Net.Send(connection, message);
        public void Broadcast<T>(in T message, NetConnection? except = null) where T : unmanaged, IRpcMessage<T>
        {
            foreach (var c in Members)
                if (!ReferenceEquals(c, except)) lobby.Net.Send(c, message);
        }
        public void Kick(NetConnection connection, NetRefusal reason, string message) => lobby.Net.Kick(connection, reason, message);
    }

    private sealed class Client
    {
        public Room? Room;
        public PlayerName Name;
        /// <summary>What was saved for them when they came, or when they last left a room.</summary>
        public string? Saved;
        /// <summary>Has been sent a room's world, so after leaving it must be sent an empty one.</summary>
        public bool HasWorld;
    }

    private readonly Func<IZoneRules<TInput>> _createRules;
    private readonly LobbyOptions _options;
    private readonly int _maxBufferedInputs;
    private readonly Dictionary<RoomCode, Room> _rooms = new();
    private readonly Dictionary<uint, Client> _clients = new();
    // By account, so reconnecting does not buy more guesses.
    private readonly Dictionary<ulong, (long Since, int Count)> _wrongCodes = new();
    private readonly World _empty = new();
    private readonly Arrivals _arrivals;
    private readonly List<NetServer.View> _views = new();
    private bool _started;

    public LobbyServer(Func<IZoneRules<TInput>> createRules, ReplicationSchema schema, RpcSchema rpcSchema, NetServerOptions options, LobbyOptions? lobby = null, int maxBufferedInputs = 4)
    {
        ArgumentNullException.ThrowIfNull(createRules);
        ArgumentNullException.ThrowIfNull(rpcSchema);
        _options = lobby ?? new LobbyOptions();
        if (_options.MaxRooms is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(lobby), "MaxRooms must be 1 to 1000");
        if (_options.RoomSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(lobby), "RoomSize must be 1 to 100");
        if (!rpcSchema.Contains<CreateRoom>()) throw new ArgumentException("The RPC schema has no lobby messages: call LobbyMessages.Register on it", nameof(rpcSchema));
        _createRules = createRules;
        _maxBufferedInputs = maxBufferedInputs;
        Net = new NetServer(schema, rpcSchema, options);
        _arrivals = new Arrivals(Net, OnArrived);
        Net.Connected += _arrivals.Add;
        Net.Disconnected += OnDisconnected;
        Net.InputReceived = OnInput;
        Net.ZoneRpcs = c => _clients.TryGetValue(c.ClientId, out var client) && client.Room is { Zone: not null } room ? room.Rpcs : null;
        Net.Rpcs.On<CreateRoom>(OnCreate).On<JoinRoom>(OnJoin).On<LeaveRoom>(OnLeave).On<StartRoom>(OnStart);
    }

    public NetServer Net { get; }
    public TickTimes TickTimes { get; } = new();
    public int RoomCount => _rooms.Count;
    public string Status
    {
        get
        {
            var n = Numbers;
            return $"{Net.Connections.Count} player(s), {n.Rooms} room(s), {n.RoomsPlaying} playing, {n.Things} entities";
        }
    }
    public HostNumbers Numbers
    {
        get
        {
            int playing = 0, entities = 0;
            foreach (var room in _rooms.Values)
            {
                if (room.Zone is null) continue;
                playing++;
                entities += room.Zone.World.NetEntityCount;
            }
            return new HostNumbers(entities, _rooms.Count, playing, _arrivals.Keeper?.Waiting ?? 0, _arrivals.Keeper?.IsFailing ?? false);
        }
    }
    public string? RoomOf(NetConnection connection) => _clients.TryGetValue(connection.ClientId, out var client) ? client.Room?.Code.ToString() : null;

    /// <summary>The rules running in a room, or null if there is no such room or it has not started.</summary>
    public IZoneRules<TInput>? RulesOf(RoomCode code) => _rooms.TryGetValue(code, out var room) ? room.Zone?.Rules : null;

    public void RememberPlayers(IPlayerStore store)
    {
        if (_started) throw new InvalidOperationException("Before the lobby starts");
        _arrivals.RememberPlayers(store);
    }

    public void Forget(ulong account) => _arrivals.Forget(account);

    public void Start()
    {
        if (_started) return;
        _started = true;
        Net.Start();
        Log.Info($"Lobby open: up to {_options.MaxRooms} rooms of {_options.RoomSize}");
    }

    /// <summary>One server tick: receive, then step every started room and send its players their snapshots.</summary>
    public void Tick(in Time time)
    {
        if (!_started) throw new InvalidOperationException("Start the lobby first");
        TickTimes.Begin();
        Net.Poll();
        _arrivals.Poll();
        foreach (var room in _rooms.Values)
        {
            room.Zone?.Tick(room.Members, time);
            room.Zone?.Interest?.Update(room.Zone.World);
        }
        _views.Clear();
        foreach (var c in Net.Connections)
        {
            if (!_clients.TryGetValue(c.ClientId, out var client)) continue;
            // Every room counts ticks on the server's clock, so a client that changes rooms never sees time go back.
            if (client.Room?.Zone is { } zone)
            {
                client.HasWorld = true;
                _views.Add(zone.ViewOf(c));
            }
            else if (client.HasWorld)
            {
                // Out of the game: keep saying "nothing here" so the old room's creatures go, whatever gets lost.
                _views.Add(new NetServer.View(c, _empty));
            }
        }
        Net.SendSnapshots(_views, (uint)time.Tick);
        TickTimes.End();
    }

    public void Shutdown()
    {
        if (!_started) return;
        _started = false;
        foreach (var room in _rooms.Values) room.Zone?.SaveAll(room.Members);
        Net.Stop();
        _arrivals.Finish();
        foreach (var room in _rooms.Values) room.Zone?.Rules.Shutdown();
        _rooms.Clear();
        _clients.Clear();
    }

    public HeadlessStats Run(HeadlessOptions options, Action<Time>? afterTick = null, CancellationToken cancel = default) =>
        HeadlessLoop.Run(new Driver(this), options, afterTick, cancel);

    public void Dispose()
    {
        Shutdown();
        _arrivals.Finish();
        Net.Dispose();
    }

    // ---- everything below runs inside Net.Poll ----

    /// <summary>Connected, and looked up. Only now does the lobby answer them.</summary>
    private bool OnArrived(NetConnection c, string? saved)
    {
        _clients[c.ClientId] = new Client { Saved = saved };
        Net.Send(c, new LobbyOpened { RoomSize = (byte)_options.RoomSize });
        return true;
    }

    private void OnDisconnected(NetConnection c, string reason)
    {
        if (_clients.Remove(c.ClientId, out var client)) RemoveFromRoom(c, client);
    }

    private void OnInput(NetConnection c, ref BitReader reader)
    {
        // Inputs still in flight when a player leaves a room are normal, so ignore strays instead of kicking.
        if (_clients.TryGetValue(c.ClientId, out var client)) client.Room?.Zone?.Receive(c, ref reader);
    }

    private bool Find(RpcSender sender, out NetConnection connection, out Client client)
    {
        connection = null!;
        if (!_clients.TryGetValue(sender.ClientId, out client!)) return false;
        foreach (var c in Net.Connections)
        {
            if (c.ClientId != sender.ClientId) continue;
            connection = c;
            return true;
        }
        return false;
    }

    private void Refuse(NetConnection c, RoomRefusal reason) => Net.Send(c, new RoomRefused { Reason = reason });

    private void OnCreate(RpcSender sender, in CreateRoom m)
    {
        if (!Find(sender, out var c, out var client)) return;
        if (client.Room is not null) { Refuse(c, RoomRefusal.AlreadyInRoom); return; }
        if (_rooms.Count >= _options.MaxRooms) { Refuse(c, RoomRefusal.TooManyRooms); return; }
        RoomCode code;
        do code = RoomCode.Random(); while (_rooms.ContainsKey(code));
        var room = new Room(this, code);
        _rooms.Add(code, room);
        AddToRoom(c, client, room, PlayerName.FromWire(m.NameA, m.NameB));
    }

    private void OnJoin(RpcSender sender, in JoinRoom m)
    {
        if (!Find(sender, out var c, out var client)) return;
        if (client.Room is not null) { Refuse(c, RoomRefusal.AlreadyInRoom); return; }
        if (OutOfTries(c.AccountId)) { Refuse(c, RoomRefusal.TooManyTries); return; }
        if (!_rooms.TryGetValue(new RoomCode(m.Code), out var room))
        {
            CountWrongCode(c.AccountId);
            Refuse(c, RoomRefusal.NoSuchRoom);
            return;
        }
        if (room.Members.Count >= _options.RoomSize) { Refuse(c, RoomRefusal.RoomFull); return; }
        AddToRoom(c, client, room, PlayerName.FromWire(m.NameA, m.NameB));
    }

    private void OnLeave(RpcSender sender, in LeaveRoom _)
    {
        if (!Find(sender, out var c, out var client) || client.Room is null) return;
        RemoveFromRoom(c, client);
        Net.Send(c, new RoomLeft());
    }

    private void OnStart(RpcSender sender, in StartRoom _)
    {
        if (!Find(sender, out var c, out var client) || client.Room is not { Zone: null } room) return;
        if (!ReferenceEquals(room.Members[0], c)) { Refuse(c, RoomRefusal.NotLeader); return; }
        var rules = _createRules();
        rules.Attach(room);
        room.Zone = new Zone<TInput>(rules, _maxBufferedInputs, _arrivals.Keeper);
        room.Zone.Init();
        foreach (var member in room.Members.ToArray()) Enter(member, _clients[member.ClientId], room.Zone);
        Log.Info($"Room {room.Code} started with {room.Members.Count} player(s)");
        Announce(room);
    }

    private void AddToRoom(NetConnection c, Client client, Room room, PlayerName name)
    {
        client.Room = room;
        client.Name = name.IsEmpty ? PlayerName.From($"Player {c.ClientId}") : name;
        c.LastProcessedInput = 0;
        room.Members.Add(c);
        if (room.Zone is { } zone) Enter(c, client, zone);
        Log.Info($"{client.Name} ({c}) joined room {room.Code}, {room.Members.Count} of {_options.RoomSize}");
        Announce(room);
    }

    private void Enter(NetConnection c, Client client, Zone<TInput> zone)
    {
        if (zone.TryRead(c, client.Saved, out var save)) zone.Join(c, save);
        else _arrivals.Refuse(c);
    }

    private void RemoveFromRoom(NetConnection c, Client client)
    {
        if (client.Room is not { } room) return;
        client.Room = null;
        room.Members.Remove(c);
        client.Saved = room.Zone?.Leave(c) ?? client.Saved;
        Log.Info($"{client.Name} ({c}) left room {room.Code}");
        if (room.Members.Count > 0) { Announce(room); return; }
        _rooms.Remove(room.Code);
        room.Zone?.Rules.Shutdown();
        Log.Info($"Room {room.Code} closed");
    }

    private void Announce(Room room)
    {
        room.Broadcast(new RoomState
        {
            Code = room.Code.Value,
            Phase = room.Zone is null ? RoomPhase.Waiting : RoomPhase.Playing,
            Leader = room.Members[0].ClientId,
            Members = (byte)room.Members.Count,
        });
        foreach (var member in room.Members)
        {
            var name = _clients[member.ClientId].Name;
            room.Broadcast(new RoomMember { ClientId = member.ClientId, NameA = name.A, NameB = name.B });
        }
    }

    private bool OutOfTries(ulong account) =>
        _wrongCodes.TryGetValue(account, out var w) && Environment.TickCount64 - w.Since < 60_000 && w.Count >= _options.WrongCodesPerMinute;

    private void CountWrongCode(ulong account)
    {
        var now = Environment.TickCount64;
        foreach (var (id, w) in _wrongCodes)
            if (now - w.Since >= 60_000) _wrongCodes.Remove(id);
        _wrongCodes[account] = _wrongCodes.TryGetValue(account, out var mine) ? (mine.Since, mine.Count + 1) : (now, 1);
    }

    private sealed class Driver(LobbyServer<TInput> lobby) : ISimulation
    {
        public World World => lobby._empty;
        public void Init() => lobby.Start();
        public void Tick(in Time time) => lobby.Tick(time);
        public void Shutdown() => lobby.Shutdown();
    }
}
