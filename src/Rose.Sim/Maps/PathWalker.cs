using System.Numerics;

namespace Rose.Maps;

public enum WalkResult : byte
{
    Walking,
    Arrived,
    /// <summary>Something is in the way. Ask for a new path from here.</summary>
    Blocked,
}

/// <summary>Follows a found path. Keep one beside the entity: it only remembers which waypoint is next.</summary>
public struct PathWalker
{
    private const float Close = 1f / 64;
    private int _next;

    /// <summary>Index of the waypoint being walked to.</summary>
    public readonly int Next => _next;

    /// <summary>
    /// Walk up to <paramref name="distance"/> further along the path, around corners and up stairs. Keep the position
    /// as it comes back, unrounded: the path is walked to finer steps than the wire carries.
    /// </summary>
    public WalkResult Walk(TileMap map, PathRequest path, ref MapPosition position, float distance)
    {
        if (!path.HasPath) throw new InvalidOperationException($"No path to walk: it is {path.Status}");
        while (_next < path.Waypoints.Count)
        {
            var target = path.Waypoints[_next];
            var way = target.Position - position.Position;
            var left = way.Length();
            if (left <= Close)
            {
                // The middle of stairs is on both floors: be on the one the path says.
                var upOrDown = map.OtherHalf(map.Node(map.TileAt(target)));
                if (position.Floor != target.Floor && (upOrDown < 0 || map.Coord(upOrDown).Floor != position.Floor)) return WalkResult.Blocked;
                position = target;
                _next++;
                continue;
            }
            // Less than this is only what rounding left over; moving by it could get lost in the position's own precision.
            if (!(distance > Close / 4)) return WalkResult.Walking;
            var step = Math.Min(left, distance);
            var moved = MapMover.Move(map, position, way * (step / left), path.Radius);
            if (!Progress(position, moved, step))
            {
                // Caught on a corner by a hair, nearly head-on: line up with the waypoint sideways first.
                var across = Math.Abs(way.X) < Math.Abs(way.Y) ? new Vector2(way.X, 0) : new Vector2(0, way.Y);
                var length = across.Length();
                if (length > 0) moved = MapMover.Move(map, position, across * (Math.Min(length, step) / length), path.Radius);
                if (moved == position) return WalkResult.Blocked;
            }
            if (!Finite(moved)) return WalkResult.Blocked;
            position = moved;
            distance -= step;
        }
        return WalkResult.Arrived;
    }

    private static bool Progress(MapPosition from, MapPosition to, float step) =>
        to.Floor != from.Floor || (to.Position - from.Position).Length() >= Math.Min(step * 0.01f, Close);

    private static bool Finite(MapPosition p) => float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y);
}
