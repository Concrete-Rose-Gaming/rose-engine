using System.Numerics;
using Rose.Maps;

namespace Rose.Tests;

public sealed class PathTests
{
    private const float R = 12;

    private static PathRequest Solve(PathService paths, MapPosition from, MapPosition to, float radius = R)
    {
        var request = paths.Request(from, to, radius);
        for (var i = 0; i < 10_000 && request.Status == PathStatus.Pending; i++) paths.Tick();
        return request;
    }

    private static MapPosition Follow(TileMap map, PathRequest path, float speed, MapPosition start)
    {
        var walker = default(PathWalker);
        var p = start;
        for (var i = 0; i < 100_000; i++)
        {
            var result = walker.Walk(map, path, ref p, speed);
            Assert.True(map.Fits(p, path.Radius), $"walked into something at {p}");
            if (result == WalkResult.Arrived) return p;
            Assert.True(result == WalkResult.Walking, $"blocked at {p} on the way to {path.Waypoints[walker.Next]}, speed {speed}, radius {path.Radius}, from {start}, via {string.Join(" ", path.Waypoints)}, tile {map[map.TileAt(p)]} upper {map.IsUpperHalf(map.TileAt(p))}, fractional {p.Position.X - 48:R},{p.Position.Y - 80:R}");
        }
        throw new Exception("never arrived");
    }

    [Fact]
    public void AnOpenFieldIsOneStraightWalk()
    {
        var map = MapText.Map(["......", "......", "......"]);
        var to = new MapPosition(MapText.At(map, 5, 0).Position + new Vector2(3, -2), 0);
        var path = Solve(new PathService(map), MapText.At(map, 0, 2), to);
        Assert.Equal(PathStatus.Found, path.Status);
        Assert.Equal([to], path.Waypoints);
    }

    [Fact]
    public void ThePathToTheDeckTakesTheStairs()
    {
        var map = MapText.Bridge();
        var paths = new PathService(map);
        var deck = MapText.At(map, 3, 1, 1);
        // Standing right under the deck, the way up is around by the stairs.
        var path = Solve(paths, MapText.At(map, 3, 1), deck);
        Assert.Equal(PathStatus.Found, path.Status);
        Assert.Contains(path.Waypoints, w => map.IsUpperHalf(map.TileAt(w with { Floor = 1 })));
        Assert.Equal(deck, Follow(map, path, 6, path.From));
        // Straight across underneath stays on the ground.
        var under = Solve(paths, MapText.At(map, 2, 0), MapText.At(map, 4, 2));
        Assert.All(under.Waypoints, w => Assert.Equal(0, w.Floor));
    }

    [Fact]
    public void PlacesThatDoNotConnectAreKnownAtOnce()
    {
        var map = MapText.Map(["..#..", "..#.."], ["     ", " .   "]);
        var paths = new PathService(map);
        Assert.Equal(PathStatus.NoRoute, paths.Request(MapText.At(map, 0, 0), MapText.At(map, 4, 0), R).Status);
        Assert.Equal(PathStatus.NoRoute, paths.Request(MapText.At(map, 0, 0), MapText.At(map, 2, 0), R).Status);
        Assert.Equal(PathStatus.NoRoute, paths.Request(MapText.At(map, 0, 0), MapText.At(map, 1, 1, 1), R).Status);
        Assert.Equal(PathStatus.NoRoute, paths.Request(MapText.At(map, 0, 0), new MapPosition(new Vector2(float.NaN), 0), R).Status);
        Assert.Equal(PathStatus.NoRoute, paths.Request(MapText.At(map, 0, 0), new MapPosition(default, 9), R).Status);
        Assert.Equal(0, paths.Waiting);
    }

    [Fact]
    public void ATickNeverSearchesMuchMoreThanItsShare()
    {
        var map = new TileMap(new Rose.Formats.MapFile { Width = 200, Height = 200, Floors = 1, TileSize = 32, Tiles = Enumerable.Range(0, 40_000).Select(i => i / 200 % 4 == 2 && i % 200 != (i / 200 % 8 == 2 ? 0 : 199) ? TileKind.Wall : TileKind.Ground).ToArray() });
        var paths = new PathService(map, new PathServiceOptions { TilesPerTick = 500 });
        var requests = Enumerable.Range(0, 5).Select(_ => paths.Request(MapText.At(map, 0, 199), MapText.At(map, 199, 0), R)).ToList();
        requests[1].Cancel();
        var ticks = 0;
        while (paths.Waiting > 0)
        {
            paths.Tick();
            // A search stops on the dot; only the straightening of a finished path (its length) can go over.
            Assert.InRange(paths.TilesLastTick, 0, 500 + 12_000);
            Assert.True(++ticks < 5000);
        }
        Assert.True(ticks > 100);
        Assert.Equal(PathStatus.Cancelled, requests[1].Status);
        Assert.All(requests.Where(r => r != requests[1]), r => Assert.Equal(PathStatus.Found, r.Status));
        Assert.Equal(4, paths.Completed);
    }

    [Fact]
    public void AHugeSearchGivesTheWayToTheClosestPlace()
    {
        var map = new TileMap(new Rose.Formats.MapFile { Width = 100, Height = 100, Floors = 1, TileSize = 32, Tiles = Enumerable.Repeat(TileKind.Ground, 10_000).ToArray() });
        var paths = new PathService(map, new PathServiceOptions { MaxTilesPerSearch = 20 });
        var path = Solve(paths, MapText.At(map, 0, 0), MapText.At(map, 99, 0));
        Assert.Equal(PathStatus.Partial, path.Status);
        var end = Follow(map, path, 10, path.From);
        Assert.True(end.Position.X > path.From.Position.X + 32 * 10);
    }

    [Fact]
    public void StandingStillIsAPath()
    {
        var map = MapText.Bridge();
        var here = MapText.At(map, 0, 0);
        var path = Solve(new PathService(map), here, here);
        Assert.Equal(PathStatus.Found, path.Status);
        Assert.Equal(here, Follow(map, path, 5, here));
    }

    /// <summary>
    /// On random stacked maps: a route is found exactly when a plain flood fill says there is one, it is no longer
    /// than the shortest tile route, and a body of any size and speed can walk it from anywhere in the first tile.
    /// </summary>
    [Fact]
    public void RandomRoutesAreShortAndWalkable()
    {
        var random = new Random(9);
        int found = 0, climbed = 0;
        for (var m = 0; m < 120; m++)
        {
            var map = MapText.Random(random, 16, 16, 3, 0.15 + random.NextDouble() * 0.3);
            var paths = new PathService(map, new PathServiceOptions { TilesPerTick = random.Next(1, 200) });
            var steps = new List<(int To, float Cost)>?[map.NodeCount];
            var open = Enumerable.Range(0, map.NodeCount).Where(n => map.IsWalkable(map.Coord(n))).ToList();
            for (var r = 0; r < 12; r++)
            {
                var radius = ((float[])[4, 10.3f, 12, 15.5f])[r % 4];
                var (a, b) = (open[random.Next(open.Count)], open[random.Next(open.Count)]);
                MapPosition Near(int node)
                {
                    var t = map.Coord(node);
                    var p = new MapPosition(map.Center(t) + new Vector2(random.Next(-15, 16), random.Next(-15, 16)), t.Floor);
                    return map.Fits(p, radius) && map.FloorAfterMove(p.Position, p.Floor) == p.Floor ? p : p with { Position = map.Center(t) };
                }
                var (from, to) = (Near(a), Near(b));
                var shortest = Dijkstra(map, steps, a, b);
                var path = Solve(paths, from, to, radius);
                Assert.Equal(shortest is null ? PathStatus.NoRoute : PathStatus.Found, path.Status);
                if (shortest is null) continue;
                found++;
                var length = 0f;
                var at = from.Position;
                foreach (var w in path.Waypoints) { length += (w.Position - at).Length(); at = w.Position; }
                // Two tiles of slack: the ends are not in the middle of their tiles.
                Assert.True(length <= shortest.Value * 32 * 1.002f + 64, $"map {m}: {length} px for {shortest * 32} px of tiles");
                if (path.Waypoints.Any(w => w.Floor != from.Floor)) climbed++;
                foreach (var speed in (float[])[1.7f, 12f, 50f])
                {
                    var end = Follow(map, path, speed, from);
                    Assert.True((end.Position - to.Position).Length() < 0.1f || !map.Fits(to, radius));
                }
            }
        }
        Assert.True(found > 300 && climbed > 40, $"{found} found, {climbed} changed floor");
    }

    /// <summary>Where a body nearly as wide as a tile can step from here, checked by trying the walk.</summary>
    private static List<(int To, float Cost)> StepsFrom(TileMap map, int node)
    {
        var steps = new List<(int, float)>();
        var t = map.Coord(node);
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var next = map.Node(new TileCoord(t.X + dx, t.Y + dy, t.Floor));
                if (next < 0 || next == node) continue;
                var step = new Vector2(dx, dy) * 32;
                if (Enumerable.Range(1, 16).All(i => map.Fits(new MapPosition(map.Center(t) + step * i / 16, t.Floor), 15.8f))) steps.Add((next, step.Length() / 32));
            }
        if (map.OtherHalf(node) is >= 0 and var half) steps.Add((half, 0));
        return steps;
    }

    private static float? Dijkstra(TileMap map, List<(int To, float Cost)>?[] steps, int from, int to)
    {
        var best = new Dictionary<int, float> { [from] = 0 };
        var open = new PriorityQueue<int, float>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var n, out var cost))
        {
            if (n == to) return cost;
            if (cost > best[n]) continue;
            foreach (var (next, length) in steps[n] ??= StepsFrom(map, n)) Relax(next, cost + length);
        }
        return null;

        void Relax(int n, float cost)
        {
            if (best.TryGetValue(n, out var old) && old <= cost) return;
            best[n] = cost;
            open.Enqueue(n, cost);
        }
    }
}
