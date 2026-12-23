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

    /// <summary>Walk up to <paramref name="distance"/> further along the path, around corners and up stairs.</summary>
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
                // Stopping on the middle of stairs counts for both floors.
                position = position with { Position = target.Position };
                _next++;
                continue;
            }
            // Less than this is only what rounding left over; moving by it could get lost in the position's own precision.
            if (!(distance > Close / 4)) return WalkResult.Walking;
            var step = Math.Min(left, distance);
            var moved = MapMover.Move(map, position, way * (step / left), path.Radius);
            var went = (moved.Position - position.Position).Length();
            position = moved;
            if (went < Math.Min(step * 0.01f, Close)) return WalkResult.Blocked;
            distance -= step;
        }
        return WalkResult.Arrived;
    }
}
