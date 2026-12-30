using System.Buffers.Binary;

namespace Rose.Serialization;

/// <summary>
/// Growable bit-level writer for network payloads. Reuse one instance (call <see cref="Reset"/>) rather
/// than allocating per packet. Bits are packed LSB-first into little-endian bytes.
/// </summary>
public sealed class BitWriter
{
    private byte[] _buffer;
    private ulong _scratch;
    private int _scratchBits;
    private int _bytes;

    /// <summary>A writer with nothing in it.</summary>
    /// <param name="initialCapacity">Bytes to make room for. It grows by itself.</param>
    public BitWriter(int initialCapacity = 256) => _buffer = new byte[Math.Max(8, initialCapacity)];

    /// <summary>Bits written so far.</summary>
    public long BitLength => (long)_bytes * 8 + _scratchBits;
    /// <summary>Bytes the payload occupies once flushed (the last byte may be partly padding).</summary>
    public int ByteLength => _bytes + (_scratchBits + 7) / 8;

    /// <summary>Empty it, to write something new in the same memory.</summary>
    public void Reset()
    {
        _scratch = 0;
        _scratchBits = 0;
        _bytes = 0;
    }

    /// <summary>Write the low <paramref name="bits"/> bits of <paramref name="value"/> (0 to 32 bits).</summary>
    /// <param name="value">The number. Its higher bits are ignored.</param>
    /// <param name="bits">How many bits to write.</param>
    public void WriteBits(uint value, int bits)
    {
        if ((uint)bits > 32) throw new ArgumentOutOfRangeException(nameof(bits));
        if (bits == 0) return;
        var masked = bits == 32 ? value : value & ((1u << bits) - 1);
        _scratch |= (ulong)masked << _scratchBits;
        _scratchBits += bits;
        while (_scratchBits >= 8)
        {
            EnsureCapacity(_bytes + 1);
            _buffer[_bytes++] = (byte)_scratch;
            _scratch >>= 8;
            _scratchBits -= 8;
        }
    }

    /// <summary>Write a yes or no, in 1 bit.</summary>
    /// <param name="value">What to write.</param>
    public void WriteBool(bool value) => WriteBits(value ? 1u : 0u, 1);
    /// <summary>Write a byte, in 8 bits.</summary>
    /// <param name="value">What to write.</param>
    public void WriteByte(byte value) => WriteBits(value, 8);
    /// <summary>Write a whole number, in 32 bits.</summary>
    /// <param name="value">What to write.</param>
    public void WriteUInt32(uint value) => WriteBits(value, 32);

    /// <summary>Write a big whole number, in 64 bits.</summary>
    /// <param name="value">What to write.</param>
    public void WriteUInt64(ulong value)
    {
        WriteBits((uint)value, 32);
        WriteBits((uint)(value >> 32), 32);
    }

    /// <summary>Write a number exactly, in 32 bits.</summary>
    /// <param name="value">What to write.</param>
    public void WriteFloat(float value) => WriteBits(BitConverter.SingleToUInt32Bits(value), 32);
    /// <summary>Write a number with twice the digits exactly, in 64 bits.</summary>
    /// <param name="value">What to write.</param>
    public void WriteDouble(double value) => WriteUInt64(BitConverter.DoubleToUInt64Bits(value));

    /// <summary>LEB128-style: 7 payload bits plus a continuation bit per group. Small values are cheap.</summary>
    /// <param name="value">What to write.</param>
    public void WriteVarUInt(ulong value)
    {
        while (value >= 0x80)
        {
            WriteBits((uint)(value & 0x7F) | 0x80, 8);
            value >>= 7;
        }
        WriteBits((uint)value, 8);
    }

    /// <summary>Zigzag then varint, so small negative numbers stay small.</summary>
    /// <param name="value">What to write.</param>
    public void WriteVarInt(long value) => WriteVarUInt((ulong)((value << 1) ^ (value >> 63)));

    /// <summary>Append raw bytes. Fast when the writer is byte aligned (it is after whole-byte writes).</summary>
    /// <param name="bytes">What to write. How many there are is not written.</param>
    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        if (_scratchBits != 0)
        {
            foreach (var b in bytes) WriteBits(b, 8);
            return;
        }
        EnsureCapacity(_bytes + bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_bytes));
        _bytes += bytes.Length;
    }

    /// <summary>The payload, with any partial final byte zero-padded.</summary>
    public ReadOnlySpan<byte> AsSpan()
    {
        var length = ByteLength;
        EnsureCapacity(length);
        if (_scratchBits > 0) _buffer[_bytes] = (byte)_scratch;
        return _buffer.AsSpan(0, length);
    }

    /// <summary>A copy of what was written.</summary>
    public byte[] ToArray() => AsSpan().ToArray();

    private void EnsureCapacity(int bytes)
    {
        if (bytes <= _buffer.Length) return;
        Array.Resize(ref _buffer, Math.Max(bytes, _buffer.Length * 2));
    }
}

/// <summary>
/// Reader for <see cref="BitWriter"/> payloads. Every read is bounds-checked and throws
/// <see cref="InvalidDataException"/> on overrun, because payloads come off the network.
/// </summary>
public ref struct BitReader
{
    private readonly ReadOnlySpan<byte> _data;
    private long _bitPosition;

    /// <summary>Read from the start of some bytes.</summary>
    /// <param name="data">The bytes that a <see cref="BitWriter"/> wrote.</param>
    public BitReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _bitPosition = 0;
    }

    /// <summary>Go on where another reader of the same bytes stopped, at its <see cref="BitPosition"/>.</summary>
    /// <param name="data">The bytes that a <see cref="BitWriter"/> wrote.</param>
    /// <param name="bitPosition">The bit to begin at.</param>
    public BitReader(ReadOnlySpan<byte> data, long bitPosition)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((ulong)bitPosition, (ulong)data.Length * 8);
        _data = data;
        _bitPosition = bitPosition;
    }

    /// <summary>How many bits were read.</summary>
    public readonly long BitPosition => _bitPosition;
    /// <summary>How many bits are left.</summary>
    public readonly long BitsRemaining => (long)_data.Length * 8 - _bitPosition;

    /// <summary>Read some bits as a number. Throws an InvalidDataException when there are not that many left.</summary>
    /// <param name="bits">How many, from 0 to 32.</param>
    public uint ReadBits(int bits)
    {
        if ((uint)bits > 32) throw new ArgumentOutOfRangeException(nameof(bits));
        if (bits == 0) return 0;
        if (BitsRemaining < bits) throw new InvalidDataException("Read past the end of the payload");
        ulong result = 0;
        var got = 0;
        while (got < bits)
        {
            var byteIndex = (int)(_bitPosition >> 3);
            var bitOffset = (int)(_bitPosition & 7);
            var take = Math.Min(8 - bitOffset, bits - got);
            var chunk = (uint)(_data[byteIndex] >> bitOffset) & ((1u << take) - 1);
            result |= (ulong)chunk << got;
            got += take;
            _bitPosition += take;
        }
        return (uint)result;
    }

    /// <summary>Fill <paramref name="destination"/> with the next bytes. Fast when byte aligned.</summary>
    /// <param name="destination">Gets the bytes. Throws an InvalidDataException when there are not that many left.</param>
    public void ReadBytes(scoped Span<byte> destination)
    {
        if (BitsRemaining < (long)destination.Length * 8) throw new InvalidDataException("Read past the end of the payload");
        if ((_bitPosition & 7) == 0)
        {
            _data.Slice((int)(_bitPosition >> 3), destination.Length).CopyTo(destination);
            _bitPosition += (long)destination.Length * 8;
            return;
        }
        for (var i = 0; i < destination.Length; i++) destination[i] = (byte)ReadBits(8);
    }

    /// <summary>Read what <see cref="BitWriter.WriteBool"/> wrote.</summary>
    public bool ReadBool() => ReadBits(1) != 0;
    /// <summary>Read what <see cref="BitWriter.WriteByte"/> wrote.</summary>
    public byte ReadByte() => (byte)ReadBits(8);
    /// <summary>Read what <see cref="BitWriter.WriteUInt32"/> wrote.</summary>
    public uint ReadUInt32() => ReadBits(32);
    /// <summary>Read what <see cref="BitWriter.WriteUInt64"/> wrote.</summary>
    public ulong ReadUInt64() => ReadBits(32) | ((ulong)ReadBits(32) << 32);
    /// <summary>Read what <see cref="BitWriter.WriteFloat"/> wrote.</summary>
    public float ReadFloat() => BitConverter.UInt32BitsToSingle(ReadBits(32));
    /// <summary>Read what <see cref="BitWriter.WriteDouble"/> wrote.</summary>
    public double ReadDouble() => BitConverter.UInt64BitsToDouble(ReadUInt64());

    /// <summary>Read what <see cref="BitWriter.WriteVarUInt"/> wrote.</summary>
    public ulong ReadVarUInt()
    {
        ulong result = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var b = ReadBits(8);
            var payload = (ulong)(b & 0x7F);
            // The tenth group may only carry the single top bit of a 64-bit value.
            if (shift == 63 && payload > 1) throw new InvalidDataException("Varint overflows 64 bits");
            result |= payload << shift;
            if ((b & 0x80) == 0) return result;
        }
        throw new InvalidDataException("Varint longer than 10 bytes");
    }

    /// <summary>Read what <see cref="BitWriter.WriteVarInt"/> wrote.</summary>
    public long ReadVarInt()
    {
        var raw = ReadVarUInt();
        return (long)(raw >> 1) ^ -(long)(raw & 1);
    }

    /// <summary>Read a varint and check it fits in 32 bits.</summary>
    public uint ReadVarUInt32()
    {
        var v = ReadVarUInt();
        if (v > uint.MaxValue) throw new InvalidDataException("Varint does not fit in 32 bits");
        return (uint)v;
    }

    /// <summary>Read what <see cref="BitWriter.WriteVarInt"/> wrote. Throws an InvalidDataException when it does not fit in 32 bits.</summary>
    public int ReadVarInt32()
    {
        var v = ReadVarInt();
        if (v is < int.MinValue or > int.MaxValue) throw new InvalidDataException("Varint does not fit in 32 bits");
        return (int)v;
    }
}

/// <summary>FNV-1a hashing for stable ids and schema fingerprints (same value on every platform and run).</summary>
public static class StableHash
{
    /// <summary>A number for a text that is the same on every computer and in every run.</summary>
    /// <param name="text">The text.</param>
    /// <param name="hash">The result for what came before it, to go on from there.</param>
    public static uint Fnv1a32(ReadOnlySpan<char> text, uint hash = 2166136261)
    {
        foreach (var c in text)
        {
            hash ^= (byte)c;
            hash *= 16777619;
            hash ^= (byte)(c >> 8);
            hash *= 16777619;
        }
        return hash;
    }

    /// <summary>A number for a result and one more number.</summary>
    /// <param name="hash">The result so far.</param>
    /// <param name="value">The number to add to it.</param>
    public static uint Combine(uint hash, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= 16777619;
        }
        return hash;
    }
}
