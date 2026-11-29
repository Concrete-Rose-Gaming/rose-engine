using System.Numerics;
using Rose.Serialization;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests;

public class ReplicationRegressionTests
{
    private static ReplicationSchema NewSchema() => Rose.Tests.ReplicatedComponents.Register(new ReplicationSchema());

    private static Entity Spawn(World w, Vector2 p)
    {
        var e = w.Create();
        w.AssignNetId(e);
        w.Set(e, new Position { Value = p });
        return e;
    }

    // ---- client apply ----

    [Fact]
    public void LocallyDestroyedEntityIsRecreated_NotLast()
    {
        var schema = NewSchema();
        var server = new World();
        var a = Spawn(server, new Vector2(1, 1));
        Spawn(server, new Vector2(2, 2));
        var rep = new ServerReplicator(schema, 1);
        var cw = new World();
        var client = new ClientReplicator(schema, cw);
        var w = new BitWriter();
        rep.WriteSnapshot(server, 1, w);
        client.Receive(w.AsSpan());
        rep.Acknowledge(1);

        cw.TryGetEntity(server.GetNetId(a), out var ca);
        cw.Destroy(ca);

        rep.WriteSnapshot(server, 2, w);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        Assert.True(cw.TryGetEntity(server.GetNetId(a), out _), "entity A should have been recreated");
        Assert.Equal(2, cw.NetEntityCount);
    }

    [Fact]
    public void LocallyDestroyedEntityIsRecreated_Last()
    {
        var schema = NewSchema();
        var server = new World();
        Spawn(server, new Vector2(1, 1));
        var rep = new ServerReplicator(schema, 1);
        var cw = new World();
        var client = new ClientReplicator(schema, cw);
        var spawned = 0; var despawned = 0;
        client.Spawned += (_, _) => spawned++;
        client.Despawning += (_, _) => despawned++;
        var w = new BitWriter();
        rep.WriteSnapshot(server, 1, w);
        client.Receive(w.AsSpan());
        rep.Acknowledge(1);
        cw.Destroy(cw.Entities().First());
        rep.WriteSnapshot(server, 2, w);
        client.Receive(w.AsSpan());
        Assert.Equal(1, cw.NetEntityCount);
        Assert.Equal(0, despawned);
    }

    [Fact]
    public void LocallyRemovedReplicatedComponentIsRestoredWhenRowUnchanged()
    {
        var schema = NewSchema();
        var server = new World();
        var a = Spawn(server, new Vector2(1, 1));
        var rep = new ServerReplicator(schema, 1);
        var cw = new World();
        var client = new ClientReplicator(schema, cw);
        var w = new BitWriter();
        rep.WriteSnapshot(server, 1, w);
        client.Receive(w.AsSpan());
        rep.Acknowledge(1);
        cw.TryGetEntity(server.GetNetId(a), out var ca);
        cw.Remove<Position>(ca);
        rep.WriteSnapshot(server, 2, w); // nothing changed on the server
        client.Receive(w.AsSpan());
        Assert.True(cw.Has<Position>(ca), "Position removed locally was not restored");
    }

    // ---- codec equivalence fuzz ----

    private static void AssertSnapshotsEqual(Snapshot a, Snapshot b)
    {
        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a.IdAt(i), b.IdAt(i));
            Assert.True(Snapshot.RowsEqual(a, i, b, i), $"row {a.IdAt(i)} differs");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DeltaChainMatchesFull_WithManyTypes(int seed)
    {
        var schema = NewSchema();
        var rng = new Random(seed);
        var world = new World();
        var live = new List<Entity>();
        var ops = new Action<Entity>[]
        {
            e => world.Set(e, new Position { Value = new Vector2(rng.NextSingle() * 100, rng.NextSingle()) }),
            e => world.Set(e, new Wallet { Gold = (uint)rng.Next() }),
            e => world.Set(e, new NetOwner((uint)rng.Next(0, 3))),
            e => world.Set(e, new Body { Asleep = rng.Next(2) == 0, Scale = -0f, Born = double.NaN }),
            e => world.Remove<Position>(e),
            e => world.Remove<NetOwner>(e),
        };
        var snaps = new Dictionary<uint, Snapshot>();
        var w = new BitWriter();
        for (uint tick = 1; tick < 200; tick++)
        {
            for (var n = 0; n < 10; n++)
            {
                if (live.Count == 0 || rng.Next(5) == 0) { var e = world.Create(); world.AssignNetId(e); live.Add(e); }
                var t = live[rng.Next(live.Count)];
                if (rng.Next(15) == 0) { world.Destroy(t); live.Remove(t); continue; }
                ops[rng.Next(ops.Length)](t);
            }
            var cur = SnapshotCapture.Capture(schema, world, tick, 1);
            w.Reset();
            SnapshotCodec.Encode(cur, null, w);
            var full = SnapshotCodec.Decode(schema, w.AsSpan(), _ => null);
            AssertSnapshotsEqual(cur, full);
            snaps[tick] = full;
            if (tick > 1)
            {
                var baseTick = (uint)rng.Next(1, (int)tick);
                w.Reset();
                SnapshotCodec.Encode(cur, snaps[baseTick], w);
                var delta = SnapshotCodec.Decode(schema, w.AsSpan(), x => snaps[x]);
                AssertSnapshotsEqual(cur, delta);
                snaps[tick] = delta;
            }
        }
    }

    [Fact]
    public void MalformedFuzz_ManyTypes()
    {
        var schema = NewSchema();
        var world = new World();
        var rng = new Random(5);
        for (var i = 0; i < 40; i++)
        {
            var e = world.Create(); world.AssignNetId(e);
            world.Set(e, new Position { Value = new Vector2(i, -i) });
            if (i % 2 == 0) world.Set(e, new Tagged { Value = (byte)i });
            if (i % 3 == 0) world.Set(e, new Body { Health = i, Born = i });
            if (i % 5 == 0) world.Set(e, new Target { Entity = new NetId(3), Point = new Vector3(1, 2, 3) });
        }
        var b = SnapshotCapture.Capture(schema, world, 1, 1);
        foreach (var item in world.Query<Position>()) item.Item1.Value += new Vector2(1, 0);
        var c = SnapshotCapture.Capture(schema, world, 2, 1);
        var w = new BitWriter();
        SnapshotCodec.Encode(b, null, w); var full = w.ToArray();
        w.Reset(); SnapshotCodec.Encode(c, b, w); var delta = w.ToArray();
        for (var i = 0; i < 200000; i++)
        {
            var bytes = (byte[])(i % 2 == 0 ? full : delta).Clone();
            var flips = rng.Next(1, 4);
            for (var k = 0; k < flips; k++) bytes[rng.Next(bytes.Length)] ^= (byte)(1 << rng.Next(8));
            if (rng.Next(4) == 0) bytes = bytes[..rng.Next(bytes.Length)];
            try
            {
                SnapshotCodec.Decode(schema, bytes, t => t == 1 ? b : null);
                var cr = new ClientReplicator(schema, new World());
                cr.Receive(bytes);
            }
            catch (InvalidDataException) { }
            catch (MissingBaselineException) { }
        }
    }

    // ---- quantization ----

    [Fact]
    public void QuantizedValuesRoundTripExactly()
    {
        var rng = new Random(1);
        float[] steps = [1f / 16, 1f / 256, 0.01f, 0.1f, 1f / 3, 0.0245436926f, 1e-7f, 1e7f, 0.5f, 3.3f, 1e-30f, 1e30f];
        foreach (var step in steps)
        {
            for (var i = 0; i < 100000; i++)
            {
                var v = (float)((rng.NextDouble() * 2 - 1) * FieldCodec.MaxQuantizedSteps * step * 1.1);
                var q = FieldCodec.QuantizeFloat(v, step);
                Assert.True(FieldCodec.SameBits(q, FieldCodec.QuantizeFloat(q, step)), $"not idempotent step {step} v {v}");
                var w = new BitWriter();
                FieldCodec.WriteQuantized(w, q, step);
                var r = new BitReader(w.AsSpan());
                var back = FieldCodec.ReadQuantizedFloat(ref r, step);
                Assert.True(FieldCodec.SameBits(q, back), $"step {step} v {v} q {q} back {back}");
                var qd = FieldCodec.QuantizeDouble(v, step);
                w.Reset(); FieldCodec.WriteQuantized(w, qd, step);
                r = new BitReader(w.AsSpan());
                Assert.True(FieldCodec.SameBits(qd, FieldCodec.ReadQuantizedDouble(ref r, step)));
            }
        }
    }

    // ---- bitstream ----

    [Fact]
    public void BitWriterAsSpanTwiceAndContinue()
    {
        var w = new BitWriter(8);
        w.WriteBits(5, 3);
        var a = w.AsSpan().ToArray();
        var a2 = w.AsSpan().ToArray();
        Assert.Equal(a, a2);
        for (var i = 0; i < 100; i++) w.WriteBits((uint)i, 7);
        w.WriteVarUInt(ulong.MaxValue);
        w.WriteVarInt(long.MinValue);
        w.WriteVarInt(long.MaxValue);
        w.WriteBits(uint.MaxValue, 32);
        var r = new BitReader(w.AsSpan());
        Assert.Equal(5u, r.ReadBits(3));
        for (var i = 0; i < 100; i++) Assert.Equal((uint)i, r.ReadBits(7));
        Assert.Equal(ulong.MaxValue, r.ReadVarUInt());
        Assert.Equal(long.MinValue, r.ReadVarInt());
        Assert.Equal(long.MaxValue, r.ReadVarInt());
        Assert.Equal(uint.MaxValue, r.ReadBits(32));
    }

    // ---- server ring ----

    [Fact]
    public void ServerRingBoundary_AckExactlyHistorySizeOld()
    {
        var schema = NewSchema();
        var world = new World();
        var e = Spawn(world, Vector2.One);
        var rep = new ServerReplicator(schema, 1, historySize: 4);
        var cw = new World();
        var client = new ClientReplicator(schema, cw, historySize: 4);
        var w = new BitWriter();
        rep.WriteSnapshot(world, 1, w);
        client.Receive(w.AsSpan());
        rep.Acknowledge(1);
        for (uint t = 2; t <= 4; t++) { world.Get<Position>(e).Value += Vector2.One; rep.WriteSnapshot(world, t, w); }
        world.Get<Position>(e).Value += Vector2.One;
        rep.WriteSnapshot(world, 5, w); // still delta vs 1 (found before overwrite)
        Assert.False(rep.LastWasFull);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        rep.Acknowledge(1);
        rep.WriteSnapshot(world, 6, w);
        Assert.True(rep.LastWasFull);
        Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        rep.Acknowledge(5); // overwritten? slot 1 = 5 -> present
        Assert.Equal(5u, rep.AckedTick);
    }
}
