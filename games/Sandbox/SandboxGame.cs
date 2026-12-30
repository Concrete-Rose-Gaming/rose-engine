using System.Numerics;
using Rose;
using Rose.Maps;
using Rose.Net;
using Rose.Render;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

[assembly: RoseGame(typeof(Sandbox.SandboxGame))]

namespace Sandbox;

/// <summary>
/// Milestone 3 test scene: two (or more) players in one zone. The client draws only what the server
/// replicates, over the real transport, even when it hosts the zone itself (listen mode binds a UDP
/// port and joins it like anyone else). Your creature is predicted from your own input and corrected
/// when the server disagrees; everyone else is drawn a little in the past, blended between snapshots.
/// WASD or arrows move, Space waves. The map has a bridge: take the stairs over it, or walk under.
/// </summary>
public sealed class SandboxGame : IGame
{
    private Rose.Assets.SpriteSheet _rosebud = null!;
    private Rose.Assets.SpriteSheet _budling = null!;
    private Handle<Rose.Gpu.Texture> _floor;
    private Rose.Assets.AssetStore _assets = null!;
    private SandboxSettings _settings = new();

    private SandboxOptions _options = new();
    private ZoneServer<PlayerInput>? _host;
    private uint _hostTick;
    private float _netAccumulator;
    private readonly World _client = new();
    private NetClient _net = null!;
    private LobbyClient _lobby = null!;
    private PlayerName _name;
    private double _roomDeadline = double.PositiveInfinity;
    private Rose.Platform.Window _window = null!;
    private readonly InputSender<PlayerInput> _inputs = new();
    private readonly InterpolationClock _interpolation = new(delayTicks: 2);
    private InputAxis2D _move = null!;
    private InputButton _wave = null!;
    private InputButton _start = null!;

    // Prediction of our own creature.
    private bool _predicting;
    private MapPosition _predicted;
    private Vector2 _predictedPrevious, _correction;
    private float _lastCorrection;
    private long _corrections;

    private readonly Dictionary<uint, double> _waves = new();
    private int _playersInView;
    private long _wavesSeen;
    private double _now;
    private double _nextReport = 5;
    private bool _reportedDisconnect;

    public void Init(GameContext context)
    {
        _rosebud = context.Assets.LoadSprite(Assets.Creatures.Rosebud);
        _budling = context.Assets.LoadSprite(Assets.Creatures.Budling);
        _floor = context.Assets.LoadTexture(Assets.Sprites.Floor);
        _assets = context.Assets;
        // Data assets: shared objects, so an edit in the inspector shows up here (and in the host's zone) at once.
        _settings = context.Assets.Data.Load<SandboxSettings>(Assets.Settings.Sandbox);
        if (_settings.Movement is { } movement) PlayerMovement.Settings = movement;
        _options = SandboxOptions.Parse(context.Options.Arguments);

        _move = context.Input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W).Bind(Key.Left, Key.Right, Key.Down, Key.Up)
            .Bind(PadButton.Left, PadButton.Right, PadButton.Down, PadButton.Up).Bind(PadStick.Left);
        _wave = context.Input.Button("Wave").Bind(Key.Space, PadButton.South);
        _start = context.Input.Button("Start").Bind(Key.Enter, PadButton.Start);
        _window = context.Window;
        _name = PlayerName.From(_options.Name ?? _options.Account);

        var schema = SandboxSimulation.CreateSchema();
        var rpcs = SandboxZone.CreateRpcSchema();
        var conditioner = _options.Loss > 0 || _options.DelayMs > 0 ? new LinkConditioner(_options.Loss, _options.DelayMs, seed: 7) : null;
        _net = new NetClient(schema, rpcs, _client, new NetClientOptions { ProtocolId = SandboxZone.ProtocolId, Conditioner = conditioner });
        _net.SnapshotApplied += OnSnapshot;
        _net.Rpcs.On<Waved>((RpcSender _, in Waved w) =>
        {
            _waves[w.Who.Value] = _now;
            _wavesSeen++;
        });
        _net.Disconnected += _ => { _predicting = false; _interpolation.Reset(); };
        _net.Welcomed += () =>
        {
            if (Math.Abs(_net.ServerTickRate - PlayerMovement.TickRate) > 1e-6)
                Log.Warn($"Server ticks at {_net.ServerTickRate} Hz but this build predicts at {PlayerMovement.TickRate} Hz: expect corrections");
        };

        SetUpLobby();
        if (_options.IsClientOnly) Join(_options.ConnectHost!, _options.ConnectPort);
        else HostAndJoin(context, schema, rpcs);

#if ROSE_DEV
        AttachTools(context);
#endif
    }

    /// <summary>
    /// Rooms, on a server that has them. The Sandbox draws no text, so the code and who is here go in the
    /// window title and the log; F1 has a Lobby panel in dev builds.
    /// </summary>
    private void SetUpLobby()
    {
        _lobby = new LobbyClient(_net);
        _lobby.Opened += () =>
        {
            _roomDeadline = double.PositiveInfinity;
            if (_options.CreateRoom || _options.OpenRoom) _lobby.Create(_name, _options.OpenRoom);
            else if (_options.AnyRoom) _lobby.JoinAny(_name);
            else if (_options.Room is { } code) _lobby.Join(code, _name);
            else ShowLobby("This server has rooms: start with --any-room to play with whoever is there, --create-room for one of your own, or --room CODE to join a friend");
        };
        _lobby.RoomChanged += room =>
        {
            var who = string.Join(", ", room.Players.Select(p => p.ClientId == room.LeaderId ? $"{p.Name} (leader)" : p.Name));
            var next = room.Phase == RoomPhase.Playing ? "playing" : _lobby.IsLeader ? "press Enter to start" : "waiting for the leader to start";
            ShowLobby($"Room {room.Code}: {room.Players.Count} of {room.Size}{(room.Open ? ", open to all" : "")}, {next}. {who}");
            if (_options.Bot && _lobby.IsLeader && room.Phase == RoomPhase.Waiting && room.Players.Count > 1) _lobby.Start();
        };
        _lobby.Left += () => ShowLobby("Left the room");
        _lobby.Refused += reason => ShowLobby(LobbyClient.Describe(reason));
        if (_options.WantsRoom) _net.Welcomed += () => _roomDeadline = _now + 3;
    }

    private void ShowLobby(string text)
    {
        Log.Info(text);
        _window.Title = $"Rose Sandbox - {text}";
    }

    private void Join(string host, int port)
    {
        ConnectToken token;
        if (_options.Account is { } account)
        {
            var login = new LoginClient(_options.Login!, SandboxZone.ProtocolId);
            var password = Environment.GetEnvironmentVariable("ROSE_PASSWORD") ?? AskForPassword(account);
            // Waits: nothing is on the screen yet. A game with a sign-in screen looks at the task from its update instead.
            var answer = (_options.NewAccount ? login.CreateAccountAsync(account, password) : login.SignInAsync(account, password)).GetAwaiter().GetResult();
            if (!answer.Ok) throw new InvalidOperationException(answer.Text);
            Log.Info(answer.Text);
            token = answer.Token!;
        }
        else if (_options.Token is { } text)
        {
            if (!ConnectToken.TryParse(text, out token)) throw new ArgumentException("--token is not a Rose connect token (it starts with rose1.)");
        }
        else
        {
            using var authority = new ConnectTokenAuthority(ConnectTokenAuthority.ReadKeyFile(_options.KeyFile!), SandboxZone.ProtocolId);
            token = authority.Issue((ulong)Random.Shared.NextInt64(1, long.MaxValue), TimeSpan.FromMinutes(5));
        }
        _net.Connect(host, port, token);
    }

    private static string AskForPassword(string account)
    {
        Console.Write($"Password for {account}: ");
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var typed = new System.Text.StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) typed.Length = Math.Max(0, typed.Length - 1);
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }
        Console.WriteLine();
        return typed.ToString();
    }

    /// <summary>Listen mode: host the zone in this process, then join it over UDP like any other client.</summary>
    private void HostAndJoin(GameContext context, ReplicationSchema schema, RpcSchema rpcs)
    {
        var key = _options.KeyFile is { } file ? ConnectTokenAuthority.ReadKeyFile(file) : ConnectTokenAuthority.NewSecretKey();
        var open = _options.ListenPort is not null;
        _host = new ZoneServer<PlayerInput>(new SandboxZone(), schema, rpcs, new NetServerOptions
        {
            Port = _options.ListenPort ?? 0,
            BindAddress = open ? "0.0.0.0" : "127.0.0.1",
            ProtocolId = SandboxZone.ProtocolId,
            TokenKey = key,
            TickRate = PlayerMovement.TickRate,
            Conditioner = _options.Loss > 0 || _options.DelayMs > 0 ? new LinkConditioner(_options.Loss, _options.DelayMs, seed: 11) : null,
        });
        _host.Start();
        if (open)
        {
            Log.Info(_options.KeyFile is not null
                ? $"Hosting on UDP {_host.Net.Port}. Others join with: Sandbox --connect <your address>:{_host.Net.Port} --key {_options.KeyFile} (or a token from sandbox-server token --key {_options.KeyFile})"
                : $"Hosting on UDP {_host.Net.Port} with a throwaway key, so nobody else can join. Pass --key server.key (sandbox-server keygen) to let others in.");
        }

        using (var authority = new ConnectTokenAuthority(key, SandboxZone.ProtocolId))
            _net.Connect("127.0.0.1", _host.Net.Port, authority.Issue(1, TimeSpan.FromMinutes(1)));

        // Join before the first frame, so the first frames already show the zone (and the smoke test is deterministic).
        var deadline = Environment.TickCount64 + 3000;
        while (_net.State != NetClientState.Connected && Environment.TickCount64 < deadline)
        {
            _host.Net.Poll();
            _net.Poll();
            Thread.Sleep(1);
        }
        if (_net.State != NetClientState.Connected) throw new InvalidOperationException($"Could not join the local zone: {_net.DisconnectReason}");
        _host.Tick(new Time(PlayerMovement.Step, 0, 0, 0, 0, ++_hostTick));
        while (_net.SnapshotsApplied == 0 && Environment.TickCount64 < deadline)
        {
            _host.Net.Poll(); // flushes packets a --net-delay conditioner is holding
            _net.Poll();
            Thread.Sleep(1);
        }
        Log.Info($"Listen mode: zone on UDP {_host.Net.Port}, joined as client {_net.ClientId}");
    }

#if ROSE_DEV
    /// <summary>F1: inspect the client world, and in listen mode the server world too (server edits replicate).</summary>
    private void AttachTools(GameContext context)
    {
        var tools = Rose.Tools.DevTools.Attach(context);
        Sandbox.Sim.InspectableComponents.Register(tools.Inspectors);
        if (_host is not null)
        {
            tools.AddWorld("Server", _host.World);
            foreach (var hero in _host.World.Query<Hero>()) tools.Select("Server", hero.Entity);
        }
        tools.AddWorld("Client", _client, editable: false);
        var typed = "";
        var open = false;
        tools.AddPanel("Lobby", () =>
        {
            if (!_lobby.IsOpen) { Hexa.NET.ImGui.ImGui.Text("This server has no rooms"); return; }
            if (_lobby.Room is not { } room)
            {
                if (Hexa.NET.ImGui.ImGui.Button("Play with anyone")) _lobby.JoinAny(_name);
                Hexa.NET.ImGui.ImGui.SameLine();
                if (Hexa.NET.ImGui.ImGui.Button("Create a room")) _lobby.Create(_name, open);
                Hexa.NET.ImGui.ImGui.SameLine();
                Hexa.NET.ImGui.ImGui.Checkbox("open to all", ref open);
                Hexa.NET.ImGui.ImGui.InputTextWithHint("##code", "room code", ref typed, 16);
                Hexa.NET.ImGui.ImGui.SameLine();
                if (Hexa.NET.ImGui.ImGui.Button("Join") && RoomCode.TryParse(typed, out var code)) _lobby.Join(code, _name);
                if (Hexa.NET.ImGui.ImGui.Button("Show open rooms")) _lobby.AskForRooms();
                foreach (var r in _lobby.Rooms)
                {
                    if (Hexa.NET.ImGui.ImGui.Button($"Join##{r.Code}")) _lobby.Join(r.Code, _name);
                    Hexa.NET.ImGui.ImGui.SameLine();
                    Hexa.NET.ImGui.ImGui.TextUnformatted($"{r.Leader}'s room, {r.Phase}, {r.Players} of {r.Size}");
                }
                return;
            }
            Hexa.NET.ImGui.ImGui.Text($"Room {room.Code}, {room.Phase}, {room.Players.Count} of {room.Size}");
            foreach (var p in room.Players)
            {
                Hexa.NET.ImGui.ImGui.TextUnformatted(p.ClientId == room.LeaderId ? $"{p.Name} (leader)" : p.Name);
                if (!_lobby.IsLeader || p.ClientId == room.LeaderId) continue;
                Hexa.NET.ImGui.ImGui.SameLine();
                if (Hexa.NET.ImGui.ImGui.SmallButton($"Remove##{p.ClientId}")) _lobby.Remove(p.ClientId);
            }
            var isOpen = room.Open;
            if (_lobby.IsLeader && Hexa.NET.ImGui.ImGui.Checkbox("Open to all", ref isOpen)) _lobby.SetOpen(isOpen);
            if (_lobby.IsLeader && room.Phase == RoomPhase.Waiting && Hexa.NET.ImGui.ImGui.Button("Start")) _lobby.Start();
            if (Hexa.NET.ImGui.ImGui.Button("Leave")) _lobby.Leave();
        });
        // The game's data (speed, creature looks) is in Windows > Data: change it while it runs, Save keeps it.
        tools.AddPanel("Network", () =>
        {
            static void g(string text) => Hexa.NET.ImGui.ImGui.Text(text);
            g($"{(_host is null ? "client" : "listen host")}: {_net.State}, client {_net.ClientId}, RTT {_net.RoundTripMs} ms");
            g($"loss {_options.Loss:P0}, delay {_options.DelayMs} ms (outgoing unreliable)");
            g($"snapshots applied {_net.SnapshotsApplied}, lost {_net.SnapshotsLost}");
            g($"in {_net.BytesReceived / 1024.0:F1} KB, out {_net.BytesSent / 1024.0:F1} KB");
            g($"inputs sent up to {_inputs.Newest}, server processed {_inputs.Acknowledged}");
            g($"prediction corrections {_corrections}, last {_lastCorrection:F2} px");
            g($"render tick {_interpolation.RenderTick:F2}, newest {_net.Replicator.Latest?.Tick ?? 0}");
            if (_host?.Rules is SandboxZone zone) g($"paths: {zone.Wanderers.Paths.Completed} found, {zone.Wanderers.Paths.Waiting} waiting, {zone.Wanderers.Paths.TilesLastTick} tiles searched last tick");
            if (_host is not null) g($"server: {_host.PlayerCount} player(s), {_host.World.NetEntityCount} entities");
        });
    }
#endif

    /// <summary>
    /// The engine's fixed rate is up to the host (the dev host defaults to 60 Hz), but the zone and
    /// prediction must run at the game's rate, exactly one input per server tick. So the network side
    /// keeps its own 20 Hz clock and steps it from whatever fixed rate the engine runs.
    /// </summary>
    public void FixedUpdate(in Time time)
    {
        _netAccumulator += time.Fixed;
        var steps = 0;
        while (_netAccumulator >= PlayerMovement.Step)
        {
            _netAccumulator -= PlayerMovement.Step;
            // A long stall would otherwise replay a burst of ticks; the zone logs and skips them instead.
            if (++steps <= 4) NetTick(time);
        }
        if (steps > 4) _netAccumulator = 0;
    }

    private void NetTick(in Time time)
    {
        if (_host is not null)
            _host.Tick(new Time(PlayerMovement.Step, time.Delta, 0, _hostTick * (double)PlayerMovement.Step, time.Frame, ++_hostTick));
        _net.Poll();
        // Presses made while not connected are dropped, not saved up for later.
        var wave = _wave.TakePress();
        var start = _start.TakePress();
        if (_net.State != NetClientState.Connected) return;
        if (start && _lobby.Room is { Phase: RoomPhase.Waiting }) _lobby.Start();

        var move = _move.Value;
        if (_options.Bot)
        {
            // Walk a circle about 300 px across, and wave every two seconds.
            var phase = _inputs.Newest * 0.08f + _net.ClientId;
            move = new Vector2(MathF.Cos(phase), MathF.Sin(phase));
            wave = _inputs.Newest % 40 == 39;
        }
        if (_predicting)
        {
            var input = PlayerInput.From(move);
            _inputs.Push(input);
            _predictedPrevious = _predicted.Position;
            _predicted = PlayerMovement.Apply(SandboxMap.Map, _predicted, input);
            _net.SendInputs(_inputs);
        }
        if (wave) _net.Send(new Wave());
    }

    /// <summary>
    /// A snapshot landed. Reset our creature to where the server has it, as of the newest input the
    /// server processed, then replay every input since. If that lands somewhere else than we had
    /// predicted, ease the difference out over a few frames instead of popping.
    /// </summary>
    private void OnSnapshot(uint tick, uint lastInput)
    {
        _interpolation.OnSnapshot(tick);
        var players = 0;
        foreach (var _ in _client.Query<Player>()) players++;
        if (players != _playersInView)
        {
            _playersInView = players;
            Log.Info($"Players in view: {players}");
        }
        _inputs.Acknowledge(lastInput);
        MapPosition? server = null;
        foreach (var item in _client.Query<LocallyOwned, Transform2D>())
        {
            server = item.Item2.Place;
            break;
        }
        if (server is null)
        {
            _predicting = false;
            return;
        }
        var replayed = server.Value;
        foreach (var (_, input) in _inputs.Unacknowledged()) replayed = PlayerMovement.Apply(SandboxMap.Map, replayed, input);
        if (!_predicting)
        {
            _predicted = replayed;
            _predictedPrevious = replayed.Position;
            _correction = Vector2.Zero;
            _predicting = true;
            return;
        }
        if (_predicted == replayed) return;
        var error = _predicted.Position - replayed.Position;
        _corrections++;
        _lastCorrection = error.Length();
        _predicted = replayed;
        _predictedPrevious -= error;
        _correction = _lastCorrection > 96 ? Vector2.Zero : _correction + error;
    }

    public void Update(in Time time)
    {
        _now = time.Total;
        _correction *= MathF.Exp(-12f * time.Delta);
        if (_correction.LengthSquared() < 0.0001f) _correction = Vector2.Zero;
        _interpolation.Advance(time.Delta, _net.ServerTickRate > 0 ? _net.ServerTickRate : PlayerMovement.TickRate);

        if (_net.State == NetClientState.Disconnected && !_reportedDisconnect)
        {
            _reportedDisconnect = true;
            Log.Error($"Not connected: {_net.DisconnectReason}");
        }
        if (time.Total > _roomDeadline)
        {
            _roomDeadline = double.PositiveInfinity;
            Log.Error("This server has no rooms (it was not started with --rooms), so --create-room, --open-room, --any-room and --room do nothing here");
        }
        if (time.Total < _nextReport) return;
        _nextReport += 5;
        Log.Info($"net: {_net.State}, RTT {_net.RoundTripMs} ms, {_net.SnapshotsApplied} snapshots ({_net.SnapshotsLost} lost), " +
                 $"in {_net.BytesReceived / 1024.0:F1} KB, out {_net.BytesSent / 1024.0:F1} KB, client sees {_client.NetEntityCount} ({_playersInView} players), waves {_wavesSeen}, corrections {_corrections}");
    }

    public void Render(in Time time, Renderer renderer)
    {
        var (w, h) = renderer.Viewport;
        if (w == 0) (w, h) = (1280, 720);

        DrawMap(renderer, w, h);

        var bracket = _net.Replicator.TryGetBracket(_interpolation.RenderTick, out var from, out var to, out var blend);
        foreach (var item in _client.Query<Transform2D, Sprite>())
        {
            var t = item.Item1;
            var id = _client.GetNetId(item.Entity);
            if (_predicting && _client.Has<LocallyOwned>(item.Entity))
            {
                // Ours: predicted, between the last two client ticks.
                t.Position = Vector2.Lerp(_predictedPrevious, _predicted.Position, Math.Clamp(_netAccumulator / PlayerMovement.Step + time.Alpha * time.Fixed / PlayerMovement.Step, 0, 1)) + _correction;
                t.Floor = (byte)_predicted.Floor;
            }
            else if (bracket && id.IsValid && from.TryGet(id, out Transform2D a))
            {
                // Everyone else: in the past, between two snapshots.
                if (!to.TryGet(id, out Transform2D b)) b = a;
                t.Position = Vector2.Lerp(a.Position, b.Position, blend);
                t.Depth = float.Lerp(a.Depth, b.Depth, blend);
                t.Rotation = LerpAngle(a.Rotation, b.Rotation, blend);
                t.Floor = blend < 0.5f ? a.Floor : b.Floor;
            }
            var s = item.Item2;
            var position = new Vector3(t.Position, t.Depth);
            var color = SandboxSimulation.Unpack(s.Tint) * FloorOpacity(t.Floor);
            var layer = FloorLayer(t.Floor) + s.Layer;
            if (s.Kind == SpriteKind.Floor)
            {
                renderer.Sprites.Draw(_floor, position, new Vector2(s.Size), color: color, rotation: t.Rotation, layer: layer);
                continue;
            }
            var size = (float)s.Size;
            var look = LookOf(s.Kind);
            var waveSeconds = look?.WaveSeconds ?? 0.6f;
            if (_waves.TryGetValue(id.Value, out var waved))
            {
                var age = _now - waved;
                if (age >= 0 && age < waveSeconds) size *= 1f + (look?.WaveGrow ?? 0.35f) * MathF.Sin((float)(age / waveSeconds) * MathF.PI);
                else if (age >= waveSeconds) _waves.Remove(id.Value);
            }
            if (look is not null) color *= look.Tint;
            // Animation is cosmetic and client side: each entity's clock is offset by its NetId so the ring doesn't move in lockstep.
            var sheet = look is { Sprite: var sprite } && _assets.Manifest.Find(sprite)?.Kind == AssetKind.Sprite ? _assets.LoadSprite(sprite) : s.Kind == SpriteKind.Budling ? _budling : _rosebud;
            var seed = id.Value;
            var clock = time.Total + seed * 0.37;
            var frame = PickFrame(sheet, clock);
            renderer.Sprites.Draw(sheet, frame, position, size / sheet.CanvasSize.Y, color, t.Rotation, layer, flipX: seed % 2 == 0 && s.Kind == SpriteKind.Budling);
        }
    }

    /// <summary>Each floor's tiles and creatures draw over everything on the floors below.</summary>
    private static int FloorLayer(int floor) => floor * 10;

    /// <summary>Floors over your head turn see-through while you are under them. Colours are premultiplied, so this scales all four channels.</summary>
    private float FloorOpacity(int floor) => _predicting && floor > _predicted.Floor && Covered() ? 0.35f : 1f;

    private bool Covered()
    {
        var map = SandboxMap.Map;
        var here = map.TileAt(_predicted);
        for (var above = here.Floor + 1; above < map.Floors; above++)
            if (map[here with { Floor = above }] != TileKind.Void && !map.IsUpperHalf(here with { Floor = above })) return true;
        return false;
    }

    /// <summary>The zone map, plain but readable: ground, raised walls, plank decks and striped stairs.</summary>
    private void DrawMap(Renderer renderer, float width, float height)
    {
        var map = SandboxMap.Map;
        var size = (float)map.TileSize;
        var centre = new Vector2(renderer.Camera.Position.X, renderer.Camera.Position.Y);
        var half = new Vector2(width, height) / (2 * renderer.Camera.Zoom);
        var first = map.TileAt(new MapPosition(centre - half, 0));
        var last = map.TileAt(new MapPosition(centre + half, 0));
        for (var floor = 0; floor < map.Floors; floor++)
        {
            var opacity = FloorOpacity(floor);
            for (var y = Math.Max(0, first.Y); y <= Math.Min(map.Height - 1, last.Y); y++)
                for (var x = Math.Max(0, first.X); x <= Math.Min(map.Width - 1, last.X); x++)
                {
                    var t = new TileCoord(x, y, floor);
                    var kind = map[t];
                    if (kind == TileKind.Void || map.IsUpperHalf(t)) continue;
                    var at = map.Center(t);
                    var layer = FloorLayer(floor) - 1;
                    if (TileMap.IsStairs(kind))
                    {
                        // Four treads, brighter the higher they are.
                        var up = kind switch { TileKind.StairsNorth => Vector2.UnitY, TileKind.StairsEast => Vector2.UnitX, TileKind.StairsSouth => -Vector2.UnitY, _ => -Vector2.UnitX };
                        var tread = up.X == 0 ? new Vector2(size, size / 4) : new Vector2(size / 4, size);
                        for (var i = 0; i < 4; i++)
                            renderer.Sprites.Draw(_floor, at + up * ((i - 1.5f) * size / 4), tread, new Vector4(1.5f + i * 0.5f, 1.3f + i * 0.4f, 0.8f + i * 0.2f, 1f) * opacity, layer: layer);
                        continue;
                    }
                    var tint = kind == TileKind.Wall ? new Vector4(0.45f, 0.5f, 0.6f, 1f)
                        : floor == 0 ? Vector4.One : new Vector4(2.1f, 1.7f, 0.9f, 1f);
                    renderer.Sprites.Draw(_floor, at, new Vector2(size), tint * opacity, layer: layer);
                }
        }
        if (_options.ShowPaths && _host?.Rules is SandboxZone zone) DrawPaths(renderer, zone);
    }

    /// <summary>--show-paths, listen mode only: where each wandering creature is headed.</summary>
    private void DrawPaths(Renderer renderer, SandboxZone zone)
    {
        foreach (var item in zone.World.Query<Wanderer, Transform2D>())
        {
            if (item.Item1.Path is not { HasPath: true } path) continue;
            var from = item.Item2.Position;
            for (var i = item.Item1.Walker.Next; i < path.Waypoints.Count; i++)
            {
                var to = path.Waypoints[i];
                var way = to.Position - from;
                if (way != Vector2.Zero)
                    renderer.Sprites.Draw(_floor, (from + to.Position) / 2, new Vector2(way.Length(), 4), new Vector4(4f, 4f, 1.2f, 1f), MathF.Atan2(way.Y, way.X), FloorLayer(SandboxMap.Map.Floors));
                from = to.Position;
            }
        }
    }

    private CreatureLook? LookOf(SpriteKind kind)
    {
        foreach (var look in _settings.Looks) if (look is not null && look.Kind == kind) return look;
        return null;
    }

    /// <summary>Idle, with a short blink every few seconds when the sprite has a "blink" tag.</summary>
    private static int PickFrame(Rose.Assets.SpriteSheet sheet, double clock)
    {
        const double blinkEvery = 3.2;
        var blink = sheet.FindTag("blink");
        if (blink is not null)
        {
            var sinceBlink = clock % blinkEvery;
            if (sinceBlink < SpriteAnimation.Length(sheet.Frames, blink)) return sheet.FrameAt(blink, sinceBlink);
        }
        return sheet.FrameAt(sheet.FindTag("idle"), clock);
    }

    private static float LerpAngle(float a, float b, float t)
    {
        var d = b - a;
        if (d > MathF.PI) d -= MathF.Tau;
        else if (d < -MathF.PI) d += MathF.Tau;
        return a + d * t;
    }

    public void Shutdown()
    {
        if (_net is not null)
            Log.Info($"Session: {_net.SnapshotsApplied} snapshots ({_net.SnapshotsLost} lost), {_playersInView} players in view, waves {_wavesSeen}, " +
                     $"inputs {_inputs.Newest} sent / {_inputs.Acknowledged} processed, corrections {_corrections}");
        _net?.Dispose();
        _host?.Dispose();
    }
}
