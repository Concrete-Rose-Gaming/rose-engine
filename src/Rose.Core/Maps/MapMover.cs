using System.Numerics;

namespace Rose.Maps;

/// <summary>
/// Walking on a <see cref="TileMap"/>: square bodies stop at walls and ledges, slide along them, and change
/// floor on stairs. Uses only basic float arithmetic, so client prediction and the server agree bit for bit.
/// </summary>
public static class MapMover
{
    /// <summary>One call never goes further than this many tiles; a longer move is cut short.</summary>
    public const int MaxTilesPerMove = 64;

    /// <summary>
    /// Walk by <paramref name="delta"/>. A body that starts somewhere it cannot stand does not move:
    /// place it with <see cref="TileMap.TryFindNearest"/> first.
    /// </summary>
    /// <param name="map">The map to walk on.</param>
    /// <param name="from">Where the body is.</param>
    /// <param name="delta">How far to go.</param>
    /// <param name="radius">Half the width of the body.</param>
    /// <returns>Where it ends up, which can be on another floor.</returns>
    public static MapPosition Move(TileMap map, MapPosition from, Vector2 delta, float radius)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!float.IsFinite(delta.X) || !float.IsFinite(delta.Y) || delta == Vector2.Zero || !map.Fits(from, radius)) return from;
        var limit = (float)MaxTilesPerMove * map.TileSize;
        var longest = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        if (longest > limit) (delta, longest) = (delta * (limit / longest), limit);
        // Short steps, so a body meets at most one new row and column at a time and never skips a floor change.
        var steps = Math.Max(1, (int)MathF.Ceiling(longest / (map.TileSize * 0.25f)));
        var step = delta / steps;
        var (x, y, floor) = (from.Position.X, from.Position.Y, from.Floor);
        for (var i = 0; i < steps; i++)
        {
            if (step.X != 0) x = Slide(map, x, y, step.X, radius, floor, horizontal: true);
            if (step.Y != 0) y = Slide(map, y, x, step.Y, radius, floor, horizontal: false);
            floor = map.FloorAfterMove(new Vector2(x, y), floor);
        }
        return new MapPosition(new Vector2(x, y), floor);
    }

    /// <summary>Move along one axis (<paramref name="along"/>), stopping flush against the first closed side.</summary>
    private static float Slide(TileMap map, float along, float across, float step, float radius, int floor, bool horizontal)
    {
        var forward = step > 0;
        var reach = forward ? radius : -radius;
        int Line(float v) => horizontal ? map.Column(v) : map.Row(v);
        int CrossLine(float v) => horizontal ? map.Row(v) : map.Column(v);
        TileCoord Tile(int line, int cross) => horizontal ? new TileCoord(line, cross, floor) : new TileCoord(cross, line, floor);

        // Dipping into a tile by less than the skin does not count as being on it, but a step may not add to it:
        // the wire's rounding needs that room.
        var before = Line(along + reach - (forward ? TileMap.Skin : -TileMap.Skin));
        var after = Line(along + step + reach);
        if (after == before) return along + step;

        var ahead = horizontal ? forward ? TileMap.East : TileMap.West : forward ? TileMap.North : TileMap.South;
        var sideways = horizontal ? TileMap.North : TileMap.East;
        var (first, last) = (CrossLine(across - radius + TileMap.Skin / 2), CrossLine(across + radius - TileMap.Skin / 2));
        for (var c = first; c <= last; c++)
        {
            // Enter every new tile from the one behind it, and end up on tiles that are open to each other.
            if (map.CanStep(Tile(before, c), ahead) && (c == last || map.CanStep(Tile(after, c), sideways))) continue;
            var origin = horizontal ? map.Origin.X : map.Origin.Y;
            var edge = origin + (forward ? after : before) * map.TileSize;
            return forward ? Math.Max(along, edge - radius) : Math.Min(along, edge + radius);
        }
        return along + step;
    }
}
