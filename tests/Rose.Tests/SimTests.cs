using System.Numerics;
using Rose.Serialization;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests;

public class WorldTests
{
    [Fact]
    public void CreateDestroyRecyclesIndexWithNewGeneration()
    {
        var world = new World();
        var a = world.Create();
        Assert.True(world.Destroy(a));
        Assert.False(world.Destroy(a));
        var b = world.Create();
        Assert.Equal(a.Index, b.Index);
        Assert.NotEqual(a.Generation, b.Generation);
        Assert.False(world.IsAlive(a));
        Assert.True(world.IsAlive(b));
        Assert.False(world.IsAlive(default));
        Assert.Equal(1, world.Count);
    }

    [Fact]
    public void ComponentsSetGetRemove()
    {
        var world = new World();
        var e = world.Create();
        world.Set(e, new LocalOnly { Value = 3 });
        Assert.True(world.Has<LocalOnly>(e));
        world.Get<LocalOnly>(e).Value = 9;
        Assert.True(world.TryGet(e, out LocalOnly v));
        Assert.Equal(9, v.Value);
        Assert.Throws<InvalidOperationException>(() => world.Add(e, new LocalOnly()));
        Assert.True(world.Remove<LocalOnly>(e));
        Assert.False(world.Remove<LocalOnly>(e));
        Assert.False(world.Has<LocalOnly>(e));
        Assert.Throws<InvalidOperationException>(() => world.Get<LocalOnly>(e));
    }

    [Fact]
    public void DestroyStripsComponentsSoRecycledEntityStartsClean()
    {
        var world = new World();
        var a = world.Create();
        world.Set(a, new LocalOnly { Value = 1 });
        world.Destroy(a);
        var b = world.Create();
        Assert.Equal(a.Index, b.Index);
        Assert.False(world.Has<LocalOnly>(b));
        Assert.False(world.Has<LocalOnly>(a));
        Assert.Throws<InvalidOperationException>(() => world.Set(a, new LocalOnly()));
    }

    [Fact]
    public void QueriesMatchOnlyEntitiesWithAllComponents()
    {
        var world = new World();
        var both = new List<Entity>();
        for (var i = 0; i < 100; i++)
        {
            var e = world.Create();
            world.Set(e, new Position { Value = new Vector2(i, 0) });
            if (i % 3 == 0) { world.Set(e, new Velocity { Value = new Vector2(1, 0) }); both.Add(e); }
        }
        foreach (var item in world.Query<Position, Velocity>())
            item.Item1.Value += item.Item2.Value;
        Assert.Equal(both.Count, world.Query<Position, Velocity>().Count());
        foreach (var e in both) Assert.Equal(e.Index + 1f, world.Get<Position>(e).Value.X);
        Assert.Equal(100, world.Query<Position>().Count());
    }

    [Fact]
    public void DestroyingTheVisitedEntityDuringAQueryIsSafe()
    {
        var world = new World();
        for (var i = 0; i < 50; i++) { var e = world.Create(); world.Set(e, new LocalOnly { Value = i }); world.Set(e, new Position()); }
        var seen = new HashSet<int>();
        foreach (var item in world.Query<LocalOnly, Position>())
        {
            Assert.True(seen.Add(item.Item1.Value), "visited twice");
            if (item.Item1.Value % 2 == 0) world.Destroy(item.Entity);
        }
        Assert.Equal(50, seen.Count);
        Assert.Equal(25, world.Count);
        Assert.All(world.Store<LocalOnly>().Values.ToArray(), v => Assert.True(v.Value % 2 == 1));
    }

    [Fact]
    public void CommandBufferDefersStructuralChanges()
    {
        var world = new World();
        for (var i = 0; i < 10; i++) { var e = world.Create(); world.Set(e, new LocalOnly { Value = i }); }
        var commands = new CommandBuffer();
        foreach (var item in world.Query<LocalOnly>())
            commands.Spawn((w, e) => w.Set(e, new LocalOnly { Value = 100 }));
        Assert.Equal(10, world.Count);
        commands.Playback(world);
        Assert.Equal(20, world.Count);
    }

    [Fact]
    public void NetIdsAreUniqueAndCleanedUpOnDestroy()
    {
        var world = new World();
        var a = world.Create();
        var b = world.Create();
        var ia = world.AssignNetId(a);
        var ib = world.AssignNetId(b);
        Assert.NotEqual(ia, ib);
        Assert.Equal(ia, world.AssignNetId(a));
        Assert.True(world.TryGetEntity(ia, out var found) && found == a);
        world.Destroy(a);
        Assert.False(world.TryGetEntity(ia, out _));
        Assert.Equal(1, world.NetEntityCount);
        Assert.Throws<InvalidOperationException>(() => world.Set(b, new NetId(5)));
        Assert.Throws<InvalidOperationException>(() => world.Remove<NetId>(b));

        var client = new World();
        var c = client.Create();
        client.BindNetId(c, ib);
        Assert.Throws<InvalidOperationException>(() => client.BindNetId(client.Create(), ib));
    }
}

public class BitStreamTests
{
    [Fact]
    public void RoundTripsMixedFields()
    {
        var w = new BitWriter(1);
        var rng = new Random(1);
        var values = new List<(int Kind, ulong Value)>();
        for (var i = 0; i < 5000; i++)
        {
            var kind = rng.Next(6);
            ulong v = kind switch
            {
                0 => (ulong)rng.Next(2),
                1 => (ulong)rng.NextInt64() >> rng.Next(64),
                2 => (ulong)(rng.NextInt64() - long.MaxValue / 2),
                3 => (ulong)rng.Next(1 << 13),
                4 => BitConverter.DoubleToUInt64Bits(rng.NextDouble() * 1e9),
                _ => ulong.MaxValue,
            };
            values.Add((kind, v));
            switch (kind)
            {
                case 0: w.WriteBool(v != 0); break;
                case 1: w.WriteVarUInt(v); break;
                case 2: w.WriteVarInt((long)v); break;
                case 3: w.WriteBits((uint)v, 13); break;
                case 4: w.WriteDouble(BitConverter.UInt64BitsToDouble(v)); break;
                default: w.WriteVarUInt(v); break;
            }
        }
        var r = new BitReader(w.AsSpan());
        foreach (var (kind, v) in values)
        {
            ulong got = kind switch
            {
                0 => r.ReadBool() ? 1UL : 0UL,
                1 or 5 => r.ReadVarUInt(),
                2 => (ulong)r.ReadVarInt(),
                3 => r.ReadBits(13),
                _ => BitConverter.DoubleToUInt64Bits(r.ReadDouble()),
            };
            Assert.Equal(v, got);
        }
        Assert.True(r.BitsRemaining < 8);
    }

    [Fact]
    public void VarIntExtremes()
    {
        var w = new BitWriter();
        foreach (var v in new[] { long.MinValue, long.MaxValue, -1, 0, 1 }) w.WriteVarInt(v);
        var r = new BitReader(w.AsSpan());
        foreach (var v in new[] { long.MinValue, long.MaxValue, -1, 0, 1 }) Assert.Equal(v, r.ReadVarInt());
    }

    [Fact]
    public void OverrunAndOverlongVarintsThrow()
    {
        Assert.Throws<InvalidDataException>(() => { var r = new BitReader([0xFF]); r.ReadBits(9); });
        Assert.Throws<InvalidDataException>(() => { var r = new BitReader(Enumerable.Repeat((byte)0xFF, 11).ToArray()); r.ReadVarUInt(); });
        Assert.Throws<InvalidDataException>(() => { var r = new BitReader([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02]); r.ReadVarUInt(); });
        Assert.Throws<InvalidDataException>(() => { var r = new BitReader([0x80, 0x80, 0x80, 0x80, 0x10]); r.ReadVarUInt32(); });
    }

    [Fact]
    public void GeneratorHashMatchesRuntimeHash()
    {
        foreach (var name in new[] { "Rose.Tests.Sim.Position", "Ü∂", "" })
            Assert.Equal(StableHash.Fnv1a32(name), Rose.Generators.ReplicationGenerator.Fnv1a32(name));
    }
}

public class GeneratedComponentTests
{
    [Fact]
    public void QuantizeSnapsToStep()
    {
        var p = Position.Quantize(new Position { Value = new Vector2(1.03f, -2.97f) });
        Assert.Equal(1f, p.Value.X);
        Assert.Equal(-3f, p.Value.Y);
        Assert.Equal(p, Position.Quantize(p));
    }

    [Fact]
    public void QuantizeClampsAndKillsNaN()
    {
        var p = Position.Quantize(new Position { Value = new Vector2(float.NaN, 1e30f) });
        Assert.Equal(0f, p.Value.X);
        Assert.Equal(FieldCodec.MaxQuantizedSteps / 16f, p.Value.Y);
    }

    [Fact]
    public void DeltaOnlyWritesChangedFields()
    {
        var a = new Body { Health = 10, Species = 3, Facing = Facing.West, Scale = 1.5f, Experience = -5, Mood = -3, Temperature = -200, Born = 12.25 };
        var b = a with { Health = 11 };
        var w = new BitWriter();
        Body.WriteDelta(w, b, a);
        // 8 changed-bits + bool bit + one small varint.
        Assert.True(w.BitLength <= 9 + 8, $"{w.BitLength} bits");
        var r = new BitReader(w.AsSpan());
        var decoded = a;
        Body.ReadDelta(ref r, ref decoded);
        Assert.Equal(b, decoded);

        w.Reset();
        Body.WriteDelta(w, a, default);
        r = new BitReader(w.AsSpan());
        var full = default(Body);
        Body.ReadDelta(ref r, ref full);
        Assert.Equal(a, full);
    }

    [Fact]
    public void FloatEqualityIsBitwise()
    {
        var a = new Body { Scale = float.NaN };
        Assert.True(Body.ReplicatedEquals(a, a));
        Assert.False(Body.ReplicatedEquals(new Body { Scale = 0f }, new Body { Scale = -0f }));
    }

    [Fact]
    public void MetadataComesFromTheAttribute()
    {
        Assert.Equal(ReplicationScope.OwnerOnly, Wallet.ReplicationScope);
        Assert.Equal(ReplicationScope.ServerOnly, AiBrain.ReplicationScope);
        Assert.Equal((ushort)7, Tagged.ReplicationId);
        Assert.Equal("Rose.Tests.Sim.Position", Position.ReplicationName);
        Assert.Equal(Rose.Generators.ReplicationGenerator.DeriveId("Rose.Tests.Sim.Position"), Position.ReplicationId);
        Assert.NotEqual(Position.ReplicationLayoutHash, Velocity.ReplicationLayoutHash);
    }

    [Fact]
    public void AssemblyRegistryListsEveryComponent()
    {
        var schema = Rose.Tests.ReplicatedComponents.Register(new ReplicationSchema());
        Assert.Equal(7, schema.Count);
        Assert.Equal(Rose.Tests.ReplicatedComponents.Count, schema.Count);
    }
}

public class SchemaTests
{
    [Fact]
    public void FingerprintIgnoresRegistrationOrder()
    {
        var a = new ReplicationSchema().Register<Position>().Register<Body>().Register<Wallet>();
        var b = new ReplicationSchema().Register<Wallet>().Register<Position>().Register<Body>();
        Assert.Equal(a.Fingerprint, b.Fingerprint);
        var c = new ReplicationSchema().Register<Position>().Register<Body>();
        Assert.NotEqual(a.Fingerprint, c.Fingerprint);
    }

    [Fact]
    public void FrozenSchemaRejectsRegistration()
    {
        var s = new ReplicationSchema().Register<Position>();
        _ = s.Fingerprint;
        Assert.Throws<InvalidOperationException>(() => s.Register<Body>());
    }
}
