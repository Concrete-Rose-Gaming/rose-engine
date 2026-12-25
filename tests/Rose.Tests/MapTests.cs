using System.Numerics;
using Rose.Formats;
using Rose.Maps;

namespace Rose.Tests;

/// <summary>Small maps drawn as text. Rows are listed north first; '.' ground, '#' wall, ' ' nothing, ^ &gt; v &lt; stairs climbing that way.</summary>
internal static class MapText
{
    public const int Tile = 32;

    public static MapFile File(params string[][] floors)
    {
        var (h, w) = (floors[0].Length, floors[0][0].Length);
        var tiles = new TileKind[w * h * floors.Length];
        for (var f = 0; f < floors.Length; f++)
            for (var row = 0; row < h; row++)
                for (var x = 0; x < w; x++)
                    tiles[(f * h + h - 1 - row) * w + x] = floors[f][row][x] switch
                    {
                        '.' => TileKind.Ground, '#' => TileKind.Wall, ' ' => TileKind.Void,
                        '^' => TileKind.StairsNorth, '>' => TileKind.StairsEast, 'v' => TileKind.StairsSouth, '<' => TileKind.StairsWest,
                        var c => throw new ArgumentException($"'{c}'"),
                    };
        return new MapFile { Width = w, Height = h, Floors = floors.Length, TileSize = Tile, Tiles = tiles };
    }

    public static TileMap Map(params string[][] floors) => new(File(floors));

    /// <summary>The middle of a tile, counting rows from the top like the drawings.</summary>
    public static MapPosition At(TileMap map, int x, int row, int floor = 0) => new(map.Center(new TileCoord(x, map.Height - 1 - row, floor)), floor);

    /// <summary>A bridge running west to east over a north-south passage.</summary>
    public static TileMap Bridge() => Map(
    [
        "...#...",
        ".>...<.",
        "...#...",
    ],
    [
        "       ",
        "  ...  ",
        "       ",
    ]);

    /// <summary>Random stacked floors with as many legal stairs as happen to fit.</summary>
    public static TileMap Random(Random random, int width, int height, int floors, double walls)
    {
        var tiles = new TileKind[width * height * floors];
        for (var i = 0; i < tiles.Length; i++)
            tiles[i] = random.NextDouble() < walls ? random.Next(2) == 0 ? TileKind.Wall : TileKind.Void : TileKind.Ground;
        MapFile Make(TileKind[] t) => new() { Width = width, Height = height, Floors = floors, TileSize = Tile, Tiles = t };
        for (var attempt = 0; attempt < width * height * (floors - 1) / 4; attempt++)
        {
            var i = random.Next(width * height * (floors - 1));
            var changed = (TileKind[])tiles.Clone();
            changed[i] = (TileKind)((int)TileKind.StairsNorth + random.Next(4));
            changed[i + width * height] = TileKind.Void;
            try { _ = new TileMap(Make(changed)); }
            catch (InvalidDataException) { continue; }
            tiles = changed;
        }
        return new TileMap(Make(tiles));
    }
}

public sealed class MapTests
{
    private const float R = 12;

    private static MapPosition Walk(TileMap map, MapPosition p, Vector2 step, int times)
    {
        for (var i = 0; i < times; i++) p = MapMover.Move(map, p, step, R);
        return p;
    }

    [Fact]
    public void FileRoundTripsAndRejectsDamage()
    {
        var file = MapText.File(["..", ".#"], ["  ", " ."]);
        using var ms = new MemoryStream();
        file.Write(ms);
        var bytes = ms.ToArray();
        var read = MapFile.Read(bytes);
        Assert.Equal(file.Tiles, read.Tiles);
        Assert.Equal((2, 2, 2, MapText.Tile), (read.Width, read.Height, read.Floors, read.TileSize));
        Assert.Equal(new TileMap(file).ContentHash, new TileMap(read).ContentHash);

        for (var n = 0; n < bytes.Length; n++)
            Assert.Throws<InvalidDataException>(() => MapFile.Read(bytes.AsSpan(0, n)));
        Assert.Throws<InvalidDataException>(() => MapFile.Read([.. bytes, 0]));
        foreach (var at in (int[])[8, 12, 16, 20])
        {
            var huge = (byte[])bytes.Clone();
            huge.AsSpan(at, 4).Fill(0xFF);
            Assert.Throws<InvalidDataException>(() => MapFile.Read(huge));
        }
        // Too long for positions to stay exact.
        Assert.Throws<InvalidDataException>(() => MapFile.CheckSize(2048, 1, 1, 128));
        bytes[^1] = 99;
        Assert.Throws<InvalidDataException>(() => new TileMap(MapFile.Read(bytes)));
    }

    [Fact]
    public void WallsAndLedgesStopYouAndYouSlideAlongThem()
    {
        var map = MapText.Map(["....", "..# ", "...."]);
        var start = MapText.At(map, 0, 1);
        var stopped = Walk(map, start, new Vector2(12, 0), 20);
        Assert.Equal(map.Center(new TileCoord(1, 1, 0)).X + 16 - R, stopped.Position.X);
        Assert.Equal(start.Position.Y, stopped.Position.Y);

        // Pushing diagonally into the wall still goes north, past the corner and on.
        var slid = Walk(map, stopped, new Vector2(8, 8), 20);
        Assert.Equal(map.Origin.X + 4 * 32 - R, slid.Position.X);
        Assert.Equal(map.Origin.Y + 3 * 32 - R, slid.Position.Y);

        // The empty tile in the middle row is a ledge, and the map's own edge is solid.
        var ledge = Walk(map, MapText.At(map, 3, 2), new Vector2(0, 12), 20);
        Assert.Equal(map.Origin.Y + 32 - R, ledge.Position.Y);
    }

    [Fact]
    public void ABigStepNeverPassesThroughAWall()
    {
        var map = MapText.Map([".....#....."]);
        var far = MapMover.Move(map, MapText.At(map, 0, 0), new Vector2(100_000, 0), R);
        Assert.Equal(map.Center(new TileCoord(4, 0, 0)).X + 16 - R, far.Position.X);
        Assert.Equal(far, MapMover.Move(map, far, new Vector2(float.NaN, 1), R));
        Assert.Equal(far, MapMover.Move(map, far, new Vector2(float.PositiveInfinity, 1), R));
    }

    [Fact]
    public void StairsTakeYouUpOverTheBridgeAndDownAgain()
    {
        var map = MapText.Bridge();
        var p = MapText.At(map, 0, 1);
        var floors = new List<int>();
        for (var i = 0; i < 60; i++)
        {
            p = MapMover.Move(map, p, new Vector2(7, 0), R);
            if (floors.Count == 0 || floors[^1] != p.Floor) floors.Add(p.Floor);
            Assert.True(map.Fits(p, R));
        }
        Assert.Equal([0, 1, 0], floors);
        Assert.Equal(map.Origin.X + 7 * 32 - R, p.Position.X);
        // And back the same way.
        p = Walk(map, p, new Vector2(-7, 0), 60);
        Assert.Equal((map.Origin.X + R, 0), (p.Position.X, p.Floor));
    }

    [Fact]
    public void TwoPeopleCanBeOnAndUnderTheBridgeAtTheSameSpot()
    {
        var map = MapText.Bridge();
        var under = MapText.At(map, 2, 1);
        var over = MapText.At(map, 2, 1, 1);
        // Below, the passage is open north and south; above, both sides are ledges.
        Assert.NotEqual(under.Position.Y, Walk(map, under, new Vector2(0, 9), 5).Position.Y);
        Assert.Equal(over.Position.Y + 16 - R, Walk(map, over, new Vector2(0, 9), 5).Position.Y);
        Assert.Equal(1, Walk(map, over, new Vector2(0, 9), 5).Floor);
    }

    [Fact]
    public void StairsCannotBeEnteredFromTheSideOrBehind()
    {
        var map = MapText.Bridge();
        var north = Walk(map, MapText.At(map, 1, 0), new Vector2(0, -9), 10);
        Assert.Equal(map.Origin.Y + 2 * 32 + R, north.Position.Y);
        // From underneath, walking at the back of the stairs.
        var behind = Walk(map, MapText.At(map, 2, 1), new Vector2(-9, 0), 10);
        Assert.Equal((map.Origin.X + 2 * 32 + R, 0), (behind.Position.X, behind.Floor));
        // Nor by squeezing in diagonally while hugging the corner.
        var corner = Walk(map, MapText.At(map, 0, 0), new Vector2(9, -9), 40);
        Assert.True(map.Fits(corner, R));
    }

    [Fact]
    public void WideStairsLetYouWalkSideBySide()
    {
        var map = MapText.Map(["...", "^^.", "..."], ["...", "  .", "   "]);
        Assert.True(map.CanStep(new TileCoord(0, 1, 0), TileMap.East));
        Assert.True(map.CanStep(new TileCoord(0, 1, 1), TileMap.East));
        Assert.False(map.CanStep(new TileCoord(1, 1, 0), TileMap.East));
        Assert.False(map.CanStep(new TileCoord(1, 1, 1), TileMap.East));
        var between = new MapPosition(MapText.At(map, 0, 2).Position + new Vector2(16, 0), 0);
        Assert.Equal(1, Walk(map, between, new Vector2(0, 9), 5).Floor);
    }

    [Theory]
    [InlineData("no floor above", new[] { ".^" }, null)]
    [InlineData("need an empty tile above", new[] { ".", "^", "." }, new[] { ".", ".", " " })]
    [InlineData("at the bottom", new[] { ".", "^", "#" }, new[] { ".", " ", " " })]
    [InlineData("at the top", new[] { ".", "^", "." }, new[] { "#", " ", " " })]
    public void BadStairsAreRefusedWithAReason(string reason, string[] ground, string[]? upper)
    {
        var ex = Assert.Throws<InvalidDataException>(() => upper is null ? MapText.Map(ground) : MapText.Map(ground, upper));
        Assert.Contains(reason, ex.Message);
    }

    [Fact]
    public void NearestFindsTheClosestOpenTile()
    {
        var map = MapText.Map(["####.", "#####", ".####"], ["     ", "     ", "     "]);
        Assert.True(map.TryFindNearest(MapText.At(map, 1, 1), out var found));
        Assert.Equal(MapText.At(map, 0, 2), found);
        Assert.True(map.TryFindNearest(new MapPosition(new Vector2(float.NaN, 1e9f), 77), out found)); // no open tile up there
        Assert.Equal(0, found.Floor);
        Assert.False(MapText.Map(["##"]).TryFindNearest(default, out _));
    }

    [Theory]
    [InlineData(0f), InlineData(0.9f), InlineData(15.9f), InlineData(float.NaN), InlineData(-3f)]
    public void BodiesMustBeNarrowerThanATile(float radius)
    {
        var map = MapText.Bridge();
        Assert.Throws<ArgumentOutOfRangeException>(() => MapMover.Move(map, MapText.At(map, 0, 0), Vector2.One, radius));
    }

    /// <summary>Whatever you do on whatever map, you are never inside anything, and floors change only on stairs.</summary>
    [Fact]
    public void RandomWalksNeverEndUpInAWall()
    {
        var random = new Random(5);
        for (var m = 0; m < 60; m++)
        {
            var map = MapText.Random(random, 12, 12, 3, 0.3);
            foreach (var radius in (float[])[5, 10.3f, 12, 15.875f])
            {
                if (!map.TryFindNearest(new MapPosition(map.Center(new TileCoord(random.Next(12), random.Next(12), 0)), random.Next(3)), out var p)) continue;
                var push = Vector2.Zero;
                for (var i = 0; i < 600; i++)
                {
                    if (i % 12 == 0) push = new Vector2(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1) * random.Next(1, 40);
                    var next = MapMover.Move(map, p, push, radius);
                    // The wire rounds positions; that must never wedge anyone.
                    next = next with { Position = new Vector2(MathF.Round(next.Position.X * 16) / 16, MathF.Round(next.Position.Y * 16) / 16) };
                    next = next with { Floor = map.FloorAfterMove(next.Position, next.Floor) };
                    if (!map.Fits(next, radius)) Assert.Fail($"map {m}, radius {radius}, step {i}: {p} + {push} -> {next}");
                    p = next;
                }
            }
        }
    }
}
