using Rose.Maps;

namespace Rose.Formats;

/// <summary>
/// Compiled zone map (.rmap): what each tile is, on each stacked floor. Loaded by the server (rules) and
/// the client (prediction, drawing), so both obey the same walls.
/// Layout (little endian): "RMAP" u32 version, u32 width, u32 height, u32 floors, u32 tileSize, then one
/// byte per tile: floor by floor from the ground up, south row first, west to east.
/// </summary>
public sealed class MapFile
{
    /// <summary>The first four bytes of a compiled map file.</summary>
    public const uint Magic = 0x50414D52; // "RMAP"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;
    /// <summary>The most tiles that a map may have from side to side, and from bottom to top.</summary>
    public const int MaxDimension = 2048;
    /// <summary>The most floors that a map may have.</summary>
    public const int MaxFloors = 16;
    /// <summary>The most tiles that a map may have on all its floors together.</summary>
    public const int MaxTiles = 4 * 1024 * 1024;
    /// <summary>World units along the longer side. Keeps positions exact to well under the wire's 1/16.</summary>
    public const int MaxExtent = 128 * 1024;
    /// <summary>The smallest side of a tile, in world units.</summary>
    public const int MinTileSize = 4;
    /// <summary>The biggest side of a tile, in world units.</summary>
    public const int MaxTileSize = 1024;

    /// <summary>Tiles west to east.</summary>
    public required int Width { get; init; }
    /// <summary>Tiles south to north.</summary>
    public required int Height { get; init; }
    /// <summary>How many floors there are. 0 is the lowest.</summary>
    public required int Floors { get; init; }
    /// <summary>World units along one side of a tile.</summary>
    public required int TileSize { get; init; }
    /// <summary>What is on each tile: row after row from the south, floor after floor from the lowest.</summary>
    public required TileKind[] Tiles { get; init; }

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Width);
        w.Write((uint)Height);
        w.Write((uint)Floors);
        w.Write((uint)TileSize);
        foreach (var t in Tiles) w.Write((byte)t);
    }

    /// <summary>Read a compiled map. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static MapFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RMAP file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RMAP version {version} unsupported (want {Version})");
        var (width, height, floors, tileSize) = (r.U32(), r.U32(), r.U32(), r.U32());
        CheckSize(width, height, floors, tileSize);
        var bytes = r.Bytes((int)(width * height * floors));
        if (r.Remaining != 0) throw new InvalidDataException($"{r.Remaining} stray bytes after the map");
        var tiles = new TileKind[bytes.Length];
        for (var i = 0; i < tiles.Length; i++) tiles[i] = (TileKind)bytes[i];
        return new MapFile { Width = (int)width, Height = (int)height, Floors = (int)floors, TileSize = (int)tileSize, Tiles = tiles };
    }

    /// <summary>Throw <see cref="InvalidDataException"/> unless a map of this shape is allowed.</summary>
    /// <param name="width">Tiles from west to east.</param>
    /// <param name="height">Tiles from south to north.</param>
    /// <param name="floors">How many floors.</param>
    /// <param name="tileSize">The side of a tile in world units.</param>
    public static void CheckSize(long width, long height, long floors, long tileSize)
    {
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension) throw new InvalidDataException($"Bad map size {width}x{height}: 1 to {MaxDimension} tiles per side");
        if (floors is < 1 or > MaxFloors) throw new InvalidDataException($"Bad floor count {floors}: 1 to {MaxFloors}");
        if (tileSize is < MinTileSize or > MaxTileSize) throw new InvalidDataException($"Bad tile size {tileSize}: {MinTileSize} to {MaxTileSize}");
        if (Math.Max(width, height) * tileSize > MaxExtent) throw new InvalidDataException($"Map is {Math.Max(width, height) * tileSize} units long, more than {MaxExtent}");
        if (width * height * floors > MaxTiles) throw new InvalidDataException($"Map has {width * height * floors} tiles, more than {MaxTiles}");
    }
}
