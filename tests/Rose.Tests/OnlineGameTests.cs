using System.Numerics;
using Rose.Data;
using Rose.Net;
using Rose.Multiplayer;
using Rose.Scenes;
using Rose.Server;
using Rose.Sim;

namespace Rose.Tests;

/// <summary>Runs on the server: when asked, it brings in a rat, sends everybody to another scene, or pays.</summary>
public sealed partial class Innkeeper : Behaviour
{
    [Shared] public int Gold;
    [Shared] public List<string> Guests = new();
    [DataIgnore] public List<string> Heard = new();

    public override void OnJoin(Player player) => Guests.Add($"{player.Number}");
    public override void OnQuit(Player player) => Guests.Remove($"{player.Number}");
    public override void OnTold(string message) => Heard.Add(message);
    public override void OnAsked(Player player, string message)
    {
        Heard.Add($"{player.Number}: {message}");
        switch (message)
        {
            case "rat": Scene.Spawn("Rat", new Vector2(50, 60)).Player = player; break;
            case "clean": foreach (var rat in Scene.All<Spin>().ToList()) rat.Object.Destroy(); break;
            case "leave": Scene.Load("cellar"); break;
            case "sail": Scene.Load("island"); break;
            case "pay": Gold += 10; Object.Get<Label>()!.Text = $"{Gold} gold"; TellEveryone("clink"); break;
            case "close": Object.Active = false; break;
            case "nonsense": throw new FormatException("this is not a number");
            case "dawdle": Thread.Sleep(1100); throw new FormatException("this took long");
            case "push": player.Object!.Position.X += 300; break;
        }
    }
}

/// <summary>Goes up and down.</summary>
public sealed partial class Lift : Behaviour
{
    private float _time;
    public override void FixedUpdate(float seconds)
    {
        _time += seconds;
        Object.Position.Y = 0.1f + 1.5f * (1 - MathF.Cos(_time * 2));
    }
}

/// <summary>A game from a project folder, on a server and with players, over real sockets on this machine.</summary>
[Collection("network")]
public sealed class OnlineGameTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-onlinegame-").FullName;
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private SceneZone _zone;
    private readonly PlayerFolder _kept;
    private readonly DataStore _data;
    private readonly GameProject _project = new() { Name = "Inn", StartScene = "inn" };
    private readonly OnlineGame _game;
    private ZoneServer<SceneInput> _server;
    private readonly List<Someone> _all = new();
    private ulong _account;
    private uint _tick;

    private sealed class Someone(SceneClient client, SceneHost host, ScenePlayer play, List<string> errors) : IDisposable
    {
        public SceneClient Client => client;
        public Input Input => host.Input;
        public Scene Scene => play.Scene;
        public SceneObject? Me => play.Scene.Me?.Object;
        public List<string> Errors => errors;
        public void Dispose() => client.Dispose();
    }

    public OnlineGameTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        Directory.CreateDirectory(Path.Combine(_folder, "Scenes"));
        Directory.CreateDirectory(Path.Combine(_folder, "Prefabs"));
        _data = new DataStore(_folder);
        _project.Controls.Add(new("Shoot", [MouseButton.Left]));
        var host = new SceneHost(_data, new Input());
        var workshop = new Scene(host) { Name = "workshop" };
        var guest = workshop.Add("Guest");
        guest.Add(new Online());
        guest.Add(new Sprite());
        guest.Add(new PlayerControl { Speed = 120 });
        guest.Add(new BoxCollider { Size = new(10, 10, 10) });
        var lamp = workshop.Add("lamp");
        lamp.SetParent(guest, stay: false);
        lamp.Position = new(0, 20, 0);
        lamp.Add(new Online());
        lamp.Add(new Spin { Speed = new(0, 0, 90) });
        Prefab(guest);
        var rat = workshop.Add("Rat");
        rat.Add(new Online());
        rat.Add(new Spin { Speed = new(0, 0, 90) });
        Prefab(rat);

        var inn = new Scene(host) { Name = "inn" };
        Starts(inn, 0);
        var wall = inn.Add("wall");
        wall.Position = new(200, 0, 0);
        wall.Add(new BoxCollider { Size = new(20, 400, 10) });
        var keeper = inn.Add("keeper");
        keeper.Position = new(0, 80, 0);
        keeper.Add(new Online());
        keeper.Add(new Innkeeper());
        keeper.Add(new Label { Text = "Welcome" });
        inn.Add("clock").Add(new Spin());
        Save(inn);
        var cellar = new Scene(host) { Name = "cellar" };
        Starts(cellar, -500);
        cellar.Add("welcome").Add(new Menu { OpenAtStart = true }); // the server has no use for it, and goes on
        Save(cellar);

        // An island in 3D, with a lift that the server moves, and players who jump.
        var hopper = workshop.Add("Hopper");
        hopper.Add(new Online());
        hopper.Add(new PlayerControl { Style = ControlStyle.TopDown, Speed = 5, RunSpeed = 8, SpeedUpTime = 0.1f, JumpHeight = 1.5f, Jumps = 2, Gravity = 25, StepHeight = 0.3f });
        hopper.Add(new CapsuleCollider { Radius = 0.4f, Height = 1.8f });
        Prefab(hopper);
        var island = new Scene(host) { Name = "island", Is3D = true };
        var beach = island.Add("beach");
        beach.Position = new(0, 2, 0);
        beach.Add(new PlayerStart { Prefab = "Hopper" });
        var ground = island.Add("ground");
        ground.Position = new(0, -0.5f, 0);
        ground.Add(new BoxCollider { Size = new(60, 1, 60) });
        var lift = island.Add("lift");
        lift.Position = new(5, 0.1f, 0);
        lift.Add(new Online());
        lift.Add(new BoxCollider { Size = new(3, 0.2f, 3) });
        lift.Add(new Lift());
        var eye = island.Add("eye");
        (eye.Position, eye.Rotation) = (new(0, 8, -10), new(35, 30, 0));
        eye.Add(new GameCamera());
        Save(island);

        var title = new Scene(host) { Name = "title" };
        title.Add("play").Add(new Rose.Scenes.Button { Text = "Play", Does = ButtonAction.GoOnline });
        Save(title);
        (_project.StartScene, _project.OnlineScene) = ("title", "inn");

        _game = new OnlineGame(_folder, _project, scripts: 1);
        _server = _game.NewServer(new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", ProtocolId = _game.ProtocolId, TokenKey = _key }, _zone = new SceneZone(_game, _data));
        _server.RememberPlayers(_kept = new PlayerFolder(Path.Combine(_folder, "kept")));
        _server.Start();

        // Two who come in at the same place would push each other out of it.
        void Starts(Scene s, float x)
        {
            foreach (var y in new[] { 0, -50, -100 })
            {
                var start = s.Add("start");
                start.Position = new(x, y, 0);
                start.Add(new PlayerStart { Prefab = "Guest" });
            }
        }
        void Save(Scene s) => File.WriteAllText(Path.Combine(_folder, "Scenes", s.Name + ".scene"), SceneFile.Write(s));
        void Prefab(SceneObject o) => File.WriteAllText(Path.Combine(_folder, "Prefabs", o.Name + Prefabs.Extension), SceneFile.WritePrefab(o));
    }

    public void Dispose()
    {
        foreach (var s in _all) s.Dispose();
        _server.Dispose();
        _kept.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Scene ServerScene => ((SceneZone)_server.Rules).Scene;

    private Someone Join(LinkConditioner? link = null, OnlineGame? game = null)
    {
        game ??= _game;
        var host = game.HostWithoutWindow(_data);
        var errors = new List<string>();
        var play = new ScenePlayer(new Scene(host) { Role = SceneRole.Player }, _ => throw new FileNotFoundException(), errors.Add);
        var client = new SceneClient(game, host, play, new NetClientOptions { Conditioner = link });
        using var authority = new ConnectTokenAuthority(_key, game.ProtocolId);
        client.Net.Connect("127.0.0.1", _server.Net.Port, authority.Issue(++_account, TimeSpan.FromMinutes(1)));
        var someone = new Someone(client, host, play, errors);
        _all.Add(someone);
        return someone;
    }

    /// <param name="pause">The sockets send what is waiting every 15 ms. Where it matters that no input comes too late, ticks are no faster than that.</param>
    private void Tick(int times = 1, int pause = 2)
    {
        for (; times > 0; times--)
        {
            _server.Tick(new Time(1f / 30, 0, 0, _tick / 30.0, _tick, ++_tick));
            foreach (var s in _all)
                for (var i = 0; i < 2; i++)
                {
                    s.Client.FixedUpdate(1 / 60f);
                    s.Client.Update(1 / 60f);
                }
            Thread.Sleep(pause);
        }
        Assert.All(_all, s => Assert.Empty(s.Errors));
    }

    private bool Until(Func<bool> done, int ticks = 600)
    {
        for (; ticks > 0 && !done(); ticks--) Tick();
        return done();
    }

    private Someone In(LinkConditioner? link = null)
    {
        var s = Join(link);
        Assert.True(Until(() => s.Me is not null), $"{s.Client.Net.State} {s.Client.Net.DisconnectReason}");
        return s;
    }

    [Fact]
    public void PlayersSeeTheSameSceneAndEachOther()
    {
        var (anna, ben) = (In(), In());
        Assert.True(Until(() => anna.Scene.Players.Count == 2 && ben.Scene.Players.All(p => p.Object is not null)));
        Assert.Equal("inn", anna.Scene.Name);
        Assert.Equal(["1", "2"], anna.Scene.Find("keeper")!.Get<Innkeeper>()!.Guests);
        Assert.Equal(2, anna.Scene.Objects.Count(o => o.Name == "Guest"));

        anna.Input.SetKey(Key.D, true);
        Tick(30, pause: 20);
        anna.Input.SetKey(Key.D, false);
        Tick(20);
        var there = ServerScene.Players[0].Object!;
        Assert.Equal(120, there.Position.X, 0);
        Assert.Equal(there.Position, anna.Me!.Position);
        Assert.Equal(there.Position, ben.Scene.Players[0].Object!.Position);
        Assert.Equal(0, anna.Scene.Players[1].Object!.Position.X);
        // The first of its states is a correction, as there was none; after that they agreed.
        Assert.InRange(anna.Client.Corrections, 0, 1);

        // Into the wall, and looking the other way.
        anna.Input.SetKey(Key.D, true);
        Tick(40);
        Assert.Equal(185, anna.Me!.Position.X, 0);
        anna.Input.SetKey(Key.D, false);
        anna.Input.SetKey(Key.A, true);
        Assert.True(Until(() => ben.Scene.Players[0].Object!.Get<Sprite>()!.FlipX));

        // What hangs on them turns by itself, and what is not Online turns for everybody alone.
        var lamp = ben.Scene.Players[0].Object!.Children.Single();
        Assert.NotEqual(0, lamp.Rotation.Z);
        Assert.Equal(20, lamp.Position.Y, 2);

        ben.Dispose();
        _all.Remove(ben);
        Assert.True(Until(() => anna.Scene.Players.Count == 1 && anna.Scene.Objects.Count(o => o.Name == "Guest") == 1));
        Assert.True(Until(() => anna.Scene.Find("keeper")!.Get<Innkeeper>()!.Guests.Count == 1));
    }

    [Fact]
    public void PlayersAskAndTheServerDecides()
    {
        var (anna, ben) = (In(), In());
        Ask("pay");
        Assert.True(Until(() => ben.Scene.Find("keeper")!.Get<Innkeeper>()!.Heard.Count > 0));
        var keeper = ben.Scene.Find("keeper")!;
        Assert.Equal(["clink"], keeper.Get<Innkeeper>()!.Heard);
        Assert.True(Until(() => keeper.Get<Innkeeper>()!.Gold == 10));
        Assert.Equal("10 gold", keeper.Get<Label>()!.Text); // a component of the engine shares its fields by itself

        Ask("rat");
        Assert.True(Until(() => ben.Scene.Find("Rat") is not null && anna.Scene.Find("Rat") is not null));
        Assert.Equal(new(50, 60, 0), ben.Scene.Find("Rat")!.Position);
        Assert.Same(ben.Scene.Players[0], ben.Scene.Find("Rat")!.Player);
        Assert.Equal(ServerScene.Find("Rat")!.Id, ben.Scene.Find("Rat")!.Id);

        // Who comes later gets it all.
        var carl = In();
        Assert.True(Until(() => carl.Scene.Find("Rat") is not null));
        Assert.Equal("10 gold", carl.Scene.Find("keeper")!.Get<Label>()!.Text);
        Ask("clean");
        Assert.True(Until(() => _all.All(s => s.Scene.Find("Rat") is null)));

        Ask("close");
        Assert.True(Until(() => _all.All(s => s.Scene.Find("keeper") is null)));

        void Ask(string what) => anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer(what);
    }

    [Fact]
    public void WhatOnePlayerAsksDoesNotStopAScriptForAll()
    {
        var (anna, ben) = (In(), In());
        for (var i = 0; i < 20; i++) anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("nonsense");
        var keeper = ServerScene.Find("keeper")!.Get<Innkeeper>()!;
        Assert.True(Until(() => keeper.Heard.Count == 20));
        ben.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("pay");
        Assert.True(Until(() => ben.Scene.Find("keeper")!.Get<Innkeeper>()!.Gold == 10));

        // But nobody holds up the game for all others twice.
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("dawdle");
        Assert.True(Until(() => keeper.Faulted));
    }

    [Fact]
    public void PlayersKnowOnlyOfWhatIsNear()
    {
        _server.Dispose();
        _project.Sight = 150;
        _server = _game.NewServer(new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", ProtocolId = _game.ProtocolId, TokenKey = _key }, _zone = new SceneZone(_game, _data));
        _server.Start();
        var (anna, ben) = (In(), In());
        var (keeper, rat) = (ServerScene.Find("keeper")!, ServerScene.Spawn("Rat", new Vector2(600, 0)));
        ServerScene.Players[1].Object!.Position = new(500, 0, 0);
        Assert.True(Until(() => ben.Scene.Find("Rat") is not null && ben.Scene.Find("keeper") is null && anna.Scene.Players[1].Object is null));
        Assert.Null(anna.Scene.Find("Rat"));
        Assert.NotNull(anna.Scene.Find("keeper"));
        Assert.Equal(2, anna.Scene.Players.Count); // who plays is no secret

        keeper.Get<Innkeeper>()!.TellEveryone("psst");
        keeper.Get<Innkeeper>()!.Gold = 7;
        Assert.True(Until(() => anna.Scene.Find("keeper")!.Get<Innkeeper>()! is { Gold: 7, Heard: ["psst"] }));
        rat.Position = new(100, 0, 0);
        keeper.Position = new(500, 80, 0);
        Assert.True(Until(() => anna.Scene.Find("Rat") is not null && anna.Scene.Find("keeper") is null && ben.Scene.Find("Rat") is null && ben.Scene.Find("keeper") is not null));
        Assert.Equal(7, ben.Scene.Find("keeper")!.Get<Innkeeper>()!.Gold);
        Assert.Empty(ben.Scene.Find("keeper")!.Get<Innkeeper>()!.Heard);
    }

    [Fact]
    public void OnlyTheServerBringsInWhatIsOnline()
    {
        var anna = In();
        Assert.Throws<InvalidOperationException>(() => anna.Scene.Spawn("Rat", new Vector2(1, 1)));
        Assert.Throws<InvalidOperationException>(() => anna.Scene.Find("clock")!.Get<Spin>()!.TellServer("hello"));
        Assert.Throws<ArgumentException>(() => anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer(new string('x', 1001)));
    }

    [Fact]
    public void EverybodyGoesToTheNextScene()
    {
        var (anna, ben) = (In(), In());
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("leave");
        Assert.True(Until(() => _all.All(s => s.Scene.Name == "cellar" && s.Me is not null && s.Scene.Players.Count == 2)));
        Assert.True(anna.Scene.StandsStill);
        Assert.False(ServerScene.StandsStill);
        foreach (var s in _all) s.Scene.CloseMenu();
        Tick(10);
        Assert.Equal(-500, anna.Me!.Position.X);
        ben.Input.SetKey(Key.D, true);
        Tick(30, pause: 20);
        ben.Input.SetKey(Key.D, false);
        Tick(20);
        Assert.Equal(-380, anna.Scene.Players[1].Object!.Position.X, 0);
        Assert.Equal(ServerScene.Players[1].Object!.Position, ben.Me!.Position);
    }

    [Fact]
    public void OnABadConnectionAPlayerStillMovesAtOnce()
    {
        var anna = In(new LinkConditioner(loss: 0.1, delayMs: 15, jitterMs: 5));
        Tick(20);
        anna.Input.SetKey(Key.D, true);
        Tick(3);
        Assert.InRange(anna.Me!.Position.X, 4, 12.1f); // the server knows nothing of it yet, or hardly
        Tick(20);
        anna.Input.SetKey(Key.D, false);
        Tick(40);
        Assert.Equal(ServerScene.Players[0].Object!.Position, anna.Me!.Position);

        // Something the server does to them comes as a correction, and is not jumped to.
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("push");
        var before = anna.Client.Corrections;
        Assert.True(Until(() => anna.Client.Corrections > before));
        Tick(40);
        Assert.Equal(ServerScene.Players[0].Object!.Position, anna.Me!.Position);
    }

    [Fact]
    public void RunningAndJumpingIsTheSameOnBothSides()
    {
        var anna = In();
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("sail");
        Assert.True(Until(() => anna.Scene.Name == "island" && anna.Me is { InTheAir: false, Position.Y: < 1.5f }));
        Tick(10, pause: 20);
        var before = anna.Client.Corrections;
        var highest = 0f;
        // Along the shore, away from the lift: around, running, and jumping twice in a row.
        Key[] keys = [Key.W, Key.A, Key.LeftShift, Key.Space, Key.W, Key.Space, Key.A];
        for (var i = 0; i < 84; i++)
        {
            if (i % 12 == 0) anna.Input.SetKey(keys[i / 12], true);
            if (i % 12 == 5) anna.Input.SetKey(keys[i / 12], false);
            Tick(1, pause: 17);
            highest = MathF.Max(highest, anna.Me!.Position.Y);
        }
        Assert.InRange(highest, 1.5f, 5);
        Assert.Equal(before, anna.Client.Corrections);
        Tick(20);
        var there = ServerScene.Players[0].Object!;
        Assert.Equal((there.Position, there.Rotation), (anna.Me!.Position, anna.Me.Rotation));
        Assert.True(Vector3.Distance(there.Position, new(0, there.Position.Y, 0)) > 1);
    }

    [Fact]
    public void ALiftOfTheServersTakesPlayersAlong()
    {
        var anna = In();
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("sail");
        Assert.True(Until(() => anna.Scene.Name == "island" && anna.Me is { InTheAir: false, Position.Y: < 1.5f }));
        ServerScene.Players[0].Object!.Position = new(5, 5, 0);
        Tick(60, pause: 17);
        // Up and down with it, on the server and as it is seen: never through the floor of it, nor far above.
        var (lowest, highest) = (9f, 0f);
        for (var i = 0; i < 100; i++)
        {
            Tick(1, pause: 17);
            var (lift, me) = (anna.Scene.Find("lift")!.Position.Y, anna.Me!.Position.Y - 0.9f - 0.1f);
            Assert.InRange(me - lift, -0.35f, 0.35f);
            (lowest, highest) = (MathF.Min(lowest, me), MathF.Max(highest, me));
        }
        Assert.InRange(highest - lowest, 2, 3.5f);
    }

    /// <summary>A whole game that begins offline, as an exported one does.</summary>
    private (ScenePlayer Play, OnlineConnection Way, SceneHost Host) Begin(ServerAddress server, string? memory)
    {
        var host = _game.HostWithoutWindow(_data);
        var way = OnlineConnection.WithAccounts(_game, host, server, memory);
        host.Connection = way;
        return (new ScenePlayer(_game.Open(host, "title"), n => _game.Open(host, n), e => throw new Xunit.Sdk.XunitException(e)), way, host);
    }

    private bool Until(ScenePlayer play, Func<bool> done)
    {
        return Until(() =>
        {
            for (var i = 0; i < 2; i++)
            {
                play.FixedUpdate(1 / 60f);
                play.Update(1 / 60f);
            }
            return done();
        });
    }

    [Fact]
    public void AGameGoesOnlineAndComesBack()
    {
        using var accounts = new AccountFolder(Path.Combine(_folder, "accounts"));
        using var login = new LoginServer(accounts, LoginServer.LoadCertificate(Path.Combine(_folder, "login.pfx")), new LoginOptions
        {
            Port = 0, BindAddress = "127.0.0.1", ProtocolId = _game.ProtocolId, TokenKey = _key,
        });
        login.Start();
        _server.Net.NameOf = login.NameOf;
        // Signing in and playing usually have the same number for their ports. Here they are whatever was free.
        var memory = Path.Combine(_folder, "server.json");
        var address = new ServerAddress("127.0.0.1", login.Port, login.Code);
        var (play, way, host) = Begin(address, memory);
        Redirect(way);
        var button = play.Scene.Find("play")!.Get<Rose.Scenes.Button>()!;
        Assert.True(button.Usable);
        play.Scene.GoOnline("Anna");
        Assert.Equal(ConnectionState.Connecting, play.Scene.Connection);
        Assert.False(button.Usable);
        Assert.True(Until(play, () => play.Scene.Me?.Object is not null), way.Problem);
        Assert.Equal(("inn", "Anna", ConnectionState.Online), (play.Scene.Name, play.Scene.Me!.Name, play.Scene.Connection));

        Anna().Progress.Set("gold", 12);

        play.Scene.GoOffline();
        Assert.True(Until(play, () => play.Scene.Connection == ConnectionState.Offline));
        Assert.Equal(("title", ""), (play.Scene.Name, play.Scene.ConnectionProblem));
        Assert.True(Until(play, () => _server.PlayerCount == 0));

        // The next day the computer still knows who it is.
        play.Scene.GoOnline();
        Assert.True(Until(play, () => play.Scene.Me?.Object is not null), way.Problem);
        Assert.Equal("Anna", play.Scene.Me!.Name);
        Assert.Single(accounts.All());
        Assert.Equal(12, Anna().Progress.Get("gold", 0));

        // A sister at the same computer, in her own name, and Anna again after her.
        Rejoin("Bella");
        Assert.Equal("Bella", play.Scene.Me!.Name);
        Assert.Equal("Bella", play.Scene.LastPlayerName);
        Rejoin("anna");
        Assert.Equal("Anna", play.Scene.Me!.Name);
        Assert.Equal(2, accounts.All().Count());

        // Somebody else, with a name and password of their own, then wrongly.
        var (other, otherWay, _) = Begin(address, null);
        Redirect(otherWay);
        other.Scene.GoOnline("Anna", "not her password");
        Assert.True(Until(other, () => other.Scene.ConnectionProblem.Length > 0));
        Assert.Equal("Wrong name or password", other.Scene.ConnectionProblem);

        _server.Net.Stop();
        Assert.True(Until(other, () => { play.FixedUpdate(1 / 60f); return play.Scene.Connection == ConnectionState.Offline; }));
        Assert.Equal("title", play.Scene.Name);
        Assert.NotEmpty(play.Scene.ConnectionProblem);
        way.Dispose();

        Rose.Scenes.Player Anna() => _zone.Scene.Players.Single(p => p.Name == "Anna");
        void Rejoin(string name)
        {
            play.Scene.GoOffline();
            Assert.True(Until(play, () => play.Scene.Connection == ConnectionState.Offline && _server.PlayerCount == 0));
            play.Scene.GoOnline(name);
            Assert.True(Until(play, () => play.Scene.Me?.Object is not null), way.Problem);
        }
        void Redirect(OnlineConnection way) => way.Port = _server.Net.Port;
    }

    [Fact]
    public void EveryRoomIsAGameOfItsOwn()
    {
        // With buttons and text boxes, as a title screen has them.
        var host = new SceneHost(_data, new Input());
        var title = new Scene(host) { Name = "title" };
        title.Add("any").Add(new Rose.Scenes.Button { Does = ButtonAction.GoOnline });
        title.Add("make").Add(new Rose.Scenes.Button { Does = ButtonAction.MakeRoom });
        title.Add("join").Add(new Rose.Scenes.Button { Does = ButtonAction.JoinRoom });
        title.Add("code").Add(new TextBox { Holds = TextBoxUse.RoomCode });
        title.Add("shown").Add(new ScreenText { Text = "Room {Room}" });
        File.WriteAllText(Path.Combine(_folder, "Scenes", "title.scene"), SceneFile.Write(title));
        _project.RoomSize = 2;
        var game = new OnlineGame(_folder, _project, scripts: 1);
        using var server = (LobbyServer<SceneInput>)game.CreateLobby(new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", ProtocolId = game.ProtocolId, TokenKey = _key }, new LobbyOptions { RoomSize = 2 }, _data);
        server.Start();
        using var authority = new ConnectTokenAuthority(_key, game.ProtocolId);
        var ways = new List<OnlineConnection>();
        var all = new List<ScenePlayer>();

        var (anna, ben, carl, dora) = (Press("make"), Press("any"), Press("any"), Press("join", "nonsense"));
        Assert.True(Wait(() => all.Take(3).All(p => p.Scene.Me?.Object is not null) && carl.Scene.Players.Count == 2));
        Assert.Equal((1, 2, 2), (anna.Scene.Players.Count, ben.Scene.Players.Count, server.RoomCount));
        Assert.Equal("No room has that code", dora.Scene.ConnectionProblem);

        var code = anna.Scene.Room;
        Assert.Equal((5, $"Room {code}"), (code.Length, anna.Scene.Fill("Room {Room}")));
        Assert.Equal(ben.Scene.Room, carl.Scene.Room);
        Use(dora, "join", code.ToLowerInvariant());
        Assert.True(Wait(() => dora.Scene.Me?.Object is not null && anna.Scene.Players.Count == 2));
        // What one room does, the other does not see.
        anna.Scene.Find("keeper")!.Get<Innkeeper>()!.TellServer("close");
        Assert.True(Wait(() => dora.Scene.Find("keeper") is null));
        Assert.NotNull(ben.Scene.Find("keeper"));

        var erin = Press("join", code);
        Assert.True(Wait(() => erin.Scene.ConnectionProblem.Length > 0));
        Assert.Equal(("That room is full", "title", ConnectionState.Offline), (erin.Scene.ConnectionProblem, erin.Scene.Name, erin.Scene.Connection));
        Assert.Equal("", erin.Scene.Room);
        foreach (var w in ways) w.Dispose();

        ScenePlayer Press(string button, string typed = "")
        {
            var own = game.HostWithoutWindow(_data);
            var way = new OnlineConnection(game, own, OnlineConnection.WithToken("127.0.0.1", server.Net.Port, () => authority.Issue(++_account, TimeSpan.FromMinutes(1))));
            own.Connection = way;
            ways.Add(way);
            var play = new ScenePlayer(game.Open(own, "title"), n => game.Open(own, n), e => throw new Xunit.Sdk.XunitException(e));
            all.Add(play);
            play.FixedUpdate(1 / 60f);
            Use(play, button, typed);
            return play;
        }

        // The buttons are all in one place here, so only the wanted one is there when the mouse comes.
        void Use(ScenePlayer play, string button, string typed)
        {
            play.Scene.Find("code")!.Get<TextBox>()!.Text = typed;
            foreach (var o in play.Scene.Objects.Where(o => o.Get<ScreenItem>() is not null && o.Name != "code")) o.Position.X = o.Name == button ? 0 : 5000;
            play.Scene.Find("code")!.Position.Y = -200;
            var input = play.Scene.Host.Input;
            var at = play.Scene.Find(button)!.Get<ScreenItem>()!.Place().Middle;
            input.SetPointer(new Vector2(at.X, play.Scene.Host.ViewSize.Y - at.Y));
            input.SetMouseButton(MouseButton.Left, true);
            play.Update(1 / 60f);
            input.SetMouseButton(MouseButton.Left, false);
            play.Update(1 / 60f);
        }

        bool Wait(Func<bool> done)
        {
            for (var i = 0; i < 600 && !done(); i++)
            {
                server.Tick(new Time(1f / 30, 0, 0, _tick / 30.0, _tick, ++_tick));
                foreach (var p in all)
                    for (var n = 0; n < 2; n++)
                    {
                        p.FixedUpdate(1 / 60f);
                        p.Update(1 / 60f);
                    }
                Thread.Sleep(2);
            }
            return done();
        }
    }

    [Fact]
    public void AnotherBuildOfTheGameIsRefused()
    {
        var other = Join(game: new OnlineGame(_folder, _project, scripts: 2));
        Assert.True(Until(() => other.Client.Net.DisconnectReason.Length > 0));
        Assert.False(other.Client.IsIn);
    }
}
