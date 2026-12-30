# Networking

This is the part for a game in C# with a server of its own. A game from Rose Editor needs none of it: see [Games online](../../docs/online.md).

The server has the only true world. Twenty times a second it sends each player what changed in it, and players send what they press. This page builds the smallest
whole example: everybody has a dot, and can wave.

## What goes over the wire

Put this in a project that both the server and the game use.

```csharp
// Sent to players whenever it changes. Rounded to a sixteenth, which saves half the bits.
[Replicated]
public partial struct Place
{
    [Quantize(1f / 16)] public Vector2 At;
}

// What a player wants in one step, sent all the time.
[ServerRpc(Delivery = RpcDelivery.Unreliable)]
public partial struct Steer
{
    [Quantize(1f / 64)] public Vector2 Way;
}

[ServerRpc] public partial struct Wave;                          // from a player to the server
[ClientRpc] public partial struct Waved { public NetId Who; }    // from the server to players

public static class Wire
{
    public const ulong ProtocolId = 0x4D59_4741_4D45_0001; // a number of your own for each game
    public const float TickRate = 20;

    public static ReplicationSchema Things() => DotGame.ReplicatedComponents.Register(new ReplicationSchema());
    public static RpcSchema Messages() => DotGame.RpcMessages.Register(new RpcSchema());
}
```

A source generator writes how each is sent. It also makes `ReplicatedComponents` and `RpcMessages`, in a namespace with the name of your project: here that is
`DotGame`. It is the generator that [data assets](data.md) need too. Server and
player compare a fingerprint of all of it when they connect, so two versions that don't fit refuse each other with a clear message.

- `[Replicated(Scope = ReplicationScope.OwnerOnly)]` goes only to the player whose it is: an inventory, a cooldown.
- Components without `[Replicated]` stay on the server.

## The rules, on the server

```csharp
public sealed class DotZone : IZoneRules<Steer>
{
    private IZoneNet _net = null!;
    public World World { get; } = new();

    public void Attach(IZoneNet net)
    {
        _net = net;
        net.Rpcs.On<Wave>(OnWave);
    }

    public void Init() { }
    public void Tick(in Time time) { }   // monsters, doors, the weather
    public void Shutdown() { }

    public Entity SpawnPlayer(NetConnection connection)
    {
        var dot = World.Create();
        World.AssignNetId(dot);          // players know it by this number
        World.Set(dot, new Place());
        return dot;
    }

    public void DespawnPlayer(NetConnection connection, Entity player) => World.Destroy(player);

    // Once per player and tick. Anybody can send anything, so nothing in it is believed.
    public void ApplyInput(NetConnection connection, Entity player, in Steer input, in Time time)
    {
        var way = input.Way;
        if (!float.IsFinite(way.X + way.Y)) return;
        if (way.Length() > 1) way = Vector2.Normalize(way);
        World.Get<Place>(player).At += way * 200 * time.Fixed;
    }

    private void OnWave(RpcSender sender, in Wave _)
    {
        foreach (var c in _net.Connections)
            if (c.ClientId == sender.ClientId && c.Tag is Entity dot) _net.Broadcast(new Waved { Who = World.GetNetId(dot) });
    }
}
```

The whole program of the server is one call. It gives you `keygen`, `token`, `run`, `accounts`, backups and the status page, as [described here](../servers/index.md):

```csharp
return ZoneServerCli.Run(args, "dot-server", Wire.ProtocolId, Wire.TickRate,
    options => new ZoneServer<Steer>(new DotZone(), Wire.Things(), Wire.Messages(), options));
```

## The player's side

```csharp
public sealed class DotClient : IDisposable
{
    private readonly World _world = new();                  // a copy, filled by the server
    private readonly InputSender<Steer> _steer = new();
    private readonly InterpolationClock _clock = new();
    private readonly NetClient _net;

    public DotClient(string host, int port, ConnectToken token)
    {
        _net = new NetClient(Wire.Things(), Wire.Messages(), _world, new NetClientOptions { ProtocolId = Wire.ProtocolId });
        _net.Rpcs.On<Waved>((RpcSender _, in Waved w) => Log.Info($"{w.Who} waves"));
        _net.Disconnected += why => Log.Warn(why);
        _net.SnapshotApplied += (tick, lastInput) =>
        {
            _clock.OnSnapshot(tick);
            _steer.Acknowledge(lastInput);
        };
        _net.Connect(host, port, token);
    }

    // Exactly TickRate times a second.
    public void Tick(Vector2 way, bool wave)
    {
        _net.Poll();
        if (_net.State != NetClientState.Connected) return;
        _steer.Push(new Steer { Way = way });
        _net.SendInputs(_steer);                            // with those that the server has not confirmed yet
        if (wave) _net.Send(new Wave());
    }

    public void Draw(Renderer renderer, Handle<Texture> dot, float seconds)
    {
        _clock.Advance(seconds, Wire.TickRate);
        // Two ticks in the past, there is a snapshot on either side to go between.
        if (!_net.Replicator.TryGetBracket(_clock.RenderTick, out var from, out var to, out var t)) return;
        foreach (var item in _world.Query<Place>())
        {
            var id = _world.GetNetId(item.Entity);
            var at = item.Item1.At;
            if (from.TryGet(id, out Place a) && to.TryGet(id, out Place b)) at = Vector2.Lerp(a.At, b.At, t);
            renderer.Sprites.Draw(dot, at, new Vector2(20));
        }
    }

    public void Dispose() => _net.Dispose();
}
```

`_world.Has<LocallyOwned>(entity)` tells which one is the player's own.

## Making it feel quick

Like this, your own dot answers only after the message has gone there and back. To hide that, the game moves its own dot at once, by the very same code as the
server, and corrects itself when a snapshot comes: it goes back to where the server had it, and repeats the inputs that the server didn't know yet, which
`InputSender.Unacknowledged()` lists. `games/Sandbox` does all of this; read `PlayerMovement.cs` and `OnSnapshot` in `SandboxGame.cs`.

## Testing with a bad connection

```csharp
var bad = new NetClientOptions { ProtocolId = Wire.ProtocolId, Conditioner = new LinkConditioner(loss: 0.2, delayMs: 100) };
```

[`Bots.Run`](xref:Rose.Server.Bots) fills a server with players that are not there.

## How safe it is

- A player joins with a **token**, which only the holder of the server's key can make, for one account and a limited time. The [accounts](../servers/accounts.md) of the
  server give one to who signs in.
- All that is sent is encrypted (AES-GCM) with keys of that one session. What was recorded can't be played back.
- Who sends too much, or nonsense, is dropped. A server takes only messages marked `[ServerRpc]` that it has a handler for.
- The headers of the UDP library are not encrypted. Somebody in between can disturb a connection, but not read or change it.
