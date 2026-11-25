using System.Buffers.Binary;

namespace Rose.Formats;

public enum TexturePixelFormat : uint
{
    /// <summary>8-bit RGBA, byte order R,G,B,A, premultiplied alpha.</summary>
    Rgba8Premultiplied = 1,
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
        var width = checked((int)r.U32());
        var height = checked((int)r.U32());
        var mipCount = r.U32();
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) throw new InvalidDataException($"Bad texture size {width}x{height}");
        if (mipCount is 0 or > 15) throw new InvalidDataException($"Bad mip count {mipCount}");
        var mips = new byte[mipCount][];
        for (var i = 0; i < mipCount; i++)
            mips[i] = r.Bytes(checked((int)r.U32())).ToArray();
        if (format == TexturePixelFormat.Rgba8Premultiplied && mips[0].Length != width * height * 4)
            throw new InvalidDataException("RTEX mip 0 size does not match dimensions");
        return new TextureFile { Format = format, Width = width, Height = height, Mips = mips };
    }
}

/// <summary>Bounds-checked little-endian reader over a span.</summary>
internal ref struct SpanReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _pos;

    public int Remaining => _data.Length - _pos;

    public uint U32()
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        return v;
    }

    public byte U8() => Bytes(1)[0];

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining) throw new InvalidDataException("Unexpected end of file");
        var s = _data.Slice(_pos, count);
        _pos += count;
        return s;
    }

    public string Utf8()
    {
        var len = checked((int)U32());
        return System.Text.Encoding.UTF8.GetString(Bytes(len));
    }
}
