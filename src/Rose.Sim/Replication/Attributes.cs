using Rose.Serialization;

namespace Rose.Sim;

/// <summary>Who receives a replicated component.</summary>
public enum ReplicationScope : byte
{
    /// <summary>Every client that can see the entity.</summary>
    Everyone = 0,
    /// <summary>Only the client that owns the entity (see <see cref="NetOwner"/>): inventory, private stats.</summary>
    OwnerOnly = 1,
    /// <summary>Part of the schema but never sent (kept for persistence and tooling).</summary>
    ServerOnly = 2,
}

/// <summary>
/// Marks a component struct for replication. The struct must be <c>partial</c>; the Rose source
/// generator emits its serializer, delta encoding and quantization. No reflection at runtime.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class ReplicatedAttribute : Attribute
{
    public ReplicationScope Scope { get; set; } = ReplicationScope.Everyone;
    /// <summary>Wire id. 0 (default) derives a stable id from the type's full name.</summary>
    public ushort Id { get; set; }
}

/// <summary>Send a float, double or Vector2 field as an integer multiple of <paramref name="step"/>.</summary>
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public sealed class QuantizeAttribute(float step) : Attribute
{
    public float Step { get; } = step;
}

/// <summary>
/// Implemented by the source generator for each <see cref="ReplicatedAttribute"/> struct. Static
/// abstract members keep it reflection-free and fully inlinable under Native AOT.
/// </summary>
public interface IReplicatedComponent<T> where T : unmanaged, IReplicatedComponent<T>
{
    static abstract ushort ReplicationId { get; }
    static abstract string ReplicationName { get; }
    /// <summary>Hash of the field layout (names, types, quantization). Client and server must agree.</summary>
    static abstract uint ReplicationLayoutHash { get; }
    static abstract ReplicationScope ReplicationScope { get; }
    /// <summary>The value as the wire will carry it. Snapshots store quantized values only.</summary>
    static abstract T Quantize(in T value);
    /// <summary>Equality over replicated fields only (bitwise for floats).</summary>
    static abstract bool ReplicatedEquals(in T a, in T b);
    /// <summary>Write every replicated field of <paramref name="current"/> that differs from <paramref name="baseline"/>.</summary>
    static abstract void WriteDelta(BitWriter writer, in T current, in T baseline);
    /// <summary>Apply a delta written by <see cref="WriteDelta"/> on top of <paramref name="value"/> (the baseline).</summary>
    static abstract void ReadDelta(ref BitReader reader, ref T value);
}

/// <summary>Per-field encoders used by generated code. Public only so generated code can call them.</summary>
public static class FieldCodec
{
    /// <summary>Quantized values are limited to this many steps either side of zero so every value round-trips exactly.</summary>
    public const int MaxQuantizedSteps = 1 << 22;

    public static int QuantizeToSteps(double value, float step)
    {
        if (double.IsNaN(value)) return 0;
        var k = Math.Round(value / step, MidpointRounding.ToEven);
        if (k > MaxQuantizedSteps) return MaxQuantizedSteps;
        if (k < -MaxQuantizedSteps) return -MaxQuantizedSteps;
        return (int)k;
    }

    public static float QuantizeFloat(float value, float step) => (float)(QuantizeToSteps(value, step) * (double)step);
    public static double QuantizeDouble(double value, float step) => QuantizeToSteps(value, step) * (double)step;

    public static void WriteQuantized(BitWriter w, double value, float step) => w.WriteVarInt(QuantizeToSteps(value, step));

    public static float ReadQuantizedFloat(ref BitReader r, float step) => (float)(ReadSteps(ref r) * (double)step);
    public static double ReadQuantizedDouble(ref BitReader r, float step) => ReadSteps(ref r) * (double)step;

    private static int ReadSteps(ref BitReader r)
    {
        var k = r.ReadVarInt();
        if (k is > MaxQuantizedSteps or < -MaxQuantizedSteps) throw new InvalidDataException("Quantized value out of range");
        return (int)k;
    }

    public static short ReadInt16(ref BitReader r)
    {
        var v = r.ReadVarInt();
        return v is < short.MinValue or > short.MaxValue ? throw new InvalidDataException("Value does not fit in 16 bits") : (short)v;
    }

    public static ushort ReadUInt16(ref BitReader r)
    {
        var v = r.ReadVarUInt();
        return v > ushort.MaxValue ? throw new InvalidDataException("Value does not fit in 16 bits") : (ushort)v;
    }

    public static bool SameBits(float a, float b) => BitConverter.SingleToUInt32Bits(a) == BitConverter.SingleToUInt32Bits(b);
    public static bool SameBits(double a, double b) => BitConverter.DoubleToUInt64Bits(a) == BitConverter.DoubleToUInt64Bits(b);
}
