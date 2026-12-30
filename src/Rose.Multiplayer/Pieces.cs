using System.Numerics;
using System.Runtime.CompilerServices;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>
/// Bytes of any length on an entity. What is replicated has a fixed size, so they are cut into pieces, each a component of its
/// own, and only the pieces there are take up room.
/// </summary>
internal static class Pieces
{
    /// <summary>In one piece.</summary>
    public const int Size = 60;
    public const int Count = 16;
    /// <summary>The longest that fits.</summary>
    public const int Most = Size * Count;

    [InlineArray(Size / 4)]
    public struct Words { private uint _first; }

    public interface IFor
    {
        static abstract ReplicationScope Scope { get; }
        static abstract string Name { get; }
    }
    public interface INumber { static abstract int Value { get; } }

    /// <summary>For everybody who sees the entity.</summary>
    public readonly struct All : IFor
    {
        public static ReplicationScope Scope => ReplicationScope.Everyone;
        public static string Name => "Rose.Multiplayer.Shared";
    }

    /// <summary>For the player whose it is.</summary>
    public readonly struct Owner : IFor
    {
        public static ReplicationScope Scope => ReplicationScope.OwnerOnly;
        public static string Name => "Rose.Multiplayer.Mine";
    }

    public struct Piece<TFor, TNumber> : IReplicatedComponent<Piece<TFor, TNumber>> where TFor : struct, IFor where TNumber : struct, INumber
    {
        /// <summary>How long all the pieces are together.</summary>
        public ushort Total;
        public Words Data;

        public static ushort ReplicationId { get; } = (ushort)(StableHash.Fnv1a32($"{TFor.Name}{TNumber.Value}") | 1);
        public static string ReplicationName => $"{TFor.Name}{TNumber.Value}";
        public static uint ReplicationLayoutHash => Size;
        public static ReplicationScope ReplicationScope => TFor.Scope;
        public static Piece<TFor, TNumber> Quantize(in Piece<TFor, TNumber> value) => value;
        public static bool ReplicatedEquals(in Piece<TFor, TNumber> a, in Piece<TFor, TNumber> b) => a.Total == b.Total && ((ReadOnlySpan<uint>)a.Data).SequenceEqual(b.Data);

        public static void WriteDelta(BitWriter writer, in Piece<TFor, TNumber> current, in Piece<TFor, TNumber> baseline)
        {
            writer.WriteBool(current.Total != baseline.Total);
            if (current.Total != baseline.Total) writer.WriteVarUInt(current.Total);
            for (var i = 0; i < Size / 4; i++)
            {
                writer.WriteBool(current.Data[i] != baseline.Data[i]);
                if (current.Data[i] != baseline.Data[i]) writer.WriteUInt32(current.Data[i]);
            }
        }

        public static void ReadDelta(ref BitReader reader, ref Piece<TFor, TNumber> value)
        {
            if (reader.ReadBool()) value.Total = FieldCodec.ReadUInt16(ref reader);
            if (value.Total > Most) throw new InvalidDataException("Too many bytes on an object");
            for (var i = 0; i < Size / 4; i++)
                if (reader.ReadBool()) value.Data[i] = reader.ReadUInt32();
        }
    }

    public readonly struct N0 : INumber { public static int Value => 0; }
    public readonly struct N1 : INumber { public static int Value => 1; }
    public readonly struct N2 : INumber { public static int Value => 2; }
    public readonly struct N3 : INumber { public static int Value => 3; }
    public readonly struct N4 : INumber { public static int Value => 4; }
    public readonly struct N5 : INumber { public static int Value => 5; }
    public readonly struct N6 : INumber { public static int Value => 6; }
    public readonly struct N7 : INumber { public static int Value => 7; }
    public readonly struct N8 : INumber { public static int Value => 8; }
    public readonly struct N9 : INumber { public static int Value => 9; }
    public readonly struct N10 : INumber { public static int Value => 10; }
    public readonly struct N11 : INumber { public static int Value => 11; }
    public readonly struct N12 : INumber { public static int Value => 12; }
    public readonly struct N13 : INumber { public static int Value => 13; }
    public readonly struct N14 : INumber { public static int Value => 14; }
    public readonly struct N15 : INumber { public static int Value => 15; }

    private abstract class Kind
    {
        public abstract void Register(ReplicationSchema schema);
        public abstract void Set(World world, Entity e, int total, ReadOnlySpan<byte> bytes);
        public abstract void Remove(World world, Entity e);
        /// <summary>How long all are together, or -1 where there is none.</summary>
        public abstract int Get(World world, Entity e, Span<byte> bytes);
    }

    private sealed class Kind<TFor, TNumber> : Kind where TFor : struct, IFor where TNumber : struct, INumber
    {
        public override void Register(ReplicationSchema schema) => schema.Register<Piece<TFor, TNumber>>();
        public override void Set(World world, Entity e, int total, ReadOnlySpan<byte> bytes)
        {
            var piece = new Piece<TFor, TNumber> { Total = (ushort)total };
            bytes.CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes((Span<uint>)piece.Data));
            world.Set(e, piece);
        }
        public override void Remove(World world, Entity e) => world.Remove<Piece<TFor, TNumber>>(e);
        public override int Get(World world, Entity e, Span<byte> bytes)
        {
            if (!world.TryGet(e, out Piece<TFor, TNumber> piece)) return -1;
            System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<uint>)piece.Data)[..bytes.Length].CopyTo(bytes);
            return piece.Total;
        }
    }

    private static class Of<TFor> where TFor : struct, IFor
    {
        public static readonly Kind[] Kinds =
        [
            new Kind<TFor, N0>(), new Kind<TFor, N1>(), new Kind<TFor, N2>(), new Kind<TFor, N3>(), new Kind<TFor, N4>(), new Kind<TFor, N5>(), new Kind<TFor, N6>(), new Kind<TFor, N7>(),
            new Kind<TFor, N8>(), new Kind<TFor, N9>(), new Kind<TFor, N10>(), new Kind<TFor, N11>(), new Kind<TFor, N12>(), new Kind<TFor, N13>(), new Kind<TFor, N14>(), new Kind<TFor, N15>(),
        ];
    }

    public static void Register(ReplicationSchema schema)
    {
        foreach (var kind in Of<All>.Kinds) kind.Register(schema);
        foreach (var kind in Of<Owner>.Kinds) kind.Register(schema);
    }

    /// <summary>Put bytes on an entity, in place of those that were there.</summary>
    public static void Set<TFor>(World world, Entity e, ReadOnlySpan<byte> bytes) where TFor : struct, IFor
    {
        if (bytes.Length > Most) throw new ArgumentException($"{bytes.Length} bytes are more than the {Most} that fit");
        for (var i = 0; i < Count; i++)
        {
            var from = i * Size;
            if (i > 0 && from >= bytes.Length) Of<TFor>.Kinds[i].Remove(world, e);
            else Of<TFor>.Kinds[i].Set(world, e, bytes.Length, bytes[from..Math.Min(bytes.Length, from + Size)]);
        }
    }

    /// <summary>The bytes on an entity, or null if it has none.</summary>
    public static byte[]? Get<TFor>(World world, Entity e) where TFor : struct, IFor
    {
        var total = Of<TFor>.Kinds[0].Get(world, e, default);
        if (total < 0) return null;
        var bytes = new byte[total];
        for (var i = 0; i * Size < total; i++)
            if (Of<TFor>.Kinds[i].Get(world, e, bytes.AsSpan(i * Size, Math.Min(Size, total - i * Size))) != total) return null;
        return bytes;
    }
}
