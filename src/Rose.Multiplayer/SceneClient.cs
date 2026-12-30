using System.Numerics;
using System.Text;
using Rose.Net;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>
/// A scene as one player sees it: the server says where its Online objects are, and they are shown gliding from one of its
/// ticks to the next. What the player themselves moves does not wait for the server: it goes at once, and where the
/// server came to something else, it is put there and does again what it did since.
/// </summary>
internal sealed class SceneClient : ISceneWire, IDisposable
{
    private readonly OnlineGame _game;
    private readonly SceneHost _host;
    private readonly ScenePlayer _play;
    private readonly InterpolationClock _clock = new(delayTicks: 2.5);
    private readonly InputSender<SceneInput> _inputs = new();
    /// <summary>By the numbers of the objects, which are the same as on the server.</summary>
    private readonly Dictionary<int, Thing> _things = new();
    private readonly Dictionary<Entity, Thing> _byEntity = new();
    private readonly Dictionary<uint, Rose.Scenes.Player> _players = new();
    private readonly Dictionary<Thing, Ahead> _ahead = new();
    private readonly List<(Letter Letter, double Since)> _letters = new();
    private readonly HashSet<int> _unmakeable = new();
    private double _tickIn, _time;
    private int _visit;

    /// <summary>What runs ahead of the server.</summary>
    private sealed class Ahead
    {
        /// <summary>How it was after each input that the server has not answered yet.</summary>
        public readonly SortedDictionary<uint, byte[]> After = new();
        /// <summary>Where it was before the last tick, and after it: it is drawn on the way.</summary>
        public (Vector3 Position, Vector3 Rotation) Before, Now;
        /// <summary>How far from where it belongs it is drawn, after a correction: that goes away little by little.</summary>
        public Vector3 Off;
    }

    public SceneClient(OnlineGame game, SceneHost host, ScenePlayer play, NetClientOptions? options = null)
    {
        (_game, _host, _play) = (game, host, play);
        Net = new NetClient(game.Schema(), OnlineGame.Messages(), new World(), (options ?? new()) with { ProtocolId = game.ProtocolId });
        Net.SnapshotApplied += OnSnapshot;
        _lobby = new LobbyClient(Net);
        _lobby.Opened += Enter;
        // There is no waiting for others: the game begins with the first.
        _lobby.RoomChanged += room => { if (_lobby.IsLeader && room.Phase == RoomPhase.Waiting) _lobby.Start(); };
        _lobby.Refused += why => { if (_lobby.Room is null) Refusal = LobbyClient.Describe(why); };
        _lobby.Left += () => Refusal = "You are not in the room any more";
        Net.Rpcs.On<Told>((RpcSender _, in Told told) => _letters.Add((told.Letter, _time)));
    }

    public NetClient Net { get; }
    private readonly LobbyClient _lobby;
    /// <summary>What the player is called, and which room they want on a server that has some.</summary>
    public (string Name, RoomWish Wish, string Code) Wants { get; init; } = ("", RoomWish.Any, "");
    public string Room => _lobby.Room?.Code.ToString() ?? "";
    /// <summary>Why there is no room for the player, once that is so.</summary>
    public string? Refusal { get; private set; }

    private void Enter()
    {
        var name = PlayerName.From(Wants.Name);
        if (Wants.Wish == RoomWish.New) _lobby.Create(name);
        else if (Wants.Wish == RoomWish.Code && RoomCode.TryParse(Wants.Code, out var code)) _lobby.Join(code, name);
        else _lobby.JoinAny(name);
    }
    /// <summary>The server's scene is there.</summary>
    public bool IsIn => _visit != 0;
    /// <summary>How often the server came to something else than was shown ahead of it.</summary>
    public int Corrections { get; private set; }
    private World World => Net.World;
    private Scene Scene => _play.Scene;

    public void Dispose() => Net.Dispose();

    /// <summary>One step of 1/60 second: the engine's own fixed rate.</summary>
    public void FixedUpdate(float seconds)
    {
        PutBack();
        Net.Poll();
        _tickIn += seconds;
        if (_tickIn >= 1.0 / OnlineGame.TickRate - 1e-6)
        {
            _tickIn -= 1.0 / OnlineGame.TickRate;
            if (_tickIn > 0.25) _tickIn = 0; // after standing still for a while there is nothing to make up for
            if (IsIn && Net.State == NetClientState.Connected) Tick();
        }
        _play.StepHere(seconds);
    }

    /// <summary>One drawn frame.</summary>
    public void Update(float seconds)
    {
        _time += seconds;
        Place(_clock.Advance(seconds, OnlineGame.TickRate));
        foreach (var (thing, ahead) in _ahead)
        {
            ahead.Off *= MathF.Exp(-12 * seconds);
            var t = (float)Math.Clamp(_tickIn * OnlineGame.TickRate, 0, 1);
            thing.Object.Position = Between(ahead.Before.Position, ahead.Now.Position, t) + ahead.Off;
            thing.Object.Rotation = Turn(ahead.Before.Rotation, ahead.Now.Rotation, t);
        }
        Deliver();
        _play.UpdateHere(seconds);
        PutBack();
    }

    /// <summary>What runs ahead goes on from where it is, not from where it is drawn.</summary>
    private void PutBack()
    {
        foreach (var (thing, ahead) in _ahead) (thing.Object.Position, thing.Object.Rotation) = ahead.Now;
    }

    private void Tick()
    {
        var input = SceneInput.From(_host.Input, _game.Controls, Scene, listens: !Scene.StandsStill);
        var number = _inputs.Push(input);
        Step(input, number);
        Net.SendInputs(_inputs);
    }

    /// <summary>What the server will do with this input, done here now.</summary>
    private void Step(in SceneInput input, uint number)
    {
        if (Me is not { } me) return;
        input.Give(me, _game.Controls);
        foreach (var ahead in _ahead.Values) ahead.Before = ahead.Now;
        _play.StepMine(_ahead.Keys.SelectMany(t => t.Parts), OnlineGame.StepSeconds, OnlineGame.StepsPerTick);
        foreach (var (thing, ahead) in _ahead)
        {
            ahead.Now = (thing.Object.Position, thing.Object.Rotation);
            ahead.After[number] = thing.WriteMine();
        }
    }

    private Rose.Scenes.Player? Me => _players.GetValueOrDefault(Net.ClientId);

    // ---- what the server says ----

    private void OnSnapshot(uint tick, uint lastInput)
    {
        _clock.OnSnapshot(tick);
        _inputs.Acknowledge(lastInput);
        FollowScene();
        if (!IsIn) return;
        FollowPlayers();
        FollowThings();
        Correct(lastInput);
    }

    /// <summary>The server is in a scene: go there.</summary>
    private void FollowScene()
    {
        foreach (var e in World.NetEntities)
        {
            if (!World.TryGet(e, out SceneState state)) continue;
            if (state.Visit == _visit || Pieces.Get<Pieces.All>(World, e) is not { } name) return;
            var next = _game.Open(_host, Encoding.UTF8.GetString(name));
            (next.Role, next.Wire) = (SceneRole.Player, this);
            next.CountApart();
            _things.Clear();
            _byEntity.Clear();
            _ahead.Clear();
            _letters.Clear();
            _unmakeable.Clear();
            Wait(next.Objects);
            _play.Go(next, _visit != 0);
            _visit = state.Visit;
            return;
        }
    }

    /// <summary>New Online objects are not there until the server says so.</summary>
    private void Wait(IEnumerable<SceneObject> objects)
    {
        foreach (var o in objects.ToArray())
        {
            if (o.Get<Online>() is null) continue;
            _things[o.Id] = new Thing(o);
            o.Away = true;
        }
    }

    private void FollowPlayers()
    {
        var here = new HashSet<uint>();
        foreach (var e in World.NetEntities)
        {
            if (!World.TryGet(e, out PlayerState state)) continue;
            here.Add(state.Number);
            var name = Encoding.UTF8.GetString(Pieces.Get<Pieces.All>(World, e) ?? []);
            if (!_players.TryGetValue(state.Number, out var player))
            {
                _players[state.Number] = player = new((int)state.Number, name, new Input()) { IsMe = state.Number == Net.ClientId };
                _play.Join(player);
            }
            player.Name = name;
        }
        foreach (var gone in _players.Keys.Except(here).ToArray())
        {
            _players.Remove(gone, out var player);
            _play.Quit(player!);
        }
    }

    private void FollowThings()
    {
        foreach (var e in World.NetEntities)
        {
            if (!World.TryGet(e, out ThingState state)) continue;
            if (!_byEntity.TryGetValue(e, out var thing))
            {
                if (Find(state) is not { } found) continue;
                _byEntity[e] = thing = found;
                (thing.Entity, thing.Object.Away) = (e, false);
                thing.Shared = null;
            }
            if (Pieces.Get<Pieces.All>(World, e) is { } shared && (thing.Shared is null || !shared.AsSpan().SequenceEqual(thing.Shared)))
            {
                thing.ReadShared(shared, _host.Data);
                thing.Shared = shared;
            }
            thing.Mine = Pieces.Get<Pieces.Owner>(World, e);
        }
        foreach (var (e, thing) in _byEntity.ToArray())
        {
            if (World.IsAlive(e)) continue;
            _byEntity.Remove(e);
            _ahead.Remove(thing);
            // What the scene's file has may come back.
            if (thing.Object.Origin is null && !thing.Object.Destroyed) { thing.Object.Away = true; continue; }
            _things.Remove(thing.Object.Id);
            thing.Object.Destroy();
        }
        // Whose it is and what it hangs on, before anything moves.
        foreach (var (e, thing) in _byEntity)
        {
            if (!World.TryGet(e, out PlaceState place)) continue;
            thing.Object.Player = _players.GetValueOrDefault(place.Owner);
            if (thing.Object.Player is { IsMe: true } && thing.Mine is not null && thing.RunsAhead)
            {
                if (!_ahead.ContainsKey(thing)) _ahead[thing] = new Ahead();
                Hang(thing.Object, place);
            }
            else _ahead.Remove(thing);
        }
        foreach (var e in World.NetEntities)
            if (World.TryGet(e, out PlayerState state) && _players.TryGetValue(state.Number, out var player))
                player.Object = state.Object != 0 && _things.TryGetValue(state.Object, out var thing) && !thing.Object.Away ? thing.Object : null;
    }

    private Thing? Find(in ThingState state)
    {
        if (_things.TryGetValue(state.Id, out var thing)) return thing;
        if (state.Root == 0 || _unmakeable.Contains(state.Id)) return null;
        try
        {
            var prefab = state.Prefab == 0 ? null : _game.PrefabOf(state.Prefab) ?? throw new InvalidDataException("its prefab is not there");
            // What came along with something that is gone by now is made with it, and the rest stays away.
            var origin = new Scene.Origin(state.Root, state.Parts, prefab, state.Template);
            if (Scene.ById(state.Root) is not null) throw new InvalidDataException("it did not come along with the rest");
            var root = Scene.MakeAsThere(origin);
            foreach (var o in root.Descendants.Prepend(root).ToArray()) o.Origin = origin;
            Wait(root.Descendants.Prepend(root));
            if (_things.TryGetValue(state.Id, out thing)) return thing;
            throw new InvalidDataException("it is not among what was made");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _unmakeable.Add(state.Id);
            Log.Error($"Something of the server's cannot be shown: {ex.Message}");
            return null;
        }
    }

    private static void Hang(SceneObject o, in PlaceState place)
    {
        if (o.ParentId != place.Parent) o.SetParent(place.Parent == 0 ? null : o.Scene.ById(place.Parent), stay: false);
        o.Active = (place.Flags & PlaceFlags.Active) != 0;
    }

    /// <summary>Put everything that does not run ahead where it was a moment ago, between two of the server's ticks.</summary>
    private void Place(double tick)
    {
        if (!Net.Replicator.TryGetBracket(tick, out var from, out var to, out var t)) return;
        foreach (var (e, thing) in _byEntity)
        {
            if (_ahead.ContainsKey(thing) || !World.IsAlive(e)) continue;
            var id = World.GetNetId(e);
            // Newer than what is shown: it is there from its first tick on.
            if (!to.TryGet(id, out PlaceState b) && !World.TryGet(e, out b)) continue;
            var o = thing.Object;
            Hang(o, b);
            (o.InTheAir, o.Rising) = ((b.Flags & PlaceFlags.InTheAir) != 0, (b.Flags & PlaceFlags.Rising) != 0);
            var turn = new Vector3(b.TurnX, b.TurnY, b.TurnZ);
            // What went very far in one tick did not walk there.
            if (!from.TryGet(id, out PlaceState a) || a.Parent != b.Parent || Vector3.Distance(a.Position, b.Position) > (Scene.Is3D ? 4 : 400))
                (o.Position, o.Rotation, o.Scale) = (b.Position, turn, b.Scale);
            else
                (o.Position, o.Rotation, o.Scale) = (Between(a.Position, b.Position, t), Turn(new(a.TurnX, a.TurnY, a.TurnZ), turn, t), Between(a.Scale, b.Scale, t));
        }
    }

    /// <summary>What stands still stays exactly where it is.</summary>
    private static Vector3 Between(Vector3 from, Vector3 to, float t) => from == to ? to : Vector3.Lerp(from, to, t);

    private Vector3 Turn(Vector3 from, Vector3 to, float t) => from == to ? to
        : Scene.Is3D ? SceneObject.Degrees(Quaternion.Slerp(SceneObject.FromDegrees(from), SceneObject.FromDegrees(to), t))
        : to with { Z = from.Z + MathF.IEEERemainder(to.Z - from.Z, 360) * t };

    // ---- running ahead ----

    /// <summary>The server has done everything up to this input. Where it came to something else, go on from there.</summary>
    private void Correct(uint lastInput)
    {
        var wrong = false;
        foreach (var (thing, ahead) in _ahead)
        {
            wrong |= !ahead.After.TryGetValue(lastInput, out var mine) || !mine.AsSpan().SequenceEqual(thing.Mine);
            // That of the last one stays: the server may have a tick without a new one.
            while (ahead.After.Count > 0 && ahead.After.First().Key < lastInput) ahead.After.Remove(ahead.After.First().Key);
        }
        if (!wrong) return;
        var shown = _ahead.ToDictionary(a => a.Key, a => a.Value.Now.Position + a.Value.Off);
        foreach (var (thing, ahead) in _ahead)
        {
            if (ahead.Now != default) Corrections++;
            thing.ReadMine(thing.Mine!, _host.Data);
            ahead.Now = ahead.Before = (thing.Object.Position, thing.Object.Rotation);
        }
        Scene.Repeats = true;
        try
        {
            // The buttons are as they were when the server did this, or a held one would count as a new press.
            if (_inputs.TryGet(lastInput, out var last) && Me is { } me)
            {
                last.Give(me, _game.Controls);
                foreach (var c in _game.Controls) me.Input.Button(c.Name).TakePress();
            }
            foreach (var (number, input) in _inputs.Unacknowledged()) Step(input, number);
        }
        finally { Scene.Repeats = false; }
        foreach (var (thing, ahead) in _ahead)
        {
            var off = shown[thing] - ahead.Now.Position;
            ahead.Off = off.Length() < (Scene.Is3D ? 2 : 200) ? off : default;
        }
    }

    // ---- messages ----

    void ISceneWire.Came(SceneObject o) { }
    void ISceneWire.TellEveryone(Behaviour from, string message) { }

    void ISceneWire.TellServer(Behaviour from, string message)
    {
        if (Thing.HolderOf(from) is not { } o || !_things.TryGetValue(o.Id, out var thing) || Array.IndexOf(thing.Parts, from) is not (>= 0 and var part))
            throw new InvalidOperationException($"{from.DataTypeName} can only tell the server something from an object that is Online");
        Net.Send(new Asked { Letter = new Letter(o.Id, part, message) });
    }

    /// <summary>A message can be faster than what it is for. It waits a moment.</summary>
    private void Deliver()
    {
        for (var i = 0; i < _letters.Count; i++)
        {
            var (letter, since) = _letters[i];
            var there = _things.TryGetValue(letter.Object, out var thing) && !thing.Object.Away;
            if (!there && _time - since < 2) continue;
            _letters.RemoveAt(i--);
            if (!there || letter.Part >= thing!.Parts.Length) continue;
            var text = letter.Text;
            _play.Tell(thing.Parts[letter.Part], b => b.OnTold(text));
        }
    }
}
