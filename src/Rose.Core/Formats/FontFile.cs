using System.Buffers.Binary;
using System.Text;

namespace Rose.Formats;

/// <summary>
/// Compiled font (.rfont): a TrueType or OpenType file, checked. Letters are drawn from it at the size they are needed.
/// Layout (little endian): "RFNT" u32 version, then u32 length and the font file.
/// </summary>
public sealed class FontFile
{
    /// <summary>The first four bytes of a compiled font file.</summary>
    public const uint Magic = 0x544E4652; // "RFNT"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;

    /// <summary>The font as it was: a TrueType or OpenType file.</summary>
    public required byte[] Data { get; init; }

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Data.Length);
        w.Write(Data);
    }

    /// <summary>Read a compiled font. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static FontFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RFNT file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RFNT version {version} unsupported (want {Version})");
        var bytes = r.Bytes(r.Length()).ToArray();
        if (r.Remaining != 0) throw new InvalidDataException($"{r.Remaining} stray bytes after the font");
        Check(bytes);
        return new FontFile { Data = bytes };
    }

    /// <summary>
    /// Throw <see cref="InvalidDataException"/> unless this is one font with the tables text needs, all inside the file.
    /// The code that draws the letters trusts the tables, so a cut-off download has to be caught here.
    /// </summary>
    /// <param name="d">The bytes of the font.</param>
    public static void Check(ReadOnlySpan<byte> d)
    {
        if (d.StartsWith("ttcf"u8)) throw new InvalidDataException("this is a collection of several fonts. Save the one you want as a .ttf file.");
        if (d.StartsWith("wOFF"u8) || d.StartsWith("wOF2"u8)) throw new InvalidDataException("this is a web font. Use the .ttf or .otf file of the font.");
        if (d.Length < 12 || !(d.StartsWith("OTTO"u8) || d.StartsWith("true"u8) || BinaryPrimitives.ReadUInt32BigEndian(d) == 0x00010000))
            throw new InvalidDataException("not a TrueType or OpenType font");
        var count = BinaryPrimitives.ReadUInt16BigEndian(d[4..]);
        if (12 + count * 16 > d.Length) throw new InvalidDataException("the font file is cut short");
        var found = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var entry = d.Slice(12 + i * 16, 16);
            var name = Encoding.ASCII.GetString(entry[..4]);
            var (offset, length) = (BinaryPrimitives.ReadUInt32BigEndian(entry[8..]), BinaryPrimitives.ReadUInt32BigEndian(entry[12..]));
            if ((long)offset + length > d.Length) throw new InvalidDataException("the font file is cut short");
            if (length > 0) found.Add(name);
        }
        foreach (var needed in new[] { "cmap", "head", "hhea", "hmtx", "maxp" })
            if (!found.Contains(needed)) throw new InvalidDataException($"the font has no '{needed}' table");
        if (!found.Contains("CFF ") && !(found.Contains("glyf") && found.Contains("loca")))
            throw new InvalidDataException("the font has no outlines the engine can draw (it may hold only pictures)");
    }
}
