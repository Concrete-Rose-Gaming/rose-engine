using System.Numerics;

namespace Rose.Maps;

public enum PathStatus : byte
{
    /// <summary>Waiting its turn, or partly searched. Ask again next tick.</summary>
    Pending,
    Found,
    /// <summary>The two places are not connected, or one of them is not walkable. Known without searching.</summary>
    NoRoute,
    /// <summary>The search hit <see cref="PathServiceOptions.MaxTilesPerSearch"/>. The path leads to the closest place it reached, counting only distance across the map, not floors.</summary>
    Partial,
    Cancelled,
}

/// <summary>One asked-for route. Hold on to it and check <see cref="Status"/> each tick; walk it with <see cref="PathWalker"/>.</summary>
public sealed class PathRequest
{
    internal PathRequest(MapPosition from, MapPosition to, float radius) => (From, To, Radius) = (from, to, radius);

    public MapPosition From { get; }
    public MapPosition To { get; }
    public float Radius { get; }
    public PathStatus Status { get; internal set; }
    /// <summary>Straight walks from one to the next, starting from <see cref="From"/>. Empty until found.</summary>
    public IReadOnlyList<MapPosition> Waypoints { get; internal set; } = [];
    public bool HasPath => Status is PathStatus.Found or PathStatus.Partial;

    /// <summary>No longer needed. A finished request stays as it is.</summary>
    public void Cancel()
    {
        if (Status == PathStatus.Pending) Status = PathStatus.Cancelled;
    }
}

public sealed record PathServiceOptions
{
    /// <summary>
    /// Tiles all searches together may visit per tick (straightening counts too); what is left carries over to the next tick. This is what
    /// keeps a burst of long searches from eating the server's tick.
    /// </summary>
    public int TilesPerTick { get; init; } = 4000;
    /// <summary>Give up on one search after this many tiles and return the way to the closest place found.</summary>
    public int MaxTilesPerSearch { get; init; } = 100_000;
}

/// <summary>
/// Finds routes over a <see cref="TileMap"/>, across its floors, a bounded amount of work per tick. A* over
/// tiles in eight directions, then straightened into as few walks as fit. Requests are served in order.
/// Whether two places connect at all is worked out once up front, so an impossible request costs nothing.
/// One per zone, on the zone's thread.
/// </summary>
public sealed class PathService
{
    private const float Diagonal = 1.41421356f;
    // A hair over the true distance: of many equally short routes, explore one instead of all. Routes stay within 0.1% of the shortest.
    private const float Greed = 1.001f;
    /// <summary>Tolerance for standing flush against a wall. Stricter than the map's own, since walking never adds to an overlap.</summary>
    private const float Touching = 1f / 64;
    /// <summary>How many tiles ahead straightening looks.</summary>
    private const int LookAhead = 24;

    private readonly PathServiceOptions _options;
    private readonly int[] _regions;
    private readonly Queue<PathRequest> _queue = new();

    // Search state, reused. A node's cost and parent count only when its stamp is the current search's.
    private readonly float[] _cost;
    private readonly int[] _parent;
    private readonly uint[] _seen;
    private readonly uint[] _closed;
    private readonly PriorityQueue<int, float> _open = new();
    private readonly List<int> _tiles = new();
    private uint _stamp;
    private PathRequest? _active;
    private bool _searching;

    // Straightening state: the walks so far, where the last one ends, and which tile of the route that is.
    private List<MapPosition> _walks = new();
    private MapPosition _at;
    private int _atTile;
    private bool _arrived;
    private int _samples;

    private int _start, _goal, _closest, _visited;
    private TileCoord _goalTile;
    private float _closestDistance;

    public PathService(TileMap map, PathServiceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        Map = map;
        _options = options ?? new PathServiceOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.TilesPerTick, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxTilesPerSearch, 1, nameof(options));
        _regions = FindRegions(map);
        _cost = new float[map.NodeCount];
        _parent = new int[map.NodeCount];
        _seen = new uint[map.NodeCount];
        _closed = new uint[map.NodeCount];
    }

    public TileMap Map { get; }
    /// <summary>Requests not finished yet.</summary>
    public int Waiting => _queue.Count + (_active is null ? 0 : 1);
    /// <summary>Tiles visited by the last <see cref="Tick"/>.</summary>
    public int TilesLastTick { get; private set; }
    public long Completed { get; private set; }

    /// <summary>Whether you can walk from one to the other at all. Costs nothing.</summary>
    public bool Connected(MapPosition a, MapPosition b)
    {
        var (from, to) = (Map.Node(Map.TileAt(a)), Map.Node(Map.TileAt(b)));
        return from >= 0 && to >= 0 && _regions[from] != 0 && _regions[from] == _regions[to];
    }

    /// <summary>
    /// Ask for a route for a body of this size. Finished by a later <see cref="Tick"/>, except
    /// <see cref="PathStatus.NoRoute"/>, which is known at once.
    /// </summary>
    public PathRequest Request(MapPosition from, MapPosition to, float radius)
    {
        Map.CheckRadius(radius);
        var request = new PathRequest(from, to, radius);
        if (!Finite(from) || !Finite(to) || !Connected(from, to)) request.Status = PathStatus.NoRoute;
        else _queue.Enqueue(request);
        return request;
    }

    /// <summary>Do this tick's share of searching.</summary>
    public void Tick()
    {
        TilesLastTick = 0;
        while (TilesLastTick < _options.TilesPerTick)
        {
            if (_active is null)
            {
                if (!_queue.TryDequeue(out var next)) return;
                if (next.Status != PathStatus.Pending) continue;
                Begin(next);
            }
            if (_active!.Status != PathStatus.Pending) _active = null;
            else if (_searching)
            {
                if (Search()) BeginStraightening();
            }
            else if (StraightenSome()) Finish();
        }
    }

    private static bool Finite(MapPosition p) => float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y);

    private void Begin(PathRequest request)
    {
        _active = request;
        _searching = true;
        if (++_stamp == 0)
        {
            Array.Clear(_seen);
            Array.Clear(_closed);
            _stamp = 1;
        }
        _open.Clear();
        _visited = 0;
        _start = Map.Node(Map.TileAt(request.From));
        _goalTile = Map.TileAt(request.To);
        _goal = Map.Node(_goalTile);
        _closest = _start;
        _closestDistance = Distance(_start);
        Reach(_start, 0, -1);
    }

    /// <summary>Visit tiles until the goal, a limit, or this tick's budget. True when the search is over.</summary>
    private bool Search()
    {
        while (_open.TryDequeue(out var node, out _))
        {
            if (_closed[node] == _stamp) continue; // an older, longer way here
            _closed[node] = _stamp;
            _visited++;
            TilesLastTick++;
            var distance = Distance(node);
            if (distance < _closestDistance) (_closest, _closestDistance) = (node, distance);
            if (node == _goal) return true;
            if (_visited >= _options.MaxTilesPerSearch) return true;

            var cost = _cost[node];
            var steps = Map.OpenSteps(node);
            for (var d = 0; d < TileMap.Directions; d++)
                if ((steps >> d & 1) != 0) Reach(node + Map.NodeOffset(d), cost + (d < TileMap.NorthEast ? 1f : Diagonal), node);
            var otherHalf = Map.OtherHalf(node);
            if (otherHalf >= 0) Reach(otherHalf, cost, node);
            if (TilesLastTick >= _options.TilesPerTick) return false;
        }
        return true; // cannot happen while regions are right; ends the search rather than spinning
    }

    private void Reach(int node, float cost, int from)
    {
        if (_closed[node] == _stamp || _seen[node] == _stamp && _cost[node] <= cost) return;
        _seen[node] = _stamp;
        _cost[node] = cost;
        _parent[node] = from;
        _open.Enqueue(node, cost + Distance(node) * Greed);
    }

    /// <summary>Steps to the goal if nothing were in the way.</summary>
    private float Distance(int node)
    {
        var t = Map.Coord(node);
        var (dx, dy) = (Math.Abs(t.X - _goalTile.X), Math.Abs(t.Y - _goalTile.Y));
        return Math.Max(dx, dy) + (Diagonal - 1) * Math.Min(dx, dy);
    }

    private void BeginStraightening()
    {
        _searching = false;
        _arrived = _closed[_goal] == _stamp;
        _tiles.Clear();
        for (var n = _arrived ? _goal : _closest; n >= 0; n = _parent[n]) _tiles.Add(n);
        _tiles.Reverse();
        TilesLastTick += _tiles.Count / 16;
        _walks = new List<MapPosition>();
        _at = Map.Settle(_active!.From, _active.Radius);
        _atTile = 0;
        _samples = 0;
    }

    /// <summary>Turn the tile route into straight walks, as far as this tick's budget goes. True when done.</summary>
    private bool StraightenSome()
    {
        while (_atTile < _tiles.Count - 1)
        {
            if (TilesLastTick >= _options.TilesPerTick) return false;
            StraightenNext();
            // Standing somewhere is a much smaller check than visiting a tile.
            TilesLastTick += 1 + _samples / 8;
            _samples = 0;
        }
        return true;
    }

    private void StraightenNext()
    {
        var radius = _active!.Radius;
        var floor = Map.Coord(_tiles[_atTile]).Floor;
        var middle = Middle(_tiles[_atTile]);
        if (Map.Coord(_tiles[_atTile + 1]).Floor != floor)
        {
            // The middle of the stairs is where one floor becomes the other: walk to it, then carry on from the next floor.
            if (_at != middle) _walks.Add(middle);
            _at = Middle(_tiles[++_atTile]);
            return;
        }
        // From the middle of a tile the next one always works. From elsewhere it may not: then line up on this one first.
        var next = _at == middle ? _atTile + 1 : _atTile;
        for (var ahead = Math.Min(LookAhead, _tiles.Count - 1 - _atTile); ahead > 0; ahead /= 2)
        {
            if (Map.Coord(_tiles[_atTile + ahead]).Floor != floor || !WalksStraight(_at, Middle(_tiles[_atTile + ahead]), radius)) continue;
            next = _atTile + ahead;
            break;
        }
        _atTile = next;
        _at = Middle(_tiles[next]);
        _walks.Add(_at);
    }

    private void Finish()
    {
        var request = _active!;
        _active = null;
        // End exactly where asked when the body fits there, otherwise in the middle of that tile.
        var end = Map.Settle(request.To, request.Radius);
        if (_arrived && Map.Fits(end, request.Radius, Touching) && WalksStraight(_at, end, request.Radius))
        {
            // The last walk was only to a stop on the way if it can go straight to the end instead.
            var before = _walks.Count > 1 ? _walks[^2] : request.From;
            if (_walks.Count > 0 && before.Floor == end.Floor && _walks[^1].Floor == end.Floor && WalksStraight(before, end, request.Radius)) _walks[^1] = end;
            else if ((_walks.Count > 0 ? _walks[^1] : request.From) != end) _walks.Add(end);
        }
        else if (_walks.Count == 0 && _at != Middle(_tiles[^1])) _walks.Add(Middle(_tiles[^1]));
        request.Waypoints = _walks;
        request.Status = _arrived ? PathStatus.Found : PathStatus.Partial;
        Completed++;
    }

    private MapPosition Middle(int node)
    {
        var t = Map.Coord(node);
        return new MapPosition(Map.Center(t), t.Floor);
    }

    /// <summary>Whether a body can walk the straight line on one floor without touching anything.</summary>
    private bool WalksStraight(MapPosition from, MapPosition to, float radius)
    {
        var way = to.Position - from.Position;
        // Close enough together that a small body cannot slip through a closed corner between two looks.
        var spacing = Math.Min(Map.TileSize * 0.125f, (radius - TileMap.Skin) * 0.5f);
        var steps = Math.Max(1, (int)MathF.Ceiling(way.Length() / spacing));
        for (var s = 0; s <= steps; s++)
        {
            var p = from.Position + way * ((float)s / steps);
            _samples++;
            if (!Map.Fits(new MapPosition(p, from.Floor), radius, Touching) || Map.FloorAfterMove(p, from.Floor) != from.Floor) return false;
        }
        return true;
    }

    /// <summary>Number every group of tiles that connect, stairs included. 0 is not walkable.</summary>
    private static int[] FindRegions(TileMap map)
    {
        var regions = new int[map.NodeCount];
        var pending = new Stack<int>();
        var region = 0;
        for (var first = 0; first < regions.Length; first++)
        {
            if (regions[first] != 0 || !map.IsWalkable(map.Coord(first))) continue;
            regions[first] = ++region;
            pending.Push(first);
            while (pending.TryPop(out var node))
            {
                var steps = map.OpenSteps(node);
                for (var side = TileMap.North; side <= TileMap.West; side++)
                    if ((steps >> side & 1) != 0) Visit(node + map.NodeOffset(side));
                if (map.OtherHalf(node) is >= 0 and var other) Visit(other);
            }
        }
        return regions;

        void Visit(int node)
        {
            if (regions[node] != 0) return;
            regions[node] = region;
            pending.Push(node);
        }
    }
}
