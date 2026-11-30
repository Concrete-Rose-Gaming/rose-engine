using System.Buffers.Binary;

namespace Rose.Formats;

public enum TexturePixelFormat : uint
{
    /// <summary>8-bit RGBA, byte order R,G,B,A, premultiplied alpha.</summary>
    Rgba8Premultiplied = 1,
    /// <summary>8-bit RGBA with straight alpha (import setting premultiply = false).</summary>
    Rgba8Straight = 2,
}

/// <summary>
/// Compiled texture (.rtex). Hand-written binary, no reflection (constraint 3).
/// Layout (little endian): "RTEX" u32 version, u32 format, u32 width, u32 height, u32 mipCount,
/// then per mip: u32 byteLength, bytes.
/// </summary>
public sealed class TextureFile
{
    public const uint Magic = 0x58455452; // "RTEX"
    public const uint Version = 1;
    /// <summary>Largest width or height accepted anywhere (Forge rejects bigger sources at build time).</summary>
    public const int MaxDimension = 16384;

    public required TexturePixelFormat Format { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[][] Mips { get; init; }

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Format);
        w.Write((uint)Width);
        w.Write((uint)Height);
        w.Write((uint)Mips.Length);
        foreach (var mip in Mips)
        {
            w.Write((uint)mip.Length);
            w.Write(mip);
        }
    }

    public static TextureFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RTEX file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RTEX version {version} unsupported (want {Version})");
        var format = (TexturePixelFormat)r.U32();
        var width = r.U32();
        var height = r.U32();
        var mipCount = r.U32();
        if (width == 0 || height == 0 || width > MaxDimension || height > MaxDimension) throw new InvalidDataException($"Bad texture size {width}x{height}");
        var fullChain = 32 - uint.LeadingZeroCount(Math.Max(width, height));
        if (mipCount == 0 || mipCount > fullChain) throw new InvalidDataException($"Bad mip count {mipCount} for {width}x{height}");
        var mips = new byte[mipCount][];
        for (var i = 0; i < mipCount; i++)
            mips[i] = r.Bytes(r.Length()).ToArray();
        if (format is not (TexturePixelFormat.Rgba8Premultiplied or TexturePixelFormat.Rgba8Straight))
            throw new InvalidDataException($"Unknown RTEX pixel format {(uint)format}");
        for (var i = 0; i < mips.Length; i++)
        {
            long expected = (long)Math.Max(1u, width >> i) * Math.Max(1u, height >> i) * 4;
            if (mips[i].Length != expected)
                throw new InvalidDataException($"RTEX mip {i} is {mips[i].Length} bytes, expected {expected}");
        }
        return new TextureFile { Format = format, Width = (int)width, Height = (int)height, Mips = mips };
    }
}

/// <summary>Bounds-checked little-endian reader over a span.</summary>
internal ref struct SpanReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _pos;

    public int Remaining => _data.Length - _pos;

    /// <summary>A u32 length or count that must fit in what is left of the data.</summary>
    public int Length()
    {
        var v = U32();
        if (v > (uint)Remaining) throw new InvalidDataException($"Length {v} runs past the end of the file");
        return (int)v;
    }

    public uint U32()
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        return v;
    }

    public byte U8() => Bytes(1)[0];

    public float F32() => BitConverter.Int32BitsToSingle((int)U32());

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining) throw new InvalidDataException("Unexpected end of file");
        var s = _data.Slice(_pos, count);
        _pos += count;
        return s;
    }

    public string Utf8()
    {
        return System.Text.Encoding.UTF8.GetString(Bytes(Length()));
    }
}
