using System.Numerics;
using Rose.Serialization;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests;

public class ReplicationTests
{
    private static ReplicationSchema NewSchema() => Rose.Tests.ReplicatedComponents.Register(new ReplicationSchema());

    /// <summary>Server world with the mix of components the gate test needs.</summary>
    private sealed class ServerWorld
    {
        public readonly World World = new();
        public readonly List<Entity> Live = new();
        private readonly Random _rng;

        public ServerWorld(int seed, int count)
        {
            _rng = new Random(seed);
            for (var i = 0; i < count; i++) Spawn();
        }

        public Entity Spawn()
        {
            var e = World.Create();
            World.AssignNetId(e);
            World.Set(e, new Position { Value = new Vector2(_rng.NextSingle() * 2000 - 1000, _rng.NextSingle() * 2000 - 1000) });
            if (_rng.Next(2) == 0) World.Set(e, new Velocity { Value = new Vector2(_rng.NextSingle() - 0.5f, _rng.NextSingle() - 0.5f) });
            if (_rng.Next(3) > 0) World.Set(e, RandomBody());
            if (_rng.Next(5) == 0) World.Set(e, new Wallet { Gold = (uint)_rng.Next(), Gems = (ulong)_rng.NextInt64() });
            if (_rng.Next(4) == 0) World.Set(e, new AiBrain { State = _rng.Next() });
            if (_rng.Next(6) == 0) World.Set(e, new Tagged { Value = (byte)_rng.Next(256) });
            if (_rng.Next(8) == 0) World.Set(e, new NetOwner((uint)_rng.Next(1, 4)));
            World.Set(e, new LocalOnly { Value = 42 });
            Live.Add(e);
            return e;
        }

        private Body RandomBody() => new()
        {
            Health = _rng.Next(-100, 1000),
            Species = (ushort)_rng.Next(200),
            Facing = (Facing)_rng.Next(4),
            Asleep = _rng.Next(2) == 0,
            Scale = _rng.NextSingle() * 3,
            Experience = _rng.NextInt64(long.MinValue, long.MaxValue),
            Mood = (sbyte)_rng.Next(-128, 128),
            Temperature = (short)_rng.Next(short.MinValue, short.MaxValue),
            Born = _rng.NextDouble() * 1e6,
        };

        /// <summary>One tick of churn: movement, stat changes, components added and removed, spawns and despawns.</summary>
        public void Mutate()
        {
            foreach (var item in World.Query<Position, Velocity>())
                item.Item1.Value += item.Item2.Value * 3;
            for (var n = 0; n < 40; n++)
            {
                if (Live.Count == 0) break;
                var e = Live[_rng.Next(Live.Count)];
                switch (_rng.Next(12))
                {
                    case 0: if (World.Has<Body>(e)) World.Get<Body>(e).Health -= _rng.Next(1, 20); break;
                    case 1: World.Remove<Velocity>(e); break;
                    case 2: World.Set(e, new Velocity { Value = new Vector2(_rng.NextSingle(), -_rng.NextSingle()) }); break;
                    case 3: World.Remove<Body>(e); break;
                    case 4: World.Set(e, RandomBody()); break;
                    case 5:
                        if (World.Live(Live).Count > 0 && _rng.Next(2) == 0)
                        {
                            var other = Live[_rng.Next(Live.Count)];
                            World.Set(e, new Target { Entity = World.GetNetId(other), Point = new Vector3(_rng.NextSingle() * 10, 1, -3) });
                        }
                        else World.Remove<Target>(e);
                        break;
                    case 6: World.Destroy(e); Live.Remove(e); break;
                    case 7: Spawn(); break;
                    case 8: World.Set(e, new NetOwner((uint)_rng.Next(0, 4))); break;
                    case 9: if (World.Has<Wallet>(e)) World.Get<Wallet>(e).Gold += 5; else World.Set(e, new Wallet { Gold = 1 }); break;
                    case 10: World.Set(e, new AiBrain { State = _rng.Next() }); break;
                    case 11: World.Get<Position>(e).Value = new Vector2(_rng.NextSingle() * 1e4f, 0); break;
                }
            }
        }
    }

    /// <summary>The client world must hold exactly the expected snapshot's state, keyed by NetId.</summary>
    private static void AssertWorldMatches(Snapshot expected, World client)
    {
        Assert.Equal(expected.Count, client.NetEntityCount);
        for (var row = 0; row < expected.Count; row++)
        {
            var id = expected.IdAt(row);
            Assert.True(client.TryGetEntity(id, out var e), $"client is missing {id}");
            Check<Position>(expected, id, client, e);
            Check<Velocity>(expected, id, client, e);
            Check<Body>(expected, id, client, e);
            Check<Target>(expected, id, client, e);
            Check<Wallet>(expected, id, client, e);
            Check<AiBrain>(expected, id, client, e);
            Check<Tagged>(expected, id, client, e);
            Assert.Equal(expected.OwnedAt(row), client.Has<LocallyOwned>(e));
        }
    }

    private static void Check<T>(Snapshot expected, NetId id, World client, Entity e) where T : unmanaged, IReplicatedComponent<T>
    {
        var has = expected.TryGet(id, out T value);
        Assert.True(has == client.Has<T>(e), $"{id} {typeof(T).Name}: expected present={has}");
        if (has) Assert.True(T.ReplicatedEquals(value, client.Get<T>(e)), $"{id} {typeof(T).Name} differs");
    }

    /// <summary>
    /// The M2 gate: a 1,000-entity world serializes in full, then a delta applied on top gives back an
    /// identical world.
    /// </summary>
    [Fact]
    public void Gate_ThousandEntityWorldRoundTripsFullAndDelta()
    {
        var schema = NewSchema();
        var server = new ServerWorld(seed: 7, count: 1000);
        var replicator = new ServerReplicator(schema, clientId: 1);
        var clientWorld = new World();
        var client = new ClientReplicator(schema, clientWorld);
        var writer = new BitWriter();

        replicator.WriteSnapshot(server.World, 1, writer);
        Assert.True(replicator.LastWasFull);
        var fullBytes = writer.ByteLength;
        Assert.Equal(ReceiveResult.Applied, client.Receive(writer.AsSpan()));
        AssertWorldMatches(SnapshotCapture.Capture(schema, server.World, 1, 1), clientWorld);
        Assert.Equal(1000, clientWorld.NetEntityCount);
        replicator.Acknowledge(client.AckTick);

        server.Mutate();
        replicator.WriteSnapshot(server.World, 2, writer);
        Assert.False(replicator.LastWasFull);
        Assert.True(writer.ByteLength < fullBytes / 2, $"delta {writer.ByteLength} B vs full {fullBytes} B");
        Assert.Equal(ReceiveResult.Applied, client.Receive(writer.AsSpan()));
        AssertWorldMatches(SnapshotCapture.Capture(schema, server.World, 2, 1), clientWorld);

        // Nothing changes: the delta is just a header.
        replicator.Acknowledge(client.AckTick);
        foreach (var item in server.World.Query<Velocity>()) item.Item1.Value = Vector2.Zero;
        replicator.WriteSnapshot(server.World, 3, writer);
        client.Receive(writer.AsSpan());
        replicator.Acknowledge(client.AckTick);
        replicator.WriteSnapshot(server.World, 4, writer);
        Assert.True(writer.ByteLength <= 4, $"idle delta is {writer.ByteLength} B");
    }

    /// <summary>Many ticks over a lossy, reordering, delaying link with delayed and lost acks.</summary>
    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(2, 0.1)]
    [InlineData(3, 0.4)]
    public void ConvergesOverALossyLink(int seed, double loss)
    {
        var schema = NewSchema();
        var server = new ServerWorld(seed, 1000);
        var rng = new Random(seed * 31);
        const uint viewer = 2;
        var replicator = new ServerReplicator(schema, viewer);
        var clientWorld = new World();
        var client = new ClientReplicator(schema, clientWorld);
        var writer = new BitWriter();
        var expected = new Dictionary<uint, Snapshot>();
        var toClient = new List<(int Due, byte[] Payload)>();
        var toServer = new List<(int Due, uint Ack)>();
        var applied = 0;

        // A client-only component on a replicated entity must survive updates.
        for (uint tick = 1; tick <= 300; tick++)
        {
            server.Mutate();
            replicator.WriteSnapshot(server.World, tick, writer);
            expected[tick] = SnapshotCapture.Capture(schema, server.World, tick, viewer);
            if (rng.NextDouble() >= loss) toClient.Add(((int)tick + rng.Next(0, 4), writer.ToArray()));

            foreach (var packet in toClient.Where(p => p.Due <= tick).OrderBy(_ => rng.Next()).ToList())
            {
                toClient.Remove(packet);
                var result = client.Receive(packet.Payload);
                if (result == ReceiveResult.Applied)
                {
                    applied++;
                    AssertWorldMatches(expected[client.AckTick], clientWorld);
                    if (rng.NextDouble() >= loss) toServer.Add(((int)tick + rng.Next(0, 4), client.AckTick));
                }
            }
            foreach (var ack in toServer.Where(a => a.Due <= tick).ToList())
            {
                toServer.Remove(ack);
                replicator.Acknowledge(ack.Ack);
            }
            if (tick == 150 && clientWorld.TryGetEntity(new NetId(5), out var tagged)) clientWorld.Set(tagged, new LocalOnly { Value = 1 });
        }
        Assert.True(applied > 50, $"only {applied} snapshots applied");
        // Never sent: server-only components, and owner-only components of other players.
        Assert.Equal(0, clientWorld.Store<AiBrain>().Count);
        foreach (var item in clientWorld.Query<Wallet>()) Assert.True(clientWorld.Has<LocallyOwned>(item.Entity));
    }

    [Fact]
    public void OwnerOnlyComponentsReachOnlyTheOwner()
    {
        var schema = NewSchema();
        var world = new World();
        var mine = world.Create();
        world.AssignNetId(mine);
        world.Set(mine, new Wallet { Gold = 10 });
        world.Set(mine, new NetOwner(1));
        var theirs = world.Create();
        world.AssignNetId(theirs);
        world.Set(theirs, new Wallet { Gold = 99 });
        world.Set(theirs, new NetOwner(2));

        var c1 = Deliver(schema, world, viewer: 1);
        Assert.True(c1.TryGetEntity(world.GetNetId(mine), out var m1));
        Assert.True(c1.TryGetEntity(world.GetNetId(theirs), out var t1));
        Assert.Equal(10u, c1.Get<Wallet>(m1).Gold);
        Assert.True(c1.Has<LocallyOwned>(m1));
        Assert.False(c1.Has<Wallet>(t1));
        Assert.False(c1.Has<LocallyOwned>(t1));

        var spectator = Deliver(schema, world, viewer: 0);
        Assert.Equal(0, spectator.Store<Wallet>().Count);
        Assert.Equal(0, spectator.Store<LocallyOwned>().Count);
    }

    private static World Deliver(ReplicationSchema schema, World server, uint viewer)
    {
        var w = new BitWriter();
        new ServerReplicator(schema, viewer).WriteSnapshot(server, 1, w);
        var client = new World();
        Assert.Equal(ReceiveResult.Applied, new ClientReplicator(schema, client).Receive(w.AsSpan()));
        return client;
    }

    [Fact]
    public void LosingOwnershipRemovesOwnerOnlyData()
    {
        var schema = NewSchema();
        var world = new World();
        var e = world.Create();
        world.AssignNetId(e);
        world.Set(e, new Wallet { Gold = 3 });
        world.Set(e, new NetOwner(1));
        var server = new ServerReplicator(schema, 1);
        var clientWorld = new World();
        var client = new ClientReplicator(schema, clientWorld);
        var w = new BitWriter();
        server.WriteSnapshot(world, 1, w);
        client.Receive(w.AsSpan());
        server.Acknowledge(1);
        world.Set(e, new NetOwner(2));
        server.WriteSnapshot(world, 2, w);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        clientWorld.TryGetEntity(world.GetNetId(e), out var ce);
        Assert.False(clientWorld.Has<Wallet>(ce));
        Assert.False(clientWorld.Has<LocallyOwned>(ce));
    }

    [Fact]
    public void StaleAndMissingBaselinePacketsAreIgnored()
    {
        var schema = NewSchema();
        var server = new ServerWorld(3, 20);
        var replicator = new ServerReplicator(schema, 1);
        var client = new ClientReplicator(schema, new World());
        var w = new BitWriter();
        replicator.WriteSnapshot(server.World, 1, w);
        var first = w.ToArray();
        replicator.WriteSnapshot(server.World, 2, w);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        Assert.Equal(ReceiveResult.Stale, client.Receive(first));
        Assert.Equal(ReceiveResult.Stale, client.Receive(w.AsSpan()));

        // A delta against tick 3, which this client never got.
        replicator.WriteSnapshot(server.World, 3, w);
        replicator.Acknowledge(3);
        server.Mutate();
        replicator.WriteSnapshot(server.World, 4, w);
        Assert.Equal(ReceiveResult.MissingBaseline, client.Receive(w.AsSpan()));
        Assert.Equal(2u, client.AckTick);
    }

    [Fact]
    public void ServerFallsBackToFullWhenTheAckIsTooOld()
    {
        var schema = NewSchema();
        var server = new ServerWorld(4, 10);
        var replicator = new ServerReplicator(schema, 1, historySize: 4);
        var w = new BitWriter();
        replicator.WriteSnapshot(server.World, 1, w);
        replicator.Acknowledge(1);
        for (uint t = 2; t <= 6; t++) replicator.WriteSnapshot(server.World, t, w);
        Assert.True(replicator.LastWasFull);
        Assert.Throws<ArgumentOutOfRangeException>(() => replicator.WriteSnapshot(server.World, 6, w));
        replicator.Acknowledge(99); // never sent: ignored
        Assert.Equal(1u, replicator.AckedTick);
    }

    [Fact]
    public void MalformedPayloadsOnlyEverThrowInvalidData()
    {
        var schema = NewSchema();
        var server = new ServerWorld(5, 60);
        var replicator = new ServerReplicator(schema, 1);
        var w = new BitWriter();
        replicator.WriteSnapshot(server.World, 1, w);
        var full = w.ToArray();
        var baseline = SnapshotCodec.Decode(schema, full, _ => null);
        replicator.Acknowledge(1);
        server.Mutate();
        replicator.WriteSnapshot(server.World, 2, w);
        var delta = w.ToArray();
        Snapshot? Find(uint t) => t == 1 ? baseline : null;

        var rng = new Random(11);
        var outcomes = new Dictionary<string, int>();
        for (var i = 0; i < 4000; i++)
        {
            var source = i % 2 == 0 ? full : delta;
            var bytes = (byte[])source.Clone();
            switch (i % 4)
            {
                case 0: bytes[rng.Next(bytes.Length)] ^= (byte)(1 << rng.Next(8)); break;
                case 1: bytes = bytes[..rng.Next(bytes.Length)]; break;
                case 2: for (var k = 0; k < 4; k++) bytes[rng.Next(bytes.Length)] = (byte)rng.Next(256); break;
                default: bytes = Enumerable.Range(0, rng.Next(1, 64)).Select(_ => (byte)rng.Next(256)).ToArray(); break;
            }
            string outcome;
            try { SnapshotCodec.Decode(schema, bytes, Find); outcome = "ok"; }
            catch (InvalidDataException) { outcome = "invalid"; }
            catch (MissingBaselineException) { outcome = "baseline"; }
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
        Assert.True(outcomes.GetValueOrDefault("invalid") > 1000);
    }

    [Fact]
    public void ClientApplyFeedsSpawnAndDespawnEvents()
    {
        var schema = NewSchema();
        var world = new World();
        var e = world.Create();
        world.AssignNetId(e);
        world.Set(e, new Position());
        var server = new ServerReplicator(schema, 1);
        var client = new ClientReplicator(schema, new World());
        var spawned = 0;
        var despawned = 0;
        client.Spawned += (_, _) => spawned++;
        client.Despawning += (_, _) => despawned++;
        var w = new BitWriter();
        server.WriteSnapshot(world, 1, w);
        client.Receive(w.AsSpan());
        server.Acknowledge(1);
        world.Destroy(e);
        server.WriteSnapshot(world, 2, w);
        client.Receive(w.AsSpan());
        Assert.Equal(1, spawned);
        Assert.Equal(1, despawned);
        Assert.Equal(0, client.World.Count);
    }

    [Fact]
    public void SnapshotsAreSortedAndQueryable()
    {
        var schema = NewSchema();
        var server = new ServerWorld(6, 200);
        for (var i = 0; i < 50; i++) server.Mutate();
        var snap = SnapshotCapture.Capture(schema, server.World, 1, 0);
        for (var row = 1; row < snap.Count; row++) Assert.True(snap.IdAt(row - 1).Value < snap.IdAt(row).Value);
        var first = snap.IdAt(0);
        server.World.TryGetEntity(first, out var e);
        Assert.True(snap.TryGet(first, out Position p));
        Assert.Equal(Position.Quantize(server.World.Get<Position>(e)), p);
        Assert.Equal(-1, snap.IndexOf(new NetId(uint.MaxValue)));
    }
}

internal static class TestWorldExtensions
{
    public static List<Entity> Live(this World world, List<Entity> list) => list.Where(world.IsAlive).ToList();
}

public class ClientApplyRegressionTests
{
    [Fact]
    public void EntityDestroyedLocallyIsRecreatedAndStays()
    {
        var schema = Rose.Tests.ReplicatedComponents.Register(new ReplicationSchema());
        var server = new World();
        for (var i = 0; i < 3; i++) { var e = server.Create(); server.AssignNetId(e); server.Set(e, new Position()); }
        var rep = new ServerReplicator(schema, 1);
        var clientWorld = new World();
        var client = new ClientReplicator(schema, clientWorld);
        var w = new BitWriter();
        rep.WriteSnapshot(server, 1, w);
        client.Receive(w.AsSpan());
        rep.Acknowledge(1);
        clientWorld.TryGetEntity(new NetId(2), out var local);
        clientWorld.Destroy(local);
        server.TryGetEntity(new NetId(2), out var se);
        server.Get<Position>(se).Value = new Vector2(5, 0);
        rep.WriteSnapshot(server, 2, w);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        Assert.True(clientWorld.TryGetEntity(new NetId(2), out var again));
        Assert.Equal(5f, clientWorld.Get<Position>(again).Value.X);
        Assert.Equal(3, clientWorld.NetEntityCount);
    }
}
