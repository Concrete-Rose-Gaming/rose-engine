using System.Numerics;
using Rose.Data;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>What a player has is there again on the next visit, whatever goes wrong in between.</summary>
[Collection("network")]
public sealed class PlayerSaveTests : IDisposable
{
    /// <summary>Counts what is asked of it, and can be out of order.</summary>
    private sealed class TestStore : IPlayerStore
    {
        public readonly Dictionary<ulong, string> Players = new();
        public readonly List<ulong[]> Saves = new();
        public volatile bool Broken;
        public string? Load(ulong account) { Check(); lock (Players) return Players.GetValueOrDefault(account); }
        public void Save(IReadOnlyDictionary<ulong, string> players)
        {
            Check();
            lock (Players)
            {
                foreach (var (a, t) in players) Players[a] = t;
                Saves.Add(players.Keys.Order().ToArray());
            }
        }
        public void Delete(ulong account) { Check(); lock (Players) Players.Remove(account); }
        public void Dispose() { }
        private void Check() { if (Broken) throw new IOException("the disk is on fire"); }
        public string? Peek(ulong account) { lock (Players) return Players.GetValueOrDefault(account); }
    }

    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly TestStore _store = new();
    private readonly List<NetClient> _clients = new();
    private IZoneHost? _host;
    private uint _tick;

    public void Dispose()
    {
        _store.Broken = false;
        foreach (var c in _clients) c.Dispose();
        _host?.Dispose();
    }

    private NetServerOptions Options => new() { Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key, OneSessionPerAccount = true };

    private ZoneServer<PlayerInput> StartZone()
    {
        _host?.Dispose();
        var zone = SandboxZone.Create(Options, 4);
        _host = zone;
        zone.RememberPlayers(_store);
        zone.Start();
        return zone;
    }

    private NetClient Connect(ulong account)
    {
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        var client = new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(), new NetClientOptions { ProtocolId = SandboxZone.ProtocolId });
        _clients.Add(client);
        client.Connect("127.0.0.1", _host!.Net.Port, authority.Issue(account, TimeSpan.FromMinutes(1)));
        return client;
    }

    private bool Until(Func<bool> done, int tries = 2000)
    {
        for (var i = 0; i < tries && !done(); i++)
        {
            var time = new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick);
            if (_host is ZoneServer<PlayerInput> zone) zone.Tick(time);
            else ((LobbyServer<PlayerInput>)_host!).Tick(time);
            foreach (var c in _clients) c.Poll();
            Thread.Sleep(1);
        }
        return done();
    }

    private static Vector2 PlaceOf(ZoneServer<PlayerInput> zone, ulong account)
    {
        var c = zone.Net.Connections.Single(c => c.AccountId == account);
        Assert.True(zone.TryGetPlayer(c, out var player));
        return zone.World.Get<Transform2D>(player).Position;
    }

    private static void Put(ZoneServer<PlayerInput> zone, ulong account, Vector2 place)
    {
        zone.TryGetPlayer(zone.Net.Connections.Single(c => c.AccountId == account), out var player);
        zone.World.Get<Transform2D>(player).Position = place;
    }

    private static readonly Vector2 Corner = SandboxZone.SpawnPoint(1) + new Vector2(20, 10);

    [Fact]
    public void APlayerIsWhereTheyLeftWhenTheyComeBack()
    {
        var zone = StartZone();
        var client = Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        Assert.Equal(SandboxZone.SpawnPoint(1), PlaceOf(zone, 5));
        Put(zone, 5, Corner);
        client.Disconnect();
        Assert.True(Until(() => zone.PlayerCount == 0 && _store.Peek(5) is not null));

        Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        Assert.Equal(Corner, PlaceOf(zone, 5));

        // Another server altogether, after this one was stopped with the player still on it.
        Put(zone, 5, Corner + new Vector2(16, 0));
        zone = StartZone();
        Connect(5);
        Connect(6);
        Assert.True(Until(() => zone.PlayerCount == 2));
        Assert.Equal(Corner + new Vector2(16, 0), PlaceOf(zone, 5));
        AssertSaved(zone, 5, "\"Visits\": 3");
        AssertSaved(zone, 6, "\"Visits\": 1");
    }

    private void AssertSaved(ZoneServer<PlayerInput> zone, ulong account, string part)
    {
        ((IPlayerSaves)Zone(zone)).SaveNow(zone.Net.Connections.ToArray());
        Assert.True(Until(() => _store.Peek(account)?.Contains(part) == true), _store.Peek(account));
    }

    /// <summary>What <c>AttachSaves</c> gives a game's rules.</summary>
    private static object Zone(ZoneServer<PlayerInput> zone) =>
        typeof(ZoneServer<PlayerInput>).GetField("_zone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(zone)!;

    [Fact]
    public void PlayersSavedTogetherAreWrittenTogether()
    {
        var zone = StartZone();
        Connect(5);
        Connect(6);
        Connect(7);
        Assert.True(Until(() => zone.PlayerCount == 3));
        var pair = zone.Net.Connections.Where(c => c.AccountId is 5 or 7).ToArray();
        ((IPlayerSaves)Zone(zone)).SaveNow(pair);
        Assert.True(Until(() => _store.Saves.Count == 1));
        Assert.Equal([5ul, 7ul], _store.Saves[0]);
        // Nothing has changed, so nothing is written.
        ((IPlayerSaves)Zone(zone)).SaveNow(pair);
        Thread.Sleep(50);
        Assert.Single(_store.Saves);
    }

    [Fact]
    public void WhileTheStoreIsOutOfOrderNothingIsLostAndNobodyStartsOver()
    {
        var zone = StartZone();
        var client = Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        Put(zone, 5, Corner);
        _store.Broken = true;
        client.Disconnect();
        Assert.True(Until(() => zone.PlayerCount == 0));

        // Someone it can't look up is turned away.
        var stranger = Connect(6);
        Assert.True(Until(() => stranger.State == NetClientState.Disconnected && stranger.Refusal != NetRefusal.None, 6000));
        Assert.Equal(NetRefusal.PlayerNotLoaded, stranger.Refusal);
        // The one whose progress is still waiting to be written gets that.
        Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1, 6000));
        Assert.Equal(Corner, PlaceOf(zone, 5));

        _store.Broken = false;
        Assert.True(Until(() => _store.Peek(5) is not null, 6000));
    }

    [Fact]
    public void ASaveFromAnotherBuildIsReadAsFarAsItGoes()
    {
        _store.Players[5] = $$"""{ "$type": "Sandbox.Sim.SandboxSave", "Hat": "red", "Visits": 7 }""";
        _store.Players[6] = "{ \"Visits\": \"many\" }";
        _store.Players[7] = "not json";
        var zone = StartZone();
        Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        AssertSaved(zone, 5, "\"Visits\": 8");

        // What can't be read is left as it is, and the player is not let in to write over it.
        foreach (var account in new ulong[] { 6, 7 })
        {
            var before = _store.Peek(account);
            var client = Connect(account);
            Assert.True(Until(() => client.Refusal == NetRefusal.PlayerNotLoaded));
            Assert.Equal(before, _store.Peek(account));
        }
        Assert.Equal(1, zone.PlayerCount);
    }

    [Fact]
    public void TheSecondOfTwoSessionsFindsWhatTheFirstLeft()
    {
        var zone = StartZone();
        Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        Put(zone, 5, Corner);
        var second = Connect(5);
        Assert.True(Until(() => second.State == NetClientState.Connected && zone.PlayerCount == 1));
        Assert.Equal(Corner, PlaceOf(zone, 5));
    }

    [Fact]
    public void ADeletedAccountLeavesNothingBehind()
    {
        var zone = StartZone();
        var client = Connect(5);
        Assert.True(Until(() => zone.PlayerCount == 1));
        AssertSaved(zone, 5, "Visits");
        Put(zone, 5, Corner);
        zone.Forget(5);
        Assert.True(Until(() => zone.PlayerCount == 0 && client.State == NetClientState.Disconnected));
        Assert.True(Until(() => _store.Peek(5) is null));
        _host!.Dispose();
        Assert.Null(_store.Peek(5));
    }

    [Fact]
    public void RoomsRememberPlayersToo()
    {
        var lobby = SandboxZone.CreateLobby(Options, new LobbyOptions(), 4);
        _host = lobby;
        lobby.RememberPlayers(_store);
        lobby.Start();
        for (var visit = 1; visit <= 3; visit++)
        {
            var friend = new LobbyClient(Connect(5));
            Assert.True(Until(() => friend.IsOpen));
            friend.Create(PlayerName.From("Eddie"));
            Assert.True(Until(() => friend.Room is not null));
            friend.Start();
            Assert.True(Until(() => friend.Room!.Phase == RoomPhase.Playing));
            friend.Leave();
            Assert.True(Until(() => friend.Room is null && _store.Peek(5)?.Contains($"\"Visits\": {visit}") == true));
        }
    }

    [Fact]
    public void AFolderKeepsPlayersInFilesAndFinishesWhatACrashInterrupted()
    {
        var folder = Directory.CreateTempSubdirectory("rose-saves").FullName;
        try
        {
            using (var store = new PlayerFolder(folder))
            {
                Assert.Null(store.Load(5));
                store.Save(new Dictionary<ulong, string> { [5] = "{ \"Gold\": 1 }", [ulong.MaxValue] = "é" });
                Assert.Equal("é", store.Load(ulong.MaxValue));
                Assert.Equal(2, Directory.GetFiles(folder, "*.json").Length);
                store.Delete(ulong.MaxValue);
                store.Delete(9);
                Assert.Null(store.Load(ulong.MaxValue));
            }
            // Stopped after the first of two players was written.
            File.WriteAllText(Path.Combine(folder, "together.json"), "{ \"5\": \"{ \\\"Gold\\\": 0 }\", \"6\": \"{ \\\"Gold\\\": 1 }\" }");
            using (var store = new PlayerFolder(folder))
            {
                Assert.Equal("{ \"Gold\": 0 }", store.Load(5));
                Assert.Equal("{ \"Gold\": 1 }", store.Load(6));
                Assert.Equal(2, Directory.GetFiles(folder, "*.json").Length);
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
