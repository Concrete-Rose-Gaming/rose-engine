using System.Numerics;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>
/// The M3 gate on one machine: real UDP sockets on loopback, a Sandbox zone and two clients that
/// join with connect tokens, move with predicted input, see each other, wave and leave.
/// </summary>
[Collection("network")]
public sealed class ZoneTests : IDisposable
{
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly ZoneServer<PlayerInput> _zone;
    private readonly List<NetClient> _clients = new();
    private uint _tick;

    public ZoneTests() : this(48) { }

    private ZoneTests(int orbiters, LinkConditioner? serverLink = null)
    {
        // Everything, however crowded: these tests are about getting big snapshots across.
        var rules = new SandboxZone(orbiters) { Sight = new SightOptions { Near = 5000, Far = 5000, Most = 5000 } };
        _zone = new ZoneServer<PlayerInput>(rules, SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new NetServerOptions
        {
            Port = 0,
            BindAddress = "127.0.0.1",
            ProtocolId = SandboxZone.ProtocolId,
            TokenKey = _key,
            Conditioner = serverLink,
        });
        _zone.Start();
    }

    public void Dispose()
    {
        foreach (var c in _clients) c.Dispose();
        _zone.Dispose();
    }

    private ConnectToken Token(ulong account = 1, byte[]? key = null, TimeSpan? life = null, ulong protocol = SandboxZone.ProtocolId)
    {
        using var authority = new ConnectTokenAuthority(key ?? _key, protocol);
        return authority.Issue(account, life ?? TimeSpan.FromMinutes(1));
    }

    private NetClient NewClient(ReplicationSchema? schema = null, LinkConditioner? link = null, ulong protocol = SandboxZone.ProtocolId)
    {
        var c = new NetClient(schema ?? SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(),
            new NetClientOptions { ProtocolId = protocol, Conditioner = link });
        _clients.Add(c);
        return c;
    }

    private void Tick()
    {
        _zone.Tick(new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick));
        foreach (var c in _clients) c.Poll();
    }

    /// <summary>Run server ticks (with short real pauses for the sockets) until <paramref name="done"/> or time runs out.</summary>
    private bool Until(Func<bool> done, int timeoutMs = 5000, bool tick = true)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (done()) return true;
            if (tick) Tick();
            else
            {
                _zone.Net.Poll();
                foreach (var c in _clients) c.Poll();
            }
            Thread.Sleep(2);
        }
        return done();
    }

    private static Entity Mine(NetClient c)
    {
        foreach (var item in c.World.Query<LocallyOwned, Player>()) return item.Entity;
        return default;
    }

    private static int Players(NetClient c)
    {
        var n = 0;
        foreach (var _ in c.World.Query<Player>()) n++;
        return n;
    }

    [Fact]
    public void TwoPlayersJoinMoveSeeEachOtherWaveAndLeave()
    {
        var alice = NewClient();
        var bob = NewClient();
        alice.Connect("127.0.0.1", _zone.Net.Port, Token(100));
        bob.Connect("127.0.0.1", _zone.Net.Port, Token(200));
        Assert.True(Until(() => Players(alice) == 2 && Players(bob) == 2 && Mine(alice).IsValid && Mine(bob).IsValid),
            $"alice {alice.State} {alice.DisconnectReason}, bob {bob.State} {bob.DisconnectReason}");
        Assert.NotEqual(alice.ClientId, bob.ClientId);
        Assert.Equal(2, _zone.PlayerCount);
        Assert.Equal(_zone.World.NetEntityCount, alice.World.NetEntityCount);

        // Alice holds right for 20 ticks, predicting as she goes.
        var inputs = new InputSender<PlayerInput>();
        var aliceId = alice.World.GetNetId(Mine(alice));
        var start = alice.World.Get<Transform2D>(Mine(alice)).Place;
        var predicted = start;
        for (var i = 0; i < 20; i++)
        {
            var input = PlayerInput.From(new Vector2(1, 0));
            inputs.Push(input);
            predicted = PlayerMovement.Apply(SandboxMap.Map, predicted, input);
            alice.SendInputs(inputs);
            // Real clients tick at the server's pace; this loop runs far faster, so wait for each input to land.
            var queue = _zone.InputsOf(_zone.Net.Connections.Single(c => c.ClientId == alice.ClientId))!;
            Assert.True(Until(() => queue.Count > 0, tick: false));
            Tick();
        }
        uint processed = 0;
        alice.SnapshotApplied += (_, last) => processed = last;
        Assert.True(Until(() => processed == 20));
        // The server ended exactly where Alice predicted, and Bob sees her there.
        var serverAlice = _zone.World.Get<Transform2D>(_zone.World.TryGetEntity(aliceId, out var sa) ? sa : default).Place;
        Assert.Equal(predicted, serverAlice);
        Assert.Equal(start.Position.X + 20 * PlayerMovement.Settings.Speed * PlayerMovement.Step, serverAlice.Position.X, 3);
        Assert.True(Until(() => bob.World.TryGetEntity(aliceId, out var seen) && bob.World.Get<Transform2D>(seen).Place == predicted));
        Assert.False(bob.World.Has<LocallyOwned>(bob.World.TryGetEntity(aliceId, out var aliceOnBob) ? aliceOnBob : default));

        // Bob waves; both clients hear it, a second wave inside the cooldown is ignored.
        var heard = new List<(string Who, uint NetId)>();
        alice.Rpcs.On<Waved>((RpcSender s, in Waved w) => { Assert.True(s.IsServer); heard.Add(("alice", w.Who.Value)); });
        bob.Rpcs.On<Waved>((RpcSender _, in Waved w) => heard.Add(("bob", w.Who.Value)));
        bob.Send(new Wave());
        bob.Send(new Wave());
        var bobId = bob.World.GetNetId(Mine(bob)).Value;
        Assert.True(Until(() => heard.Count >= 2));
        for (var i = 0; i < 5; i++) Tick();
        Assert.Equal(2, heard.Count);
        Assert.All(heard, h => Assert.Equal(bobId, h.NetId));

        // Alice leaves; Bob sees her creature go.
        alice.Disconnect();
        Assert.True(Until(() => _zone.PlayerCount == 1 && Players(bob) == 1));
        Assert.False(bob.World.TryGetEntity(aliceId, out _));
        Assert.Equal(NetClientState.Disconnected, alice.State);
        Assert.Equal(0, alice.World.NetEntityCount);
    }

    [Fact]
    public void BadTokensWrongBuildsAndReusedTokensAreRefused()
    {
        var port = _zone.Net.Port;
        void Refused(NetClient c, NetRefusal reason)
        {
            Assert.True(Until(() => c.State == NetClientState.Disconnected, tick: false), $"{reason}: still {c.State}");
            Assert.Equal(reason, c.Refusal);
        }

        var forged = NewClient();
        forged.Connect("127.0.0.1", port, Token(key: ConnectTokenAuthority.NewSecretKey()));
        Refused(forged, NetRefusal.InvalidToken);

        var otherGame = NewClient(protocol: 7);
        otherGame.Connect("127.0.0.1", port, Token(protocol: 7));
        Refused(otherGame, NetRefusal.WrongProtocol);

        var oldBuild = NewClient(schema: new ReplicationSchema().Register<Transform2D>());
        oldBuild.Connect("127.0.0.1", port, Token());
        Refused(oldBuild, NetRefusal.BuildMismatch);

        var expired = NewClient();
        expired.Connect("127.0.0.1", port, Token(life: TimeSpan.FromMilliseconds(1)));
        Thread.Sleep(1100);
        Refused(expired, NetRefusal.TokenExpired);

        var token = Token(42);
        var first = NewClient();
        first.Connect("127.0.0.1", port, token);
        Assert.True(Until(() => first.State == NetClientState.Connected));
        // The same token from another socket holds the same keys, so it is the same player reconnecting:
        // the new session replaces the old one rather than both being in.
        var again = NewClient();
        again.Connect("127.0.0.1", port, token);
        Assert.True(Until(() => again.State == NetClientState.Connected && first.State == NetClientState.Disconnected));
        Assert.Equal(NetRefusal.TokenInUse, first.Refusal);
        Assert.True(Until(() => _zone.PlayerCount == 1 && _zone.Net.Connections.Count == 1));
        Assert.Equal(1, _zone.PlayerCount);
    }

    [Fact]
    public void ACrowdedZoneArrivesInFragmentsOverALossyLink()
    {
        using var crowded = new ZoneTests(1000, new LinkConditioner(loss: 0.1, seed: 3));
        var c = crowded.NewClient(link: new LinkConditioner(loss: 0.1, seed: 4));
        c.Connect("127.0.0.1", crowded._zone.Net.Port, crowded.Token());
        Assert.True(crowded.Until(() => c.World.NetEntityCount == crowded._zone.World.NetEntityCount && Mine(c).IsValid, 10_000),
            $"client sees {c.World.NetEntityCount} of {crowded._zone.World.NetEntityCount}, {c.State} {c.DisconnectReason}");
        // The first (full) snapshot is many packets; deltas keep coming despite 10% loss each way.
        var applied = c.SnapshotsApplied;
        Assert.True(crowded.Until(() => c.SnapshotsApplied >= applied + 20, 10_000));
        Assert.True(c.SnapshotsLost > 0 || c.FragmentsDiscarded > 0 || c.SnapshotsApplied < crowded._tick);
        // And the client's world matches what the server sent in the snapshot it applied last.
        var latest = c.Replicator.Latest!;
        for (var row = 0; row < latest.Count; row++)
        {
            Assert.True(c.World.TryGetEntity(latest.IdAt(row), out var e));
            Assert.True(latest.TryGet(latest.IdAt(row), out Transform2D sent));
            Assert.True(Transform2D.ReplicatedEquals(sent, c.World.Get<Transform2D>(e)));
        }
    }

    [Fact]
    public void AClientThatSendsGarbageIsDropped()
    {
        var c = NewClient();
        c.Connect("127.0.0.1", _zone.Net.Port, Token());
        Assert.True(Until(() => c.State == NetClientState.Connected && _zone.PlayerCount == 1));
        // A [ServerRpc] the server does not handle (it only handles Wave): a protocol violation.
        c.Send(new Rose.Tests.Sim.Chat { Channel = 1 });
        Assert.True(Until(() => c.State == NetClientState.Disconnected));
        Assert.Equal(NetRefusal.ProtocolViolation, c.Refusal);
        Assert.True(Until(() => _zone.PlayerCount == 0));
    }

    [Fact]
    public void TheDedicatedServerMovesByTheSameSettingsFileAsTheGame()
    {
        // Only the copy embedded in the simulation has a name; "new MovementSettings()" would not.
        Assert.Equal("Game/Settings/movement", PlayerMovement.Settings.AssetName);
    }
}
