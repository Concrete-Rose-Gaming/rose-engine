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
    public const uint Magic = 0x50414D52; // "RMAP"
    public const uint Version = 1;
    public const int MaxDimension = 2048;
    public const int MaxFloors = 16;
    public const int MaxTiles = 4 * 1024 * 1024;
    /// <summary>World units along the longer side. Keeps positions exact to well under the wire's 1/16.</summary>
    public const int MaxExtent = 128 * 1024;
    public const int MinTileSize = 4;
    public const int MaxTileSize = 1024;

    /// <summary>Tiles west to east.</summary>
    public required int Width { get; init; }
    /// <summary>Tiles south to north.</summary>
    public required int Height { get; init; }
    public required int Floors { get; init; }
    /// <summary>World units along one side of a tile.</summary>
    public required int TileSize { get; init; }
    public required TileKind[] Tiles { get; init; }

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
    public static void CheckSize(long width, long height, long floors, long tileSize)
    {
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension) throw new InvalidDataException($"Bad map size {width}x{height}: 1 to {MaxDimension} tiles per side");
        if (floors is < 1 or > MaxFloors) throw new InvalidDataException($"Bad floor count {floors}: 1 to {MaxFloors}");
        if (tileSize is < MinTileSize or > MaxTileSize) throw new InvalidDataException($"Bad tile size {tileSize}: {MinTileSize} to {MaxTileSize}");
        if (Math.Max(width, height) * tileSize > MaxExtent) throw new InvalidDataException($"Map is {Math.Max(width, height) * tileSize} units long, more than {MaxExtent}");
        if (width * height * floors > MaxTiles) throw new InvalidDataException($"Map has {width * height * floors} tiles, more than {MaxTiles}");
    }
}
