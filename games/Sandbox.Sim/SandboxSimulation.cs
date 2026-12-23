using System.Numerics;
using Rose;
using Rose.Sim;

namespace Sandbox.Sim;

/// <summary>
/// The Sandbox rules, run by the server: one hero bobbing at the centre and a ring of orbiters.
/// The client never runs this; it only sees the replicated <see cref="Transform2D"/> and
/// <see cref="Sprite"/> components.
/// </summary>
public sealed class SandboxSimulation(int orbiters = 48) : ISimulation
{
    public World World { get; } = new();
    public float Angle { get; private set; }

    public static ReplicationSchema CreateSchema() => ReplicatedComponents.Register(new ReplicationSchema()).RequireContent(SandboxMap.Map.ContentHash);

    public void Init()
    {
        for (var i = 0; i < orbiters; i++)
        {
            var e = World.Create();
            World.AssignNetId(e);
            World.Set(e, new Orbiter { Phase = i * MathF.Tau / orbiters });
            // Every third orbiter is a budling, so the ring shows two sprites sharing one atlas page.
            World.Set(e, i % 3 == 1
                ? new Sprite { Kind = SpriteKind.Budling, Size = 56, Layer = 0, Tint = 0xFFFFFFFF }
                : new Sprite { Kind = SpriteKind.Rosebud, Size = 64, Layer = 0, Tint = Rgba(0.75f, 0.75f, 0.85f, 1f) });
            World.Set(e, default(Transform2D));
        }
        var hero = World.Create();
        World.AssignNetId(hero);
        World.Set(hero, default(Hero));
        World.Set(hero, new Sprite { Kind = SpriteKind.Rosebud, Size = 128, Layer = 1, Tint = 0xFFFFFFFF });
        World.Set(hero, default(Transform2D));
        Place();
    }

    public void Tick(in Time time)
    {
        Angle += 0.6f * time.Fixed;
        if (Angle > MathF.Tau * 1000) Angle -= MathF.Tau * 1000;
        Place();
    }

    private void Place()
    {
        foreach (var item in World.Query<Orbiter, Transform2D>())
        {
            var a = Angle + item.Item1.Phase;
            item.Item2.Position = new Vector2(MathF.Cos(a) * 260f, MathF.Sin(a) * 150f);
            item.Item2.Depth = MathF.Sin(a) * 10f;
            item.Item2.Rotation = MathF.Sin(a * 3f) * 0.2f;
        }
        foreach (var item in World.Query<Hero, Transform2D>())
            item.Item2.Position = new Vector2(0, MathF.Sin(Angle * 4f) * 8f);
    }

    public void Shutdown() { }

    public static uint Rgba(float r, float g, float b, float a) =>
        (uint)(r * 255 + 0.5f) | (uint)(g * 255 + 0.5f) << 8 | (uint)(b * 255 + 0.5f) << 16 | (uint)(a * 255 + 0.5f) << 24;

    public static Vector4 Unpack(uint rgba) =>
        new((rgba & 0xFF) / 255f, (rgba >> 8 & 0xFF) / 255f, (rgba >> 16 & 0xFF) / 255f, (rgba >> 24) / 255f);
}

/// <summary>
/// An in-process stand-in for the network (the real transport arrives in M3): server snapshots go
/// to the client after a delay and with optional loss; acks come back the same way.
/// </summary>
public sealed class LoopbackLink(ReplicationSchema schema, World clientWorld, double loss = 0, int delayTicks = 0, int seed = 1)
{
    private readonly Random _rng = new(seed);
    private readonly Rose.Serialization.BitWriter _writer = new(4096);
    private readonly List<(uint Due, byte[] Payload)> _toClient = new();
    private readonly List<(uint Due, uint Ack)> _toServer = new();

    public ServerReplicator Server { get; } = new(schema, clientId: 1);
    public ClientReplicator Client { get; } = new(schema, clientWorld);
    public long Sent { get; private set; }
    public long Dropped { get; private set; }
    public long Bytes { get; private set; }

    /// <summary>Run one server tick's worth of networking: send a snapshot, deliver what is due.</summary>
    public void Pump(World serverWorld, uint tick)
    {
        Server.WriteSnapshot(serverWorld, tick, _writer);
        Sent++;
        Bytes += _writer.ByteLength;
        if (_rng.NextDouble() < loss) Dropped++;
        else _toClient.Add((tick + (uint)delayTicks, _writer.ToArray()));

        for (var i = 0; i < _toClient.Count; i++)
        {
            if (_toClient[i].Due > tick) continue;
            if (Client.Receive(_toClient[i].Payload) == ReceiveResult.Applied && _rng.NextDouble() >= loss)
                _toServer.Add((tick + (uint)delayTicks, Client.AckTick));
            _toClient.RemoveAt(i--);
        }
        for (var i = 0; i < _toServer.Count; i++)
        {
            if (_toServer[i].Due > tick) continue;
            Server.Acknowledge(_toServer[i].Ack);
            _toServer.RemoveAt(i--);
        }
    }
}
