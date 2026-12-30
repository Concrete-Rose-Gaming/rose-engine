using System.Numerics;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

public sealed class RoomCodeTests
{
    [Fact]
    public void CodesRoundTripHoweverTheyAreTyped()
    {
        for (var i = 0; i < 1000; i++)
        {
            var code = RoomCode.Random();
            Assert.True(code.IsValid);
            var text = code.ToString();
            Assert.Equal(RoomCode.Length, text.Length);
            Assert.True(RoomCode.TryParse(text, out var same));
            Assert.Equal(code, same);
            Assert.True(RoomCode.TryParse($" {text[..2].ToLowerInvariant()}-{text[2..]} ", out same));
            Assert.Equal(code, same);
        }
        Assert.Equal("BBBBB", new RoomCode(1).ToString());
        Assert.Equal("99999", new RoomCode(28 * 28 * 28 * 28 * 28).ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BCDF")]
    [InlineData("BCDFGH")]
    [InlineData("BCDF0")] // 0, O, 1, I and vowels are never used
    [InlineData("BCDFA")]
    [InlineData("BCDF\u00df")]
    public void BadCodesAreRejected(string? text) => Assert.False(RoomCode.TryParse(text, out _));

    [Fact]
    public void NamesFitAndAreSafeToPrint()
    {
        Assert.Equal("Eddie", PlayerName.From("  Eddie ").ToString());
        Assert.Equal("ab", PlayerName.From("a\n\u001b\u202eb").ToString());
        Assert.Equal(16, PlayerName.From(new string('x', 50)).ToString().Length);
        Assert.Equal("ééééééé", PlayerName.From("ééééééé€").ToString()); // 17 bytes: the last character is dropped whole, not split
        Assert.True(PlayerName.From(null).IsEmpty);
        // Raw bytes off the wire, invalid UTF-8 and control characters included, come out clean.
        Assert.True(PlayerName.FromWire(ulong.MaxValue, ulong.MaxValue).IsEmpty);
        Assert.Equal("A", PlayerName.FromWire(0x410A, 0).ToString());
    }
}

/// <summary>Real clients over loopback UDP making, joining, starting and leaving rooms.</summary>
[Collection("network")]
public sealed class LobbyTests : IDisposable
{
    private sealed class Friend(NetClient net) : IDisposable
    {
        public NetClient Net { get; } = net;
        public LobbyClient Lobby { get; } = new(net);
        public List<RoomRefusal> Refusals { get; } = new();
        public int Waves;
        public int Players
        {
            get
            {
                var n = 0;
                foreach (var _ in Net.World.Query<Player>()) n++;
                return n;
            }
        }
        public Entity Mine
        {
            get
            {
                foreach (var item in Net.World.Query<LocallyOwned, Player>()) return item.Entity;
                return default;
            }
        }
        public string Names => string.Join(",", Lobby.Room?.Players.Select(p => p.Name) ?? []);
        public void Dispose() => Net.Dispose();
    }

    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly LobbyServer<PlayerInput> _server;
    private readonly List<Friend> _friends = new();
    private uint _tick;

    public LobbyTests()
    {
        _server = SandboxZone.CreateLobby(new NetServerOptions
        {
            Port = 0,
            BindAddress = "127.0.0.1",
            ProtocolId = SandboxZone.ProtocolId,
            TokenKey = _key,
        }, new LobbyOptions { MaxRooms = 2, RoomSize = 2, WrongCodesPerMinute = 3 }, orbiters: 4);
        _server.Start();
    }

    public void Dispose()
    {
        foreach (var f in _friends) f.Dispose();
        _server.Dispose();
    }

    private void Tick()
    {
        _server.Tick(new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick));
        foreach (var f in _friends) f.Net.Poll();
    }

    private bool Until(Func<bool> done, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (done()) return true;
            Tick();
            Thread.Sleep(2);
        }
        return done();
    }

    /// <summary>Long enough on loopback for anything already sent to arrive.</summary>
    private void Settle()
    {
        for (var i = 0; i < 25; i++) { Tick(); Thread.Sleep(2); }
    }

    private Friend Connect(ulong account)
    {
        var f = new Friend(new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(),
            new NetClientOptions { ProtocolId = SandboxZone.ProtocolId }));
        f.Lobby.Refused += f.Refusals.Add;
        f.Net.Rpcs.On<Waved>((RpcSender _, in Waved _) => f.Waves++);
        _friends.Add(f);
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        f.Net.Connect("127.0.0.1", _server.Net.Port, authority.Issue(account, TimeSpan.FromMinutes(1)));
        Assert.True(Until(() => f.Lobby.IsOpen), f.Net.DisconnectReason);
        return f;
    }

    private Friend Create(ulong account, string name)
    {
        var f = Connect(account);
        f.Lobby.Create(PlayerName.From(name));
        Assert.True(Until(() => f.Lobby.Room is not null));
        return f;
    }

    private Friend Join(ulong account, string name, RoomCode code)
    {
        var f = Connect(account);
        f.Lobby.Join(code, PlayerName.From(name));
        Assert.True(Until(() => f.Lobby.Room is not null));
        return f;
    }

    private void Refused(Friend f, RoomRefusal reason)
    {
        Assert.True(Until(() => f.Refusals.Count > 0), $"expected {reason}");
        Assert.Equal([reason], f.Refusals);
        f.Refusals.Clear();
        Assert.Equal(NetClientState.Connected, f.Net.State);
    }

    [Fact]
    public void FriendsMeetByCodeAndTheLeaderStartsTheGame()
    {
        var alice = Create(1, "Alice");
        Assert.Equal(1, _server.RoomCount);
        Assert.True(alice.Lobby.IsLeader);
        Assert.Equal(RoomPhase.Waiting, alice.Lobby.Room!.Phase);

        var bob = Join(2, "", alice.Lobby.Room.Code);
        Assert.True(Until(() => alice.Lobby.Room!.Players.Count == 2));
        Assert.Equal($"Alice,Player {bob.Net.ClientId}", alice.Names);
        Assert.Equal(alice.Names, bob.Names);
        Assert.False(bob.Lobby.IsLeader);

        // Nothing runs until the leader says so, and early game messages are ignored rather than punished.
        bob.Net.Send(new Wave());
        bob.Lobby.Start();
        Refused(bob, RoomRefusal.NotLeader);
        Assert.Equal(0, bob.Net.World.NetEntityCount);
        Assert.Null(_server.RulesOf(alice.Lobby.Room!.Code));

        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 2 && bob.Players == 2 && alice.Mine.IsValid && bob.Mine.IsValid));
        Assert.Equal(RoomPhase.Playing, bob.Lobby.Room!.Phase);

        // Input moves the player, in the room's own world.
        var start = alice.Net.World.Get<Transform2D>(alice.Mine).Position;
        var inputs = new InputSender<PlayerInput>();
        inputs.Push(PlayerInput.From(new Vector2(1, 0)));
        alice.Net.SendInputs(inputs);
        Assert.True(Until(() => alice.Net.World.Get<Transform2D>(alice.Mine).Position.X > start.X));
    }

    [Fact]
    public void RoomsDoNotSeeOrHearEachOther()
    {
        var alice = Create(1, "Alice");
        var bob = Join(2, "Bob", alice.Lobby.Room!.Code);
        var cleo = Create(3, "Cleo");
        Assert.NotEqual(alice.Lobby.Room.Code, cleo.Lobby.Room!.Code);
        alice.Lobby.Start();
        cleo.Lobby.Start();
        Assert.True(Until(() => alice.Players == 2 && bob.Players == 2 && cleo.Players == 1));

        alice.Net.Send(new Wave());
        Assert.True(Until(() => alice.Waves == 1 && bob.Waves == 1));
        cleo.Net.Send(new Wave());
        Assert.True(Until(() => cleo.Waves == 1));
        Settle();
        Assert.Equal((1, 1, 1), (alice.Waves, bob.Waves, cleo.Waves));
        Assert.Equal(1, cleo.Players);
    }

    [Fact]
    public void LateJoinersAndReturningFriendsUseTheSameCode()
    {
        var alice = Create(1, "Alice");
        var code = alice.Lobby.Room!.Code;
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 1));
        var bob = Join(2, "Bob", code);
        Assert.True(Until(() => alice.Players == 2 && bob.Players == 2));

        // The leader drops: Bob takes over, the game goes on, and Alice can come back.
        alice.Net.Disconnect();
        Assert.Null(alice.Lobby.Room);
        Assert.True(Until(() => bob.Lobby.IsLeader && bob.Players == 1));
        var again = Join(1, "Alice", code);
        Assert.True(Until(() => again.Players == 2 && again.Mine.IsValid));
        Assert.Equal("Bob,Alice", again.Names);
    }

    [Fact]
    public void LeavingClearsTheWorldAndTheLastOneOutClosesTheRoom()
    {
        var alice = Create(1, "Alice");
        var old = alice.Lobby.Room!.Code;
        var bob = Join(2, "Bob", old);
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 2 && bob.Players == 2));

        alice.Lobby.Leave();
        alice.Net.Send(new Wave()); // still in flight as she goes: harmless
        Assert.True(Until(() => alice.Lobby.Room is null && alice.Net.World.NetEntityCount == 0 && bob.Players == 1));
        Assert.Equal(NetClientState.Connected, alice.Net.State);

        // Same connection, second room: a fresh world with only her in it.
        alice.Lobby.Create(PlayerName.From("Alice"));
        Assert.True(Until(() => alice.Lobby.Room is not null));
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 1 && alice.Mine.IsValid));
        Assert.Equal(2, _server.RoomCount);

        bob.Lobby.Leave();
        Assert.True(Until(() => bob.Lobby.Room is null && _server.RoomCount == 1));
        bob.Lobby.Join(old, default);
        Refused(bob, RoomRefusal.NoSuchRoom);
    }

    [Fact]
    public void FullRoomsFullServersAndSecondRoomsAreRefused()
    {
        var alice = Create(1, "Alice");
        Join(2, "Bob", alice.Lobby.Room!.Code);
        var cleo = Connect(3);
        cleo.Lobby.Join(alice.Lobby.Room.Code, default);
        Refused(cleo, RoomRefusal.RoomFull);
        alice.Lobby.Create(default);
        Refused(alice, RoomRefusal.AlreadyInRoom);
        cleo.Lobby.Create(default);
        Assert.True(Until(() => cleo.Lobby.Room is not null));
        var dan = Connect(4);
        dan.Lobby.Create(default);
        Refused(dan, RoomRefusal.TooManyRooms);
    }

    [Fact]
    public void AnybodyFindsAnOpenRoomAndNobodyAClosedOne()
    {
        var alice = Create(1, "Alice"); // closed
        var bob = Connect(2);
        bob.Lobby.JoinAny(PlayerName.From("Bob"));
        Assert.True(Until(() => bob.Lobby.Room is not null));
        Assert.Equal(("Bob", true, 2), (bob.Names, bob.Lobby.Room!.Open, bob.Lobby.Room.Size));

        var cleo = Connect(3);
        IReadOnlyList<OpenRoomInfo>? listed = null;
        cleo.Lobby.RoomsListed += rooms => listed = rooms;
        cleo.Lobby.AskForRooms();
        Assert.True(Until(() => listed is not null));
        Assert.Equal([new OpenRoomInfo(bob.Lobby.Room.Code, RoomPhase.Waiting, "Bob", 1, 2)], listed);

        // With Bob rather than in a room of her own. Then his is full, and there is no space for a third.
        cleo.Lobby.JoinAny(PlayerName.From("Cleo"));
        Assert.True(Until(() => bob.Names == "Bob,Cleo" && cleo.Names == "Bob,Cleo"));
        var dan = Connect(4);
        dan.Lobby.JoinAny(default);
        Refused(dan, RoomRefusal.TooManyRooms);
        dan.Lobby.AskForRooms();
        listed = null;
        dan.Lobby.RoomsListed += rooms => listed = rooms;
        Assert.True(Until(() => listed is not null));
        Assert.Empty(listed!);

        // Until Alice opens hers.
        alice.Lobby.SetOpen(true);
        Assert.True(Until(() => alice.Lobby.Room!.Open));
        dan.Lobby.JoinAny(PlayerName.From("Dan"));
        Assert.True(Until(() => alice.Names == "Alice,Dan"));
        dan.Lobby.SetOpen(false);
        Refused(dan, RoomRefusal.NotLeader);
    }

    [Fact]
    public void WhoTheLeaderRemovesStaysOut()
    {
        var alice = Connect(1);
        alice.Lobby.Create(PlayerName.From("Alice"), open: true, size: 200); // more than the server allows
        Assert.True(Until(() => alice.Lobby.Room is not null));
        Assert.Equal(2, alice.Lobby.Room!.Size);
        var bob = Join(2, "Bob", alice.Lobby.Room.Code);
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 2 && bob.Players == 2));

        bob.Lobby.Remove(alice.Net.ClientId);
        Refused(bob, RoomRefusal.NotLeader);
        alice.Lobby.Remove(bob.Net.ClientId);
        Refused(bob, RoomRefusal.Removed);
        Assert.Null(bob.Lobby.Room);
        Assert.True(Until(() => alice.Players == 1 && bob.Net.World.NetEntityCount == 0));

        // Not with the code, and not by chance: he gets a room of his own.
        bob.Lobby.Join(alice.Lobby.Room.Code, default);
        Refused(bob, RoomRefusal.Removed);
        bob.Lobby.JoinAny(PlayerName.From("Bob"));
        Assert.True(Until(() => bob.Lobby.Room is not null));
        Assert.NotEqual(alice.Lobby.Room.Code, bob.Lobby.Room!.Code);
    }

    [Fact]
    public void ASmallerRoomIsFullSooner()
    {
        var alice = Connect(1);
        alice.Lobby.Create(PlayerName.From("Alice"), size: 1);
        Assert.True(Until(() => alice.Lobby.Room is { Size: 1, Open: false }));
        var bob = Connect(2);
        bob.Lobby.Join(alice.Lobby.Room!.Code, default);
        Refused(bob, RoomRefusal.RoomFull);
    }

    [Fact]
    public void TheTrafficIsCountedByWhatItIs()
    {
        var alice = Connect(1);
        alice.Lobby.Create(PlayerName.From("Alice"));
        Assert.True(Until(() => alice.Lobby.Room is not null));
        Assert.Empty(alice.Net.Traffic.Totals); // not until somebody wants to know
        alice.Net.Traffic.IsOn = true;
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 1));
        alice.Net.Send(new Wave());
        Assert.True(Until(() => alice.Waves == 1));

        var totals = alice.Net.Traffic.Totals;
        Assert.Equal(1, totals[new NetTraffic.Kind(Name<Wave>(), true, true)].Count);
        Assert.Equal(1, totals[new NetTraffic.Kind(Name<Waved>(), true, false)].Count);
        Assert.Contains(alice.Net.Traffic.Recent, m => m.Kind.Name == Name<Waved>() && m.Bytes > 0);
        // Everything that is there was sent whole at least once, and where things are more often than that.
        var places = totals.Single(t => t.Key.Name.EndsWith("Transform2D", StringComparison.Ordinal));
        Assert.True(places.Value.Count > alice.Net.World.NetEntityCount);
        Assert.True(totals[NetTraffic.Ids].Bits > 0);

        // Never more than came in all.
        Assert.True(totals.Where(t => !t.Key.IsOut).Sum(t => t.Value.Bits) / 8 < alice.Net.BytesReceived);
        static string Name<T>() where T : unmanaged, IRpcMessage<T> => T.RpcName;
    }

    [Fact]
    public void ABadConnectionCanBeTurnedOnAndOffWhileConnected()
    {
        var alice = Create(1, "Alice");
        alice.Lobby.Start();
        Assert.True(Until(() => alice.Players == 1));
        alice.Net.Conditioner.Loss = 1; // not one confirmation arrives any more
        var before = alice.Net.SnapshotsApplied;
        Settle();
        Assert.True(alice.Net.Conditioner.Dropped > 0);
        Assert.True(alice.Net.SnapshotsApplied > before); // what comes in is not touched
        alice.Net.Conditioner.Loss = 0;
        var dropped = alice.Net.Conditioner.Dropped;
        Settle();
        Assert.Equal(dropped, alice.Net.Conditioner.Dropped);
    }

    [Fact]
    public void GuessingCodesIsCutOffEvenAfterReconnecting()
    {
        var alice = Create(1, "Alice");
        var code = alice.Lobby.Room!.Code;
        var wrong = new RoomCode(code.Value == 1 ? 2u : 1u);
        var guesser = Connect(2);
        for (var i = 0; i < 3; i++)
        {
            guesser.Lobby.Join(wrong, default);
            Refused(guesser, RoomRefusal.NoSuchRoom);
        }
        guesser.Lobby.Join(code, default);
        Refused(guesser, RoomRefusal.TooManyTries);
        guesser.Net.Disconnect();
        guesser = Connect(2);
        guesser.Lobby.Join(code, default);
        Refused(guesser, RoomRefusal.TooManyTries);
        // Someone else's mistakes do not lock Bob out.
        Join(3, "Bob", code);
    }
}
