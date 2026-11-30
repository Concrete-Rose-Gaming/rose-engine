using System.Numerics;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>Bug hunt: the game-facing side of "two players in one zone". Each test fails on the current code.</summary>
[Collection("network")]
public sealed class BugHuntGameTests : IDisposable
{
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly ZoneServer<PlayerInput> _zone;
    private readonly List<NetClient> _clients = new();
    private uint _tick;

    public BugHuntGameTests()
    {
        _zone = SandboxZone.Create(new NetServerOptions
        {
            Port = 0,
            BindAddress = "127.0.0.1",
            ProtocolId = SandboxZone.ProtocolId,
            TokenKey = _key,
        }, orbiters: 8);
        _zone.Start();
    }

    public void Dispose()
    {
        foreach (var c in _clients) c.Dispose();
        _zone.Dispose();
    }

    private ConnectToken Token(ulong account = 1)
    {
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        return authority.Issue(account, TimeSpan.FromMinutes(1));
    }

    private NetClient NewClient()
    {
        var c = new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(),
            new NetClientOptions { ProtocolId = SandboxZone.ProtocolId });
        _clients.Add(c);
        return c;
    }

    private void Tick()
    {
        _zone.Tick(new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick));
        foreach (var c in _clients) c.Poll();
    }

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

    private (NetClient Client, NetConnection Connection, Entity ServerPlayer) Join(ulong account = 1)
    {
        var c = NewClient();
        c.Connect("127.0.0.1", _zone.Net.Port, Token(account));
        Assert.True(Until(() => c.State == NetClientState.Connected && Mine(c).IsValid), $"{c.State} {c.DisconnectReason}");
        var conn = _zone.Net.Connections.Single(x => x.ClientId == c.ClientId);
        Assert.True(_zone.TryGetPlayer(conn, out var player));
        return (c, conn, player);
    }

    /// <summary>
    /// Game code (or the listen host's F1 inspector, which edits the server world) removes the
    /// player's Transform2D. The next input makes SandboxZone.ApplyInput call World.Get and the
    /// whole zone tick throws: one bad entity takes the server down.
    /// </summary>
    [Fact]
    public void ZoneTickSurvivesAPlayerWithoutTransform()
    {
        var (client, conn, player) = Join();
        _zone.World.Remove<Transform2D>(player);
        var inputs = new InputSender<PlayerInput>();
        inputs.Push(PlayerInput.From(Vector2.UnitX));
        client.SendInputs(inputs);
        Assert.True(Until(() => _zone.InputsOf(conn)!.Count > 0, tick: false));
        var ex = Record.Exception(Tick);
        Assert.Null(ex); // fails: InvalidOperationException "... has no Transform2D"
    }

    /// <summary>
    /// Same for the wave cooldown: SandboxZone.OnWave does World.Get&lt;WaveCooldown&gt; inside
    /// NetServer.Poll, so a player without the component crashes the server on a client's Wave RPC.
    /// </summary>
    [Fact]
    public void WaveFromAPlayerWithoutCooldownDoesNotCrashTheServer()
    {
        var (client, _, player) = Join();
        _zone.World.Remove<WaveCooldown>(player);
        client.Send(new Wave());
        var ex = Record.Exception(() => Until(() => false, timeoutMs: 300));
        Assert.Null(ex); // fails: InvalidOperationException "... has no WaveCooldown" from Net.Poll
    }

    /// <summary>
    /// A client whose fixed tick runs faster than the zone (the dev host's default TickRate is 60,
    /// SandboxGame never adapts to NetClient.ServerTickRate; the release build also accepts
    /// --tick-rate) mispredicts every snapshot with zero packet loss: the server skips the surplus
    /// inputs but acknowledges them, so the client's replay never matches. Reproduced end to end:
    /// Sandbox --connect ... --bot --tick-rate 60 reports ~1 correction per snapshot.
    /// </summary>
    [Fact]
    public void ReconnectingDoesNotResetTheWaveCooldown()
    {
        var token = Token(7);
        var c = NewClient();
        var waves = 0;
        c.Rpcs.On<Waved>((RpcSender _, in Waved _) => waves++);
        c.Connect("127.0.0.1", _zone.Net.Port, token);
        Assert.True(Until(() => c.State == NetClientState.Connected && Mine(c).IsValid));
        c.Send(new Wave());
        Assert.True(Until(() => waves == 1));
        var waveTick = _tick;

        c.Disconnect();
        Assert.True(Until(() => _zone.PlayerCount == 0, tick: false));
        c.Connect("127.0.0.1", _zone.Net.Port, token);
        Assert.True(Until(() => c.State == NetClientState.Connected, tick: false), $"{c.State} {c.DisconnectReason}");
        Tick();
        Assert.True(Until(() => Mine(c).IsValid, tick: false));
        c.Send(new Wave());
        Until(() => waves == 2, timeoutMs: 500, tick: false);
        Assert.True(_tick - waveTick < SandboxZone.WaveCooldownTicks);
        Assert.Equal(1, waves); // fails: 2 (cooldown bypassed by rejoining)
    }

    /// <summary>Unbinding an action while its key is held leaves it held: the player keeps walking.</summary>
    [Fact]
    public void UnbindReleasesAHeldAxisAndButton()
    {
        var input = new Input();
        var move = input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W);
        var wave = input.Button("Wave").Bind(Key.Space);
        input.SetKey(Key.D, true);
        input.SetKey(Key.Space, true);
        move.Unbind();
        wave.Unbind();
        Assert.Equal(Vector2.Zero, move.Value); // fails: still (1, 0)
        Assert.False(wave.IsDown);              // fails: still down
    }

    /// <summary>Binding a key that is already held has no effect until some other key changes.</summary>
    [Fact]
    public void BindingAHeldKeyTakesEffect()
    {
        var input = new Input();
        input.SetKey(Key.Right, true);
        var move = input.Axis2D("Move").Bind(Key.Left, Key.Right, Key.Down, Key.Up);
        Assert.Equal(Vector2.UnitX, move.Value); // fails: (0, 0)
    }
}
