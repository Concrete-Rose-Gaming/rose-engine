using System.Text.Json;
using Rose.Formats;
using Rose.Maps;

namespace Rose.Forge;

/// <summary>
/// LDtk project (.ldtk) to a zone map (.rmap). One level becomes one zone; its IntGrid layers named
/// <c>Floor0</c>, <c>Floor1</c>, ... are the stacked floors, lowest first. The IntGrid value names say what a tile
/// is: <c>Ground</c>, <c>Wall</c>, <c>StairsNorth</c>, <c>StairsEast</c>, <c>StairsSouth</c>, <c>StairsWest</c> (the way
/// they climb); an unpainted cell is empty. Other layers are ignored, so art layers can live in the same file.
/// Settings: <c>level = Name</c> picks a level when the project has several.
/// </summary>
public sealed class LdtkImporter : IImporter
{
    private const string FloorPrefix = "Floor";

    public string Name => "ldtk";
    public int Version => 1;
    public AssetKind Kind => AssetKind.Map;
    public bool Handles(string path) => path.EndsWith(".ldtk", StringComparison.OrdinalIgnoreCase);

    public ImportOutput Import(ImportInput input)
    {
        MapFile file;
        try
        {
            using var json = JsonDocument.Parse(input.Source);
            file = Convert(json.RootElement, input.Meta.Settings.GetValueOrDefault("level"));
        }
        // Wrong shape, a missing field, or a number that does not fit.
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"not a readable LDtk project ({ex.Message})");
        }
        _ = new TileMap(file); // fails the build on stairs that lead nowhere
        using var ms = new MemoryStream();
        file.Write(ms);
        return new ImportOutput(ms.ToArray(), ".rmap");
    }

    private static MapFile Convert(JsonElement root, string? levelName)
    {
        if (root.TryGetProperty("externalLevels", out var external) && external.GetBoolean())
            throw new InvalidDataException("the project saves its levels as separate files: turn off \"Save levels to separate files\" in LDtk's project settings");
        var level = PickLevel(root, levelName);
        var floors = new SortedDictionary<int, JsonElement>();
        foreach (var layer in level.GetProperty("layerInstances").EnumerateArray())
        {
            if (layer.GetProperty("__type").GetString() != "IntGrid" || FloorNumber(layer.GetProperty("__identifier").GetString()) is not { } number) continue;
            if (!floors.TryAdd(number, layer)) throw new InvalidDataException($"two layers are both floor {number}");
        }
        if (floors.Count == 0) throw new InvalidDataException("no floors: add an IntGrid layer named Floor0 (then Floor1 above it, and so on)");
        if (floors.Keys.Last() != floors.Count - 1)
            throw new InvalidDataException($"floors must be numbered from 0 without gaps, found {string.Join(", ", floors.Keys)}");

        var (width, height, tileSize) = Shape(floors[0]);
        MapFile.CheckSize(width, height, floors.Count, tileSize);
        var tiles = new TileKind[width * height * floors.Count];
        foreach (var (floor, layer) in floors)
        {
            var name = layer.GetProperty("__identifier").GetString();
            if (Shape(layer) != (width, height, tileSize)) throw new InvalidDataException($"layer {name} has a different grid from Floor0");
            if (layer.GetProperty("__pxTotalOffsetX").GetInt32() != 0 || layer.GetProperty("__pxTotalOffsetY").GetInt32() != 0)
                throw new InvalidDataException($"layer {name} has a pixel offset; floors must line up");
            var kinds = Kinds(root, layer.GetProperty("layerDefUid").GetInt32(), name!);
            var cells = layer.GetProperty("intGridCsv");
            if (cells.GetArrayLength() != width * height) throw new InvalidDataException($"layer {name} has {cells.GetArrayLength()} cells, expected {width * height}");
            var i = 0;
            foreach (var cell in cells.EnumerateArray())
            {
                var value = cell.GetInt32();
                // LDtk goes top row first; the engine counts rows north from the bottom.
                var (row, x) = Math.DivRem(i++, width);
                if (value == 0) continue;
                if (!kinds.TryGetValue(value, out var kind))
                    throw new InvalidDataException($"layer {name}, column {x}, row {row}: value {value} is not one the layer defines");
                tiles[(floor * height + height - 1 - row) * width + x] = kind;
            }
        }
        return new MapFile { Width = width, Height = height, Floors = floors.Count, TileSize = tileSize, Tiles = tiles };
    }

    private static JsonElement PickLevel(JsonElement root, string? wanted)
    {
        var levels = root.GetProperty("levels").EnumerateArray().ToList();
        if (root.TryGetProperty("worlds", out var worlds))
            foreach (var world in worlds.EnumerateArray()) levels.AddRange(world.GetProperty("levels").EnumerateArray());
        var names = levels.Select(l => l.GetProperty("identifier").GetString()!).ToList();
        if (wanted is null)
            return levels.Count == 1 ? levels[0] : throw new InvalidDataException($"the project has {levels.Count} levels; pick one with 'level = Name' in the .meta ({string.Join(", ", names)})");
        var found = names.IndexOf(wanted);
        return found >= 0 ? levels[found] : throw new InvalidDataException($"no level named '{wanted}' ({string.Join(", ", names)})");
    }

    private static int? FloorNumber(string? name) =>
        name is not null && name.StartsWith(FloorPrefix, StringComparison.OrdinalIgnoreCase)
        && int.TryParse(name.AsSpan(FloorPrefix.Length).TrimStart('_'), System.Globalization.NumberStyles.None, null, out var n) ? n : null;

    private static (int Width, int Height, int TileSize) Shape(JsonElement layer) =>
        (layer.GetProperty("__cWid").GetInt32(), layer.GetProperty("__cHei").GetInt32(), layer.GetProperty("__gridSize").GetInt32());

    private static Dictionary<int, TileKind> Kinds(JsonElement root, int layerUid, string layerName)
    {
        var definition = root.GetProperty("defs").GetProperty("layers").EnumerateArray().First(l => l.GetProperty("uid").GetInt32() == layerUid);
        var kinds = new Dictionary<int, TileKind>();
        foreach (var v in definition.GetProperty("intGridValues").EnumerateArray())
        {
            var value = v.GetProperty("value").GetInt32();
            var name = v.GetProperty("identifier").GetString();
            // LDtk may restyle names (Stairs_north), so compare letters only.
            var letters = name?.Replace("_", "");
            var kind = Enum.GetValues<TileKind>().Where(k => k != TileKind.Void && string.Equals(k.ToString(), letters, StringComparison.OrdinalIgnoreCase)).ToList();
            if (kind.Count == 0)
                throw new InvalidDataException($"layer {layerName}: IntGrid value {value} is named '{name}'; use one of {string.Join(", ", Enum.GetNames<TileKind>().Skip(1))}");
            kinds[value] = kind[0];
        }
        return kinds;
    }
}
