using System.Numerics;
using System.Text;
using Rose.Net;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Server;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>What the server keeps for a player between visits.</summary>
[Data.DataAsset]
internal sealed partial class PlayerSave : Data.DataAsset
{
    /// <summary>Their <see cref="Rose.Scenes.Player.Progress"/>, as it is in a saved game.</summary>
    public string Progress = "";
}

/// <summary>A scene that runs on a server: its scripts decide what happens, and after every tick its Online objects are copied to entities, which the players get.</summary>
internal sealed class SceneZone(OnlineGame game, Data.DataStore data) : IZoneRules<SceneInput>, IRemembersPlayers<PlayerSave>, ILimitsSight, ISceneWire
{
    private readonly Dictionary<SceneObject, Thing> _things = new();
    private readonly Dictionary<uint, (Rose.Scenes.Player Player, Entity Entity)> _players = new();
    /// <summary>Came since the last tick. What they have is there only after they are.</summary>
    private readonly List<Rose.Scenes.Player> _coming = new();
    private readonly HashSet<SceneObject> _told = new();
    /// <summary>What the players' computers have too: they are told by number what hangs on what.</summary>
    private readonly HashSet<SceneObject> _known = new();
    /// <summary>Where things are that not everybody needs to know of.</summary>
    private readonly Dictionary<Entity, Vector3> _places = new();
    private IZoneNet _net = null!;
    private ScenePlayer _play = null!;
    private Scene? _scene;
    private Entity _where;
    private int _visit;

    public World World { get; } = new();
    internal Scene Scene => _play.Scene;

    public SightOptions? Sight => game.Sight;
    public bool TryGetPlace(Entity entity, out Vector3 place) => _places.TryGetValue(entity, out place);
    public Entity EyesOf(Entity player)
    {
        foreach (var (who, e) in _players.Values)
            if (e == player) return who.Object is { } o && _things.TryGetValue(o, out var thing) ? thing.Entity : default;
        return default;
    }

    public void Attach(IZoneNet net)
    {
        _net = net;
        net.Rpcs.On<Asked>((RpcSender from, in Asked asked) => OnAsked(from.ClientId, asked.Letter));
    }

    public void Init()
    {
        var host = game.HostWithoutWindow(data);
        var scene = game.Open(host, game.FirstScene);
        (scene.Role, scene.Wire) = (SceneRole.Server, this);
        _play = new ScenePlayer(scene, name => game.Open(host, name));
        _where = World.Create();
        World.AssignNetId(_where);
        Look();
    }

    public void Shutdown() => _play?.Stop();

    public Entity SpawnPlayer(NetConnection connection)
    {
        var player = new Rose.Scenes.Player((int)connection.ClientId, connection.Name ?? $"Player {connection.ClientId}", new Input());
        var e = World.Create();
        World.AssignNetId(e);
        _players[connection.ClientId] = (player, e);
        World.Set(e, new PlayerState { Number = connection.ClientId });
        _coming.Add(player);
        return e;
    }

    public void LoadPlayer(NetConnection connection, Entity player, PlayerSave save)
    {
        if (save.Progress.Length == 0) return;
        using var doc = System.Text.Json.JsonDocument.Parse(save.Progress);
        _players[connection.ClientId].Player.Progress.Replace(Progress.Read(doc.RootElement));
    }

    public void SavePlayer(NetConnection connection, Entity player, PlayerSave save)
    {
        using var text = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(text)) _players[connection.ClientId].Player.Progress.Write(w);
        save.Progress = Encoding.UTF8.GetString(text.ToArray());
    }

    public void DespawnPlayer(NetConnection connection, Entity player)
    {
        if (_players.Remove(connection.ClientId, out var who) && !_coming.Remove(who.Player)) _play.Quit(who.Player);
        World.Destroy(player);
    }

    public void ApplyInput(NetConnection connection, Entity player, in SceneInput input, in Time time)
    {
        if (!_players.TryGetValue(connection.ClientId, out var who)) return;
        input.Give(who.Player, game.Controls);
        who.Player.HasInput = true;
    }

    public void Tick(in Time time)
    {
        foreach (var player in _coming) _play.Join(player);
        _coming.Clear();
        _play.Update(OnlineGame.StepSeconds * OnlineGame.StepsPerTick);
        for (var i = 0; i < OnlineGame.StepsPerTick; i++) _play.FixedUpdate(OnlineGame.StepSeconds);
        foreach (var (player, _) in _players.Values) player.HasInput = false;
        Look();
        Tell();
    }

    /// <summary>Notice that the game went to another scene.</summary>
    private void Look()
    {
        if (Scene == _scene) return;
        _scene = Scene;
        foreach (var thing in _things.Values) World.Destroy(thing.Entity);
        _things.Clear();
        _told.Clear();
        _known.Clear();
        _visit++;
        World.Set(_where, new SceneState { Visit = _visit });
        Pieces.Set<Pieces.All>(World, _where, Encoding.UTF8.GetBytes(Scene.Name));
        // What already came since is known by how it came.
        foreach (var o in Scene.Objects.ToArray())
        {
            _known.Add(o);
            if (o.Get<Online>() is not null) Add(o);
        }
    }

    public void Came(SceneObject o)
    {
        if (o.Scene != _scene) return; // of a scene that is only just beginning
        foreach (var d in o.Descendants.Prepend(o).ToArray())
        {
            _known.Add(d);
            if (d.Get<Online>() is not null) Add(d);
        }
    }

    private void Add(SceneObject o)
    {
        var e = World.Create();
        World.AssignNetId(e);
        _things[o] = new Thing(o) { Entity = e };
        var made = o.Origin;
        World.Set(e, new ThingState { Id = o.Id, Root = made?.Root ?? 0, Parts = made?.Parts ?? 0, Template = made?.Template ?? 0, Prefab = made?.Prefab is { } prefab ? StableHash.Fnv1a32(prefab) : 0 });
    }

    /// <summary>Copy the scene to the entities.</summary>
    private void Tell()
    {
        _places.Clear();
        foreach (var o in Scene.Objects)
            if (!_things.ContainsKey(o) && !o.Destroyed && o.Get<Online>() is not null && _told.Add(o))
                Log.Warn($"'{o.Name}' is Online but was put together by a script, so players do not see it: make it a prefab and spawn that");

        foreach (var (o, thing) in _things.ToArray())
        {
            if (o.Destroyed)
            {
                World.Destroy(thing.Entity);
                _things.Remove(o);
                _known.Remove(o);
                continue;
            }
            World.Set(thing.Entity, PlaceOf(o));
            if (Sight is not null && !o.Get<Online>()!.Everywhere && o.Get<ScreenItem>() is null) _places[thing.Entity] = Scene.Is3D ? o.WorldPosition : o.WorldPosition with { Z = 0 };
            thing.Shared = Put<Pieces.All>(thing, thing.WriteShared(), thing.Shared);
            if (o.Player is { } owner && thing.RunsAhead)
            {
                World.Set(thing.Entity, new NetOwner((uint)owner.Number));
                thing.Mine = Put<Pieces.Owner>(thing, thing.WriteMine(), thing.Mine);
            }
        }
        foreach (var (player, e) in _players.Values)
        {
            World.Set(e, new PlayerState { Number = (uint)player.Number, Object = player.Object?.Id ?? 0 });
            var name = Encoding.UTF8.GetBytes(player.Name);
            if (Pieces.Get<Pieces.All>(World, e) is not { } had || !had.AsSpan().SequenceEqual(name)) Pieces.Set<Pieces.All>(World, e, name);
        }
    }

    private byte[] Put<TFor>(Thing thing, byte[] bytes, byte[]? before) where TFor : struct, Pieces.IFor
    {
        if (before is not null && bytes.AsSpan().SequenceEqual(before)) return before;
        if (bytes.Length <= Pieces.Most) Pieces.Set<TFor>(World, thing.Entity, bytes);
        else if (_told.Add(thing.Object)) Log.Error($"'{thing.Object.Name}' shares {bytes.Length} bytes, more than the {Pieces.Most} that fit: players do not see its changes");
        return bytes;
    }

    private PlaceState PlaceOf(SceneObject o)
    {
        var flags = (o.Active ? PlaceFlags.Active : 0) | (o.InTheAir ? PlaceFlags.InTheAir : 0) | (o.Rising ? PlaceFlags.Rising : 0);
        var hangs = o.Parent is { } p && _known.Contains(p);
        var turn = hangs || o.Parent is null ? o.Rotation + o.Turned : Scene.Is3D ? SceneObject.Degrees(o.WorldOrientation) : new Vector3(0, 0, o.WorldTurn);
        return new PlaceState
        {
            Flags = flags,
            Owner = (uint)(o.Player?.Number ?? 0),
            Parent = hangs ? o.Parent!.Id : 0,
            Position = hangs || o.Parent is null ? o.Position + o.Moved : o.WorldPosition,
            // Something that turns all the time would leave what can be sent.
            TurnX = MathF.IEEERemainder(turn.X, 360), TurnY = MathF.IEEERemainder(turn.Y, 360), TurnZ = MathF.IEEERemainder(turn.Z, 360),
            Scale = hangs || o.Parent is null ? o.Scale * o.Grown : o.WorldScale,
        };
    }

    // ---- messages ----

    public void TellServer(Behaviour from, string message) { }

    public void TellEveryone(Behaviour from, string message)
    {
        if (Thing.HolderOf(from) is not { } o || !_things.TryGetValue(o, out var thing) || Array.IndexOf(thing.Parts, from) is not (>= 0 and var part))
            throw new InvalidOperationException($"{from.DataTypeName} can only tell everyone something from an object that is Online");
        var told = new Told { Letter = new Letter(o.Id, part, message) };
        var id = World.GetNetId(thing.Entity);
        // Who just came knows of nothing yet, but soon will.
        foreach (var c in _net.Connections)
            if (Sight is null || !_places.ContainsKey(thing.Entity) || c.Replicator.Sees(id)) _net.Send(c, told);
    }

    private void OnAsked(uint client, in Letter letter)
    {
        if (!_players.TryGetValue(client, out var who)) return;
        // It may just have gone, or never have been there.
        if (Scene.ById(letter.Object) is not { Destroyed: false } o || !_things.TryGetValue(o, out var thing) || letter.Part >= thing.Parts.Length) return;
        var text = letter.Text;
        _play.Tell(thing.Parts[letter.Part], b => b.OnAsked(who.Player, text));
    }
}
