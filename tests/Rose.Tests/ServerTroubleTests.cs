using System.Numerics;
using Rose.Data;
using Rose.Multiplayer;
using Rose.Net;
using Rose.Scenes;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

[DataAsset]
internal sealed partial class PurseSave : DataAsset
{
    public int Gold;
}

/// <summary>What one player, one mistake or one bad moment could do to everybody on a server, and to those who come back to it.</summary>
[Collection("network")]
public sealed class ServerTroubleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-trouble-").FullName;
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly List<IDisposable> _open = new();
    private uint _tick;

    public void Dispose()
    {
        for (var i = _open.Count - 1; i >= 0; i--) _open[i].Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private T Open<T>(T what) where T : IDisposable
    {
        _open.Add(what);
        return what;
    }

    private NetServerOptions Options => new() { Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key, OneSessionPerAccount = true };

    // ---- players who never chose a password ----

    private (AccountFolder Accounts, LoginServer Login) Accounts(OnlineGame game)
    {
        var accounts = Open(new AccountFolder(Path.Combine(_folder, "accounts")));
        var login = Open(new LoginServer(accounts, LoginServer.LoadCertificate(Path.Combine(_folder, "login.pfx")), new LoginOptions
        {
            Port = 0, BindAddress = "127.0.0.1", ProtocolId = game.ProtocolId, TokenKey = _key,
        }));
        login.Start();
        return (accounts, login);
    }

    private OnlineGame Game()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        return new OnlineGame(_folder, new GameProject { Name = "Inn", StartScene = "inn" }, scripts: 1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Anna")]
    public async Task WhoHasNoPasswordIsStillThemselvesAfterALongTime(string name)
    {
        var game = Game();
        var (accounts, login) = Accounts(game);
        var address = new ServerAddress("127.0.0.1", login.Port, login.Code);
        var memory = Path.Combine(_folder, "server.json");
        Assert.Equal("", (await new SignIn(game, address, memory).Ask(name, "")).Problem);
        var was = Assert.Single(accounts.All());

        Assert.True(accounts.Change(was.Name, a => a with { Sessions = [] }));
        var signIn = new SignIn(game, address, memory);
        Assert.Equal(was.Name, signIn.LastName);
        Assert.Equal("", (await signIn.Ask(name, "")).Problem);
        Assert.Equal(was.Id, Assert.Single(accounts.All()).Id);

        // Once more, without the way back that only a new version keeps.
        Assert.True(accounts.Change(was.Name, a => a with { Sessions = [], Password = Rose.Server.Passwords.Hash("given by the server's owner") }));
        Assert.Contains("sign in again", (await new SignIn(game, address, memory).Ask(name, "")).Problem);
        Assert.Equal(was.Id, Assert.Single(accounts.All()).Id);
        Assert.Equal("", (await new SignIn(game, address, memory).Ask(was.Name, "given by the server's owner")).Problem);

        // If the account is gone, there is nothing to lose.
        Assert.True(accounts.Remove(was.Name));
        Assert.Equal("", (await new SignIn(game, address, memory).Ask(name, "")).Problem);
        Assert.NotEqual(was.Id, Assert.Single(accounts.All()).Id);
    }

    // ---- one player against all others ----

    private bool Until(IZoneHost host, Func<bool> done, params NetClient[] clients)
    {
        for (var i = 0; i < 1500 && !done(); i++)
        {
            var time = new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick);
            if (host is LobbyServer<PlayerInput> lobby) lobby.Tick(time);
            else ((ZoneServer<PlayerInput>)host).Tick(time);
            foreach (var c in clients) c.Poll();
            Thread.Sleep(2);
        }
        return done();
    }

    private NetClient Connect(IZoneHost host, ConnectToken token)
    {
        var client = Open(new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(), new NetClientOptions { ProtocolId = SandboxZone.ProtocolId }));
        client.Connect("127.0.0.1", host.Net.Port, token);
        return client;
    }

    private ConnectToken Token(ulong account)
    {
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        return authority.Issue(account, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void NobodyMakesRoomsOverAndOver()
    {
        var server = Open(SandboxZone.CreateLobby(Options, new LobbyOptions { NewRoomsPerMinute = 2 }, orbiters: 4));
        server.Start();
        var net = Connect(server, Token(1));
        var client = new LobbyClient(net);
        var refused = new List<RoomRefusal>();
        client.Refused += refused.Add;
        Assert.True(Until(server, () => client.IsOpen, net));
        for (var i = 0; i < 2; i++)
        {
            client.Create(default);
            Assert.True(Until(server, () => client.Room is not null, net));
            client.Leave();
            Assert.True(Until(server, () => client.Room is null && server.RoomCount == 0, net));
        }
        client.Create(default);
        Assert.True(Until(server, () => refused.Count > 0, net));
        Assert.Equal([RoomRefusal.TooManyTries], refused);
        Assert.Equal(0, server.RoomCount);

        // Which is no concern of anybody else.
        var otherNet = Connect(server, Token(2));
        var other = new LobbyClient(otherNet);
        Assert.True(Until(server, () => other.IsOpen, net, otherNet));
        other.Create(default);
        Assert.True(Until(server, () => other.Room is not null, net, otherNet));
    }

    [Fact]
    public void KnockingWithoutComingInKeepsNobodyOut()
    {
        var zone = Open(SandboxZone.Create(Options with { MaxClients = 4 }, 4));
        zone.Start();
        // They open a connection and never say who they are, because nothing of theirs is polled again.
        for (var i = 0; i < 12; i++) Connect(zone, Token(1));
        Assert.True(Until(zone, () => zone.Net.Refused == 12 - ConnectionAdmission.MostPendingEach));
        Assert.Equal(0, zone.PlayerCount);
        var client = Connect(zone, Token(2));
        Assert.True(Until(zone, () => client.State == NetClientState.Connected, client), client.DisconnectReason);
    }

    [Fact]
    public void ThereAreNeverMorePlayersThanPlaces()
    {
        var zone = Open(SandboxZone.Create(Options with { MaxClients = 2 }, 4));
        zone.Start();
        var clients = Enumerable.Range(1, 4).Select(i => Connect(zone, Token((ulong)i))).ToArray();
        Assert.True(Until(zone, () => clients.All(c => c.State is NetClientState.Connected or NetClientState.Disconnected), clients));
        Assert.Equal(2, zone.PlayerCount);
        Assert.All(clients.Where(c => c.State == NetClientState.Disconnected), c => Assert.Equal(NetRefusal.ServerFull, c.Refusal));
    }

    // ---- saving ----

    /// <summary>Its author made a mistake: it can't save the player with account 2.</summary>
    private sealed class Purses : IZoneRules<PlayerInput>, IRemembersPlayers<PurseSave>
    {
        public World World { get; } = new();
        public bool Ended;
        public void Attach(IZoneNet net) { }
        public void Init() { }
        public void Tick(in Time time) { }
        public void Shutdown()
        {
            Ended = true;
            throw new InvalidOperationException("another mistake");
        }
        public Entity SpawnPlayer(NetConnection connection) => World.Create();
        public void DespawnPlayer(NetConnection connection, Entity player) => World.Destroy(player);
        public void ApplyInput(NetConnection connection, Entity player, in PlayerInput input, in Time time) { }
        public void LoadPlayer(NetConnection connection, Entity player, PurseSave save) { }
        public void SavePlayer(NetConnection connection, Entity player, PurseSave save) =>
            save.Gold = connection.AccountId == 2 ? throw new InvalidOperationException("a mistake") : 7;
    }

    [Fact]
    public void AMistakeWithOnePlayerCostsNobodyElseTheirProgress()
    {
        var rules = new Purses();
        var zone = new ZoneServer<PlayerInput>(rules, SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), Options);
        var store = new PlayerFolder(Path.Combine(_folder, "saves"));
        zone.RememberPlayers(store);
        zone.Start();
        var clients = new ulong[] { 1, 2, 3 }.Select(a => Connect(zone, Token(a))).ToArray();
        Assert.True(Until(zone, () => zone.PlayerCount == 3, clients));
        Assert.Equal("another mistake", Assert.Throws<InvalidOperationException>(zone.Shutdown).Message);
        Assert.True(rules.Ended);
        Assert.False(zone.Net.IsRunning);
        Assert.Contains("7", store.Load(1));
        Assert.Null(store.Load(2));
        Assert.Contains("7", store.Load(3));
        zone.Dispose(); // has nothing left to do
    }

    [Fact]
    public void WhatFailedHalfWayDoesNotComeBackLater()
    {
        var folder = Path.Combine(_folder, "saves");
        var store = new PlayerFolder(folder);
        // As a save leaves it that wrote this and then nothing else, on a disk that was full for a moment.
        File.WriteAllText(Path.Combine(folder, "together.json"), "{ \"5\": \"old\", \"6\": \"old\" }");
        store.Save(new Dictionary<ulong, string> { [5] = "new" });
        store = new PlayerFolder(folder);
        Assert.Equal(("new", "old"), (store.Load(5), store.Load(6)));
    }

    [Fact]
    public void WhoIsDeletedByAnotherProgramIsNotSavedAgain()
    {
        var folder = Path.Combine(_folder, "saves");
        var server = new PlayerFolder(folder);
        server.Save(new Dictionary<ulong, string> { [5] = "old", [6] = "old" });
        new PlayerFolder(folder).Delete(5);
        server.Save(new Dictionary<ulong, string> { [5] = "new", [6] = "new" });
        Assert.Equal("new", server.Load(6));
        Assert.Null(server.Load(5));
        Assert.Single(Directory.GetFiles(folder, "*.json"));
    }

    [Fact]
    public void AnAccountThatWasDeletedDoesNotGetInWithAnOlderToken()
    {
        var zone = Open(SandboxZone.Create(Options, 4));
        zone.Start();
        var token = Token(5);
        zone.Forget(5);
        var client = Connect(zone, token);
        Assert.True(Until(zone, () => client.State == NetClientState.Disconnected, client));
        Assert.Equal(NetRefusal.Kicked, client.Refusal);
        Assert.Equal(0, zone.PlayerCount);
    }
}
