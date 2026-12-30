using System.Numerics;
using Rose.Formats;

namespace Rose.Maps;

/// <summary>What a tile is. The values are the .rmap file's bytes.</summary>
public enum TileKind : byte
{
    /// <summary>Nothing here: no ground to stand on, and you can see through to the floor below.</summary>
    Void = 0,
    /// <summary>Ground to walk on.</summary>
    Ground = 1,
    /// <summary>A wall.</summary>
    Wall = 2,
    /// <summary>One tile of stairs climbing north: enter from the south on this floor, leave to the north on the floor above.</summary>
    StairsNorth = 3,
    /// <summary>One tile of stairs climbing east: enter from the west on this floor, leave to the east on the floor above.</summary>
    StairsEast = 4,
    /// <summary>One tile of stairs climbing south: enter from the north on this floor, leave to the south on the floor above.</summary>
    StairsSouth = 5,
    /// <summary>One tile of stairs climbing west: enter from the east on this floor, leave to the west on the floor above.</summary>
    StairsWest = 6,
}

/// <summary>A place in a zone: where, and on which floor (0 is the lowest).</summary>
/// <param name="Position">Where, in world units.</param>
/// <param name="Floor">Which floor. 0 is the lowest.</param>
public readonly record struct MapPosition(Vector2 Position, int Floor);

/// <summary>One tile of one floor. Y counts north.</summary>
/// <param name="X">Which column, counted east.</param>
/// <param name="Y">Which row, counted north.</param>
/// <param name="Floor">Which floor. 0 is the lowest.</param>
public readonly record struct TileCoord(int X, int Y, int Floor);

/// <summary>
/// A zone's tiles, ready to walk on: stacked floors of square tiles, centred on the world origin, +y north.
/// Immutable, so one map can be shared by the server, the client and every search.
/// <para>
/// Floors join only at stairs. A stairs tile takes up the same square on its own floor and the one above:
/// the lower half belongs to the lower floor and the upper half to the upper one, and walking over its middle
/// changes floor. Its sides are closed, except to a neighbouring stairs tile climbing the same way.
/// </para>
/// </summary>
public sealed class TileMap
{
    // Steps: the four sides, then the diagonals between them.
    /// <summary>The eight directions to step in: the four sides, then the corners.</summary>
    public const int North = 0, East = 1, South = 2, West = 3, NorthEast = 4, SouthEast = 5, SouthWest = 6, NorthWest = 7;
    /// <summary>How many directions there are.</summary>
    public const int Directions = 8;
    private static readonly sbyte[] Dx = [0, 1, 0, -1, 1, 1, -1, -1];
    private static readonly sbyte[] Dy = [1, 0, -1, 0, 1, -1, -1, 1];

    /// <summary>
    /// How far a body may dip into a tile before it counts as standing on it. Movement itself only allows half of
    /// this, and positions are rounded to 1/16 for the wire, so rounding never puts anyone inside a wall.
    /// </summary>
    public const float Skin = 1f / 8;

    /// <summary>The narrowest that a body may be: half its width.</summary>
    public const float MinRadius = 1f;

    private const byte UpperHalf = 0x80;
    private readonly byte[] _tiles;
    /// <summary>One bit per direction you can step in from this tile, staying on its floor.</summary>
    private readonly byte[] _open;
    private readonly int _floorTiles;

    /// <exception cref="InvalidDataException">The map is malformed, or has stairs that lead nowhere.</exception>
    /// <summary>A map to walk on. Throws an InvalidDataException when the file does not add up.</summary>
    /// <param name="file">The map as Forge built it.</param>
    public TileMap(MapFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        MapFile.CheckSize(file.Width, file.Height, file.Floors, file.TileSize);
        (Width, Height, Floors, TileSize) = (file.Width, file.Height, file.Floors, file.TileSize);
        _floorTiles = Width * Height;
        if (file.Tiles.Length != _floorTiles * Floors) throw new InvalidDataException($"Map has {file.Tiles.Length} tiles, expected {_floorTiles * Floors}");
        Origin = new Vector2(Width, Height) * (TileSize * -0.5f);
        _tiles = new byte[file.Tiles.Length];
        _open = new byte[file.Tiles.Length];
        var hash = 2166136261u;
        foreach (var part in (ReadOnlySpan<int>)[Width, Height, Floors, TileSize]) hash = (hash ^ (uint)part) * 16777619u;
        for (var i = 0; i < _tiles.Length; i++)
        {
            var kind = file.Tiles[i];
            if (kind > TileKind.StairsWest) throw new InvalidDataException($"Unknown tile {(byte)kind} at {Describe(Coord(i))}");
            hash = (hash ^ (byte)kind) * 16777619u;
            _tiles[i] = (byte)kind;
        }
        ContentHash = hash;
        PlaceUpperHalves();
        ConnectTiles();
        CheckStairsLeadSomewhere();
    }

    /// <summary>Tiles from west to east.</summary>
    public int Width { get; }
    /// <summary>Tiles from south to north.</summary>
    public int Height { get; }
    /// <summary>How many floors there are.</summary>
    public int Floors { get; }
    /// <summary>The side of a tile in world units.</summary>
    public int TileSize { get; }
    /// <summary>World position of the south-west corner.</summary>
    public Vector2 Origin { get; }
    /// <summary>Every tile of every floor. A node index is <c>(floor * Height + y) * Width + x</c>.</summary>
    public int NodeCount => _tiles.Length;
    /// <summary>Changes when any tile does. Client and server must agree on it, or prediction fights the server.</summary>
    public uint ContentHash { get; }

    /// <summary>Whether the map has this tile.</summary>
    /// <param name="t">The tile.</param>
    public bool Contains(TileCoord t) => (uint)t.X < (uint)Width && (uint)t.Y < (uint)Height && (uint)t.Floor < (uint)Floors;
    /// <summary>The tile's node index, or -1 outside the map.</summary>
    /// <param name="t">The tile.</param>
    public int Node(TileCoord t) => Contains(t) ? (t.Floor * Height + t.Y) * Width + t.X : -1;

    /// <summary>The tile that a node index stands for.</summary>
    /// <param name="node">An index from <see cref="Node"/>.</param>
    public TileCoord Coord(int node)
    {
        var (floor, rest) = Math.DivRem(node, _floorTiles);
        var (y, x) = Math.DivRem(rest, Width);
        return new TileCoord(x, y, floor);
    }

    /// <summary>What is there. Outside the map is <see cref="TileKind.Wall"/>; the upper half of stairs reports the stairs.</summary>
    /// <param name="t">The tile.</param>
    public TileKind this[TileCoord t] => Node(t) is >= 0 and var n ? Kind(n) : TileKind.Wall;

    /// <summary>True on the floor a flight of stairs leads up to, at the stairs' own square.</summary>
    /// <param name="t">The tile.</param>
    public bool IsUpperHalf(TileCoord t) => Node(t) is >= 0 and var n && (_tiles[n] & UpperHalf) != 0;

    /// <summary>Whether something can stand there. False outside the map.</summary>
    /// <param name="t">The tile.</param>
    public bool IsWalkable(TileCoord t) => Node(t) is >= 0 and var n && Walkable(n);

    /// <summary>Whether you can step from the tile in this direction without changing floor. Diagonals need the whole corner clear.</summary>
    /// <param name="from">The tile to step from.</param>
    /// <param name="direction">One of the eight, such as <see cref="North"/>.</param>
    public bool CanStep(TileCoord from, int direction) => Node(from) is >= 0 and var n && (_open[n] >> direction & 1) != 0;

    /// <summary>All of <see cref="CanStep"/> for a node, as one bit per direction.</summary>
    /// <param name="node">An index from <see cref="Node"/>.</param>
    public byte OpenSteps(int node) => _open[node];

    /// <summary>The same square's node on the other floor a stairs tile joins, or -1 when the node is not stairs.</summary>
    /// <param name="node">An index from <see cref="Node"/>.</param>
    public int OtherHalf(int node) => !IsStairs(Kind(node)) ? -1 : (_tiles[node] & UpperHalf) != 0 ? node - _floorTiles : node + _floorTiles;

    /// <summary>What to add to a node index for one step in a direction.</summary>
    /// <param name="direction">One of the eight, such as <see cref="North"/>.</param>
    public int NodeOffset(int direction) => Dy[direction] * Width + Dx[direction];

    /// <summary>The middle of a tile in the world.</summary>
    /// <param name="t">The tile.</param>
    public Vector2 Center(TileCoord t) => Origin + new Vector2(t.X + 0.5f, t.Y + 0.5f) * TileSize;

    /// <summary>The tile that a place is on. It can be outside the map.</summary>
    /// <param name="p">The place.</param>
    public TileCoord TileAt(MapPosition p) => new(Column(p.Position.X), Row(p.Position.Y), p.Floor);

    /// <summary>Whether a square body can stand here: every tile it touches is ground it could walk between.</summary>
    /// <param name="p">Where the middle of the body is.</param>
    /// <param name="radius">Half its width.</param>
    public bool Fits(MapPosition p, float radius) => Fits(p, radius, Skin);

    /// <summary>The same with your own tolerance for touching a neighbouring tile, up to <see cref="Skin"/>.</summary>
    /// <param name="p">Where the middle of the body is.</param>
    /// <param name="radius">Half its width.</param>
    /// <param name="tolerance">How far it may reach into the next tile.</param>
    public bool Fits(MapPosition p, float radius, float tolerance)
    {
        CheckRadius(radius);
        if (!float.IsFinite(p.Position.X) || !float.IsFinite(p.Position.Y)) return false;
        var (x0, x1) = (Column(p.Position.X - radius + tolerance), Column(p.Position.X + radius - tolerance));
        var (y0, y1) = (Row(p.Position.Y - radius + tolerance), Row(p.Position.Y + radius - tolerance));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var t = new TileCoord(x, y, p.Floor);
                if (!IsWalkable(t) || x < x1 && !CanStep(t, East) || y < y1 && !CanStep(t, North)) return false;
            }
        return true;
    }

    /// <summary>The same place, moved out of any wall beside it that the body dips into: standing flush, as if it had walked up.</summary>
    /// <param name="p">Where the middle of the body is.</param>
    /// <param name="radius">Half its width.</param>
    public MapPosition Settle(MapPosition p, float radius)
    {
        CheckRadius(radius);
        var t = TileAt(p);
        var room = TileSize * 0.5f - radius;
        var middle = Center(t);
        var (x, y) = (p.Position.X, p.Position.Y);
        if (!CanStep(t, East)) x = Math.Min(x, middle.X + room);
        if (!CanStep(t, West)) x = Math.Max(x, middle.X - room);
        if (!CanStep(t, North)) y = Math.Min(y, middle.Y + room);
        if (!CanStep(t, South)) y = Math.Max(y, middle.Y - room);
        return new MapPosition(new Vector2(x, y), p.Floor);
    }

    /// <summary>
    /// The middle of the closest walkable tile, on the same floor if it has any. Use it to place things.
    /// False only when nothing on the map is walkable.
    /// </summary>
    /// <param name="near">Where it would best be.</param>
    /// <param name="found">The place, when the result is true.</param>
    public bool TryFindNearest(MapPosition near, out MapPosition found)
    {
        var floor = Math.Clamp(near.Floor, 0, Floors - 1);
        var x = float.IsFinite(near.Position.X) ? Math.Clamp(Column(near.Position.X), 0, Width - 1) : Width / 2;
        var y = float.IsFinite(near.Position.Y) ? Math.Clamp(Row(near.Position.Y), 0, Height - 1) : Height / 2;
        for (var i = 0; i < Floors; i++)
        {
            // The floor asked for, then the lowest first.
            var f = i == 0 ? floor : i <= floor ? i - 1 : i;
            if (NearestOnFloor(x, y, f) is not { } t) continue;
            found = new MapPosition(Center(t), f);
            return true;
        }
        found = default;
        return false;
    }

    /// <summary>
    /// Bodies must be narrower than a tile: the middle of a stairs tile is where the floor changes, and a wider
    /// body would still overlap the tile before it.
    /// </summary>
    /// <param name="radius">Half the width of the body. A wrong one throws an ArgumentOutOfRangeException.</param>
    public void CheckRadius(float radius)
    {
        if (!(radius >= MinRadius && radius <= TileSize * 0.5f - Skin))
            throw new ArgumentOutOfRangeException(nameof(radius), $"A body's radius must be from {MinRadius} to just under half a tile ({TileSize * 0.5f - Skin}), got {radius}");
    }

    internal int Column(float x) => (int)Math.Clamp(MathF.Floor((x - Origin.X) / TileSize), -1f, Width);
    internal int Row(float y) => (int)Math.Clamp(MathF.Floor((y - Origin.Y) / TileSize), -1f, Height);

    /// <summary>
    /// The floor you are on after walking to <paramref name="position"/>: past the middle of a stairs tile it is
    /// the floor above, before it the floor below. Exactly on the middle, nothing changes.
    /// </summary>
    /// <param name="position">Where the walk ended.</param>
    /// <param name="floor">The floor it began on.</param>
    public int FloorAfterMove(Vector2 position, int floor)
    {
        var node = Node(new TileCoord(Column(position.X), Row(position.Y), floor));
        if (node < 0 || !IsStairs(Kind(node))) return floor;
        var up = UpDirection(Kind(node));
        var fromMiddle = Vector2.Dot(position - Center(Coord(node)), new Vector2(Dx[up], Dy[up]));
        return (_tiles[node] & UpperHalf) == 0 ? fromMiddle > 0 ? floor + 1 : floor
            : fromMiddle < 0 ? floor - 1 : floor;
    }

    /// <summary>Whether this is one of the four kinds of stairs.</summary>
    /// <param name="kind">What is on the tile.</param>
    public static bool IsStairs(TileKind kind) => kind is >= TileKind.StairsNorth and <= TileKind.StairsWest;
    /// <summary>The direction a stairs tile climbs in.</summary>
    /// <param name="stairs">One of the four kinds of stairs.</param>
    public static int UpDirection(TileKind stairs) => stairs - TileKind.StairsNorth;
    private static int Opposite(int side) => (side + 2) & 3;

    private TileKind Kind(int node) => (TileKind)(_tiles[node] & ~UpperHalf);
    private bool Walkable(int node) => Kind(node) is not (TileKind.Void or TileKind.Wall);

    private TileCoord? NearestOnFloor(int x, int y, int floor)
    {
        TileCoord? best = null;
        var bestDistance = int.MaxValue;
        for (var ring = 0; ring < Math.Max(Width, Height) && ring * ring < bestDistance; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx += Math.Abs(dy) == ring || ring == 0 ? 1 : ring * 2)
                {
                    var t = new TileCoord(x + dx, y + dy, floor);
                    var distance = dx * dx + dy * dy;
                    if (distance >= bestDistance || !IsWalkable(t)) continue;
                    (best, bestDistance) = (t, distance);
                }
        return best;
    }

    private void PlaceUpperHalves()
    {
        for (var i = 0; i < _tiles.Length; i++)
        {
            if ((_tiles[i] & UpperHalf) != 0 || !IsStairs(Kind(i))) continue;
            var above = i + _floorTiles;
            if (above >= _tiles.Length) throw new InvalidDataException($"Stairs on the top floor at {Describe(Coord(i))}: there is no floor above");
            if (_tiles[above] != (byte)TileKind.Void)
                throw new InvalidDataException($"Stairs at {Describe(Coord(i))} need an empty tile above them, found {Kind(above)}");
            _tiles[above] = (byte)(_tiles[i] | UpperHalf);
        }
    }

    private void ConnectTiles()
    {
        for (var i = 0; i < _tiles.Length; i++)
        {
            var t = Coord(i);
            for (var side = North; side <= West; side++)
            {
                var other = Node(new TileCoord(t.X + Dx[side], t.Y + Dy[side], t.Floor));
                if (other >= 0 && Walkable(i) && Walkable(other) && SideIsOpen(i, side, other) && SideIsOpen(other, Opposite(side), i))
                    _open[i] |= (byte)(1 << side);
            }
        }
        for (var i = 0; i < _tiles.Length; i++)
        {
            Diagonal(i, North, East, NorthEast);
            Diagonal(i, South, East, SouthEast);
            Diagonal(i, South, West, SouthWest);
            Diagonal(i, North, West, NorthWest);
        }
    }

    /// <summary>Open only when both ways around the corner are, so a body cutting across touches nothing closed.</summary>
    private void Diagonal(int node, int a, int b, int diagonal)
    {
        if (!Open(node, a) || !Open(node, b)) return;
        if (Open(node + NodeOffset(a), b) && Open(node + NodeOffset(b), a)) _open[node] |= (byte)(1 << diagonal);
    }

    private bool Open(int node, int side) => (_open[node] >> side & 1) != 0;

    private bool SideIsOpen(int node, int side, int neighbour)
    {
        if (!IsStairs(Kind(node))) return true;
        var up = UpDirection(Kind(node));
        var upper = (_tiles[node] & UpperHalf) != 0;
        if (side == up) return upper;
        if (side == Opposite(up)) return !upper;
        return _tiles[neighbour] == _tiles[node];
    }

    private void CheckStairsLeadSomewhere()
    {
        for (var i = 0; i < _tiles.Length; i++)
        {
            if (!IsStairs(Kind(i))) continue;
            var up = UpDirection(Kind(i));
            var upper = (_tiles[i] & UpperHalf) != 0;
            if (Open(i, upper ? up : Opposite(up))) continue;
            var stairs = Coord(upper ? i - _floorTiles : i);
            throw new InvalidDataException($"Stairs at {Describe(stairs)} have no ground to step onto at the {(upper ? "top" : "bottom")}");
        }
    }

    /// <summary>Counted from the top-left, the way level editors show it.</summary>
    private string Describe(TileCoord t) => $"column {t.X}, row {Height - 1 - t.Y} (from the top left), floor {t.Floor}";
}
