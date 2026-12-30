using System.Numerics;
using Rose;
using Rose.Net;
using Rose.Server;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>
/// The Sandbox as a zone: the M2 scene (the bobbing hero and the ring) plus one creature per
/// connected player, moved by that player's input, a few creatures that find their own way around the map,
/// and a wave anyone can see.
/// </summary>
public sealed class SandboxZone(int orbiters = 48, int wanderers = 4) : IZoneRules<PlayerInput>, IRemembersPlayers<SandboxSave>, ILimitsSight
{
    /// <summary>Tokens and clients for any other game or wire version are refused.</summary>
    public const ulong ProtocolId = 0x524F5345_53424F58; // "ROSESBOX"
    public const int WaveCooldownTicks = 20;

    private readonly SandboxSimulation _scene = new(orbiters);
    private IZoneNet _server = null!;
    private uint _tick;
    // By account, not entity, so leaving and rejoining does not reset it.
    private readonly Dictionary<ulong, uint> _waveReady = new();

    public World World => _scene.World;
    public Wanderers Wanderers { get; private set; } = null!;

    public static RpcSchema CreateRpcSchema() => LobbyMessages.Register(RpcMessages.Register(new RpcSchema()));

    public static ZoneServer<PlayerInput> Create(NetServerOptions options, int orbiters = 48) =>
        new(new SandboxZone(orbiters), SandboxSimulation.CreateSchema(), CreateRpcSchema(), options);

    /// <summary>Private rooms with codes: each started room is a zone of its own.</summary>
    public static LobbyServer<PlayerInput> CreateLobby(NetServerOptions options, LobbyOptions lobby, int orbiters = 48) =>
        new(() => new SandboxZone(orbiters), SandboxSimulation.CreateSchema(), CreateRpcSchema(), options, lobby);

    /// <summary>Bots that walk in circles and wave now and then.</summary>
    public static BotReport RunBots(BotOptions options, CancellationToken cancel) =>
        Bots.Run<PlayerInput>(options, SandboxSimulation.CreateSchema, CreateRpcSchema, (net, bot, tick) =>
        {
            if ((tick + bot) % 40 == 0) net.Send(new Wave());
            var phase = tick * 0.08f + bot;
            return PlayerInput.From(new Vector2(MathF.Cos(phase), MathF.Sin(phase)));
        }, cancel);

    public void Attach(IZoneNet server)
    {
        _server = server;
        server.Rpcs.On<Wave>(OnWave);
    }

    public void Init()
    {
        _scene.Init();
        Wanderers = new Wanderers(World, SandboxMap.Map, wanderers);
    }

    public void Tick(in Time time)
    {
        _tick = (uint)time.Tick;
        _scene.Tick(time);
        Wanderers.Tick(_tick);
    }

    public void Shutdown() => _scene.Shutdown();

    public static Vector2 SpawnPoint(uint clientId) => new(-300f + (clientId - 1) % 7 * 100f, -250f);

    public Entity SpawnPlayer(NetConnection connection)
    {
        var e = World.Create();
        World.AssignNetId(e);
        var palette = (byte)((connection.ClientId - 1) % Palettes.Length);
        World.Set(e, new Player { Palette = palette });
        World.Set(e, new Transform2D { Position = SpawnPoint(connection.ClientId), Depth = -20 });
        World.Set(e, new Sprite { Kind = SpriteKind.Rosebud, Size = 88, Layer = 2, Tint = Palettes[palette] });
        World.Set(e, new WaveCooldown { ReadyAtTick = _waveReady.GetValueOrDefault(connection.AccountId) });
        Log.Info($"Player {connection.ClientId} joined");
        return e;
    }

    public void DespawnPlayer(NetConnection connection, Entity player)
    {
        World.Destroy(player);
        Log.Info($"Player {connection.ClientId} left");
    }

    public void LoadPlayer(NetConnection connection, Entity player, SandboxSave save)
    {
        if (save.Visits++ == 0) return;
        ref var t = ref World.Get<Transform2D>(player);
        // The map may have changed since: only a place that is still one to stand on.
        var place = new Rose.Maps.MapPosition(save.Position, save.Floor);
        if (SandboxMap.Map.Fits(place, PlayerMovement.BodyRadius)) t.Place = place;
        Log.Info($"Player {connection.ClientId} is back, visit {save.Visits}");
    }

    public void SavePlayer(NetConnection connection, Entity player, SandboxSave save)
    {
        if (!World.TryGet(player, out Transform2D t)) return;
        save.Position = t.Place.Position;
        save.Floor = t.Place.Floor;
    }

    /// <summary>The window shows 640 to each side of the player.</summary>
    public SightOptions Sight { get; init; } = new() { Near = 800, Far = 1600 };

    public bool TryGetPlace(Entity entity, out Vector3 place)
    {
        var found = World.TryGet(entity, out Transform2D t);
        place = new Vector3(t.Position, 0);
        return found;
    }

    public void ApplyInput(NetConnection connection, Entity player, in PlayerInput input, in Time time)
    {
        // Other code (or the inspector) may have taken the transform away: then there is nothing to move.
        if (!World.Has<Transform2D>(player)) return;
        ref var t = ref World.Get<Transform2D>(player);
        t.Place = PlayerMovement.Apply(SandboxMap.Map, t.Place, input);
    }

    private void OnWave(RpcSender sender, in Wave _)
    {
        foreach (var c in _server.Connections)
        {
            if (c.ClientId != sender.ClientId || c.Tag is not Entity player || !World.IsAlive(player)) continue;
            var ready = Math.Max(_waveReady.GetValueOrDefault(c.AccountId), World.TryGet(player, out WaveCooldown cooldown) ? cooldown.ReadyAtTick : 0);
            if (_tick < ready) return;
            _waveReady[c.AccountId] = _tick + WaveCooldownTicks;
            World.Set(player, new WaveCooldown { ReadyAtTick = _tick + WaveCooldownTicks });
            var who = World.GetNetId(player);
            foreach (var other in _server.Connections)
                if (other.Replicator.Sees(who)) _server.Send(other, new Waved { Who = who });
            return;
        }
    }

    public static readonly uint[] Palettes =
    [
        SandboxSimulation.Rgba(1.00f, 0.85f, 0.55f, 1f),
        SandboxSimulation.Rgba(0.60f, 0.85f, 1.00f, 1f),
        SandboxSimulation.Rgba(0.70f, 1.00f, 0.65f, 1f),
        SandboxSimulation.Rgba(1.00f, 0.65f, 0.95f, 1f),
        SandboxSimulation.Rgba(0.85f, 0.75f, 1.00f, 1f),
        SandboxSimulation.Rgba(1.00f, 1.00f, 0.60f, 1f),
    ];
}
