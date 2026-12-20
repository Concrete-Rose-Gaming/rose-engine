using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>
/// Fighting in a town. Squads move along the streets and cannot shoot through the blocks between them, so a
/// fight for a city is many small fights. The side that defends starts among the houses.
/// </summary>
public sealed partial class Skirmish
{
    // The field as a fine grid, to find the way through the streets.
    private const float Cell = 12.5f;
    private int Wide => (int)(2 * Half.X / Cell);
    private int Deep => (int)(2 * Half.Y / Cell);
    private const byte Street = 1, Wall = 2, Curb = 4;
    private byte[] _cells = [];

    /// <summary>Empty when the battle is not for a town.</summary>
    public IReadOnlyList<Block> Blocks { get; private set; } = [];
    public IReadOnlyList<Street> Streets { get; private set; } = [];
    public bool IsCity => Blocks.Count > 0;

    /// <summary>How much of the field a town of some size takes up.</summary>
    public static (Vector2 Min, Vector2 Max) BoundsOf(TownSize size) => size switch
    {
        TownSize.City => (new(-1200, -800), new(1200, 420)),
        TownSize.Town => (new(-420, -390), new(420, 150)),
        TownSize.Village => (new(-290, -340), new(290, 150)),
        _ => default,
    };

    /// <param name="from">Where the attacker comes from on the map: plans are drawn with north up.</param>
    internal Skirmish WithTown(TownPlan plan, TownSize size, Vector2 from)
    {
        Field = FieldSize.Of(size);
        Vector2 Turned(Vector2 p) => new Vector2(p.X * from.Y - p.Y * from.X, Vector2.Dot(p, from)) + Field.TownMiddle;
        var (min, max) = BoundsOf(size);
        Blocks = plan.Blocks.Select(b => new Block(b.Select(Turned).ToArray()))
            .Where(b => b.Center.X > min.X && b.Center.X < max.X && b.Center.Y > min.Y && b.Center.Y < max.Y && b.Corners.All(c => c.Y < Field.Front)).ToArray();
        // Only the streets that still have houses beside them.
        Streets = plan.Streets.SelectMany(s => Runs(Cut(s.Line.Select(Turned).ToArray(), 20), p => Blocks.Any(b => b.IsNear(p, 45) && (b.Contains(p) || Vector2.Distance(b.Edge(p), p) < 45))).Select(line => new Street(line, s.Width))).ToArray();
        FindPlots();
        _cells = new byte[Wide * Deep];
        foreach (var street in Streets)
            for (var i = 1; i < street.Line.Length; i++)
            {
                Vector2[] piece = [street.Line[i - 1], street.Line[i]];
                var reach = street.Width / 2 + 3;
                foreach (var c in CellsAround(Vector2.Min(piece[0], piece[1]), Vector2.Max(piece[0], piece[1]), reach))
                    if ((_cells[c] & Street) == 0 && Near([piece], Middle(c), reach)) _cells[c] |= Street;
            }
        foreach (var b in Blocks)
            foreach (var c in CellsAround(b.Corners.Aggregate(Vector2.Min), b.Corners.Aggregate(Vector2.Max), 12))
            {
                var p = Middle(c);
                var off = b.Contains(p) ? 0 : Vector2.Distance(p, b.Edge(p));
                if (off < 12) _cells[c] |= Street;
                if (off < 10) _cells[c] |= Curb;
                if (off < 3) _cells[c] |= Wall;
            }
        // Rivers and interstates stop at the edge of town: the streets there are the real ones.
        Rivers = Rivers.SelectMany(l => Runs(l, p => !InCity(p))).Where(l => Vector2.Distance(l[0], l[^1]) > 5 * RiverWidth).ToArray();
        Roads = Roads.SelectMany(l => Runs(Cut(l, 15), p => !InCity(p))).Select(Joined).ToArray();
        FindPlaces();
        return this;
    }

    /// <summary>An interstate that stops at the edge of town runs on to the nearest street.</summary>
    private Vector2[] Joined(Vector2[] road)
    {
        Vector2 Street(Vector2 p) => Streets.SelectMany(s => s.Line).MinBy(q => Vector2.DistanceSquared(p, q));
        if (Street(road[0]) is var a && Vector2.Distance(a, road[0]) < 60) road = [a, .. road];
        if (Street(road[^1]) is var b && Vector2.Distance(b, road[^1]) < 60) road = [.. road, b];
        return road;
    }

    private static Vector2[] Cut(Vector2[] line, float step)
    {
        var points = new List<Vector2> { line[0] };
        for (var i = 1; i < line.Length; i++)
        {
            var pieces = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(line[i - 1], line[i]) / step));
            for (var k = 1; k <= pieces; k++) points.Add(Vector2.Lerp(line[i - 1], line[i], k / (float)pieces));
        }
        return points.ToArray();
    }

    /// <summary>The parts of a line where something holds.</summary>
    private static IEnumerable<Vector2[]> Runs(Vector2[] line, Func<Vector2, bool> keep)
    {
        var run = new List<Vector2>();
        foreach (var p in line)
        {
            if (keep(p)) { run.Add(p); continue; }
            if (run.Count > 1) yield return run.ToArray();
            run.Clear();
        }
        if (run.Count > 1) yield return run.ToArray();
    }

    private IEnumerable<int> CellsAround(Vector2 min, Vector2 max, float room)
    {
        var (from, to) = (CellAt(min - new Vector2(room)), CellAt(max + new Vector2(room)));
        for (var y = from / Wide; y <= to / Wide; y++)
            for (var x = from % Wide; x <= to % Wide; x++) yield return x + y * Wide;
    }

    private int CellAt(Vector2 p) => Math.Clamp((int)((p.X + Half.X) / Cell), 0, Wide - 1) + Math.Clamp((int)((p.Y + Half.Y) / Cell), 0, Deep - 1) * Wide;
    private Vector2 Middle(int cell) => new((cell % Wide + 0.5f) * Cell - Half.X, (cell / Wide + 0.5f) * Cell - Half.Y);

    /// <summary>On a street or in a block.</summary>
    public bool InCity(Vector2 p) => IsCity && MathF.Abs(p.X) < Half.X && MathF.Abs(p.Y) < Half.Y && (_cells[CellAt(p)] & Street) != 0;

    // Blocks by where they are, so that a question about one place does not go through the whole city.
    private const float Plot = 100;
    /// <summary>For each square of the field the blocks within reach of it, lowest number first.</summary>
    private int[][] _plots = [];
    private int PlotsWide => (int)(2 * Half.X / Plot);
    private int PlotsDeep => (int)(2 * Half.Y / Plot);

    private (int X, int Y) PlotAt(Vector2 p) => (Math.Clamp((int)((p.X + Half.X) / Plot), 0, PlotsWide - 1), Math.Clamp((int)((p.Y + Half.Y) / Plot), 0, PlotsDeep - 1));

    private void FindPlots()
    {
        const float reach = 15; // enough for anyone who is kept away from the walls
        var plots = Enumerable.Range(0, PlotsWide * PlotsDeep).Select(_ => new List<int>()).ToArray();
        for (var i = 0; i < Blocks.Count; i++)
        {
            var (from, to) = (PlotAt(Blocks[i].Corners.Aggregate(Vector2.Min) - new Vector2(reach)), PlotAt(Blocks[i].Corners.Aggregate(Vector2.Max) + new Vector2(reach)));
            for (var y = from.Y; y <= to.Y; y++)
                for (var x = from.X; x <= to.X; x++) plots[x + y * PlotsWide].Add(i);
        }
        _plots = plots.Select(p => p.ToArray()).ToArray();
    }

    private int[] PlotOf(Vector2 p) => PlotAt(p) is var (x, y) ? _plots[x + y * PlotsWide] : [];

    /// <summary>The block someone at p stands in, or -1.</summary>
    public int BlockAt(Vector2 p)
    {
        if (IsCity) foreach (var i in PlotOf(p)) if (Blocks[i].IsNear(p, 0) && Blocks[i].Contains(p)) return i;
        return -1;
    }

    /// <summary>Can someone at a see b, with no houses between? Up to two blocks do not count: the ones they are in.</summary>
    public bool Sees(Vector2 a, Vector2 b, int from = -1, int to = -1)
    {
        if (!IsCity) return true;
        var (one, two) = (PlotAt(Vector2.Min(a, b)), PlotAt(Vector2.Max(a, b)));
        var way = b - a;
        var length = Math.Max(0.01f, way.Length());
        for (var y = one.Y; y <= two.Y; y++)
            for (var x = one.X; x <= two.X; x++)
            {
                // Only the squares the line can touch.
                var off = new Vector2((x + 0.5f) * Plot, (y + 0.5f) * Plot) - Half - a;
                if (MathF.Abs(off.X * way.Y - off.Y * way.X) / length > Plot * 0.72f) continue;
                foreach (var i in _plots[x + y * PlotsWide]) if (i != from && i != to && Blocks[i].Blocks(a, b)) return false;
            }
        return true;
    }

    /// <summary>The same for squads, who look out from the edge of the block they hold.</summary>
    public bool Sees(Squad a, Squad b) => a.Flies || b.Flies || Sees(a.Position, b.Position, a.Block, b.Block);

    /// <summary>How far apart two squads are when they shoot. A squad in a block spreads along its edge.</summary>
    public float Gap(Squad a, Squad b) =>
        Math.Max(1, Vector2.Distance(a.Position, b.Position) - (a.Block < 0 ? 0 : Blocks[a.Block].Within(a.Position, b.Position)) - (b.Block < 0 ? 0 : Blocks[b.Block].Within(b.Position, a.Position)));

    // --- The way through the streets.

    /// <summary>Where to walk next to get to a place, or null if the way has not been worked out yet.</summary>
    private Vector2? Follow(Route r, Vector2 at, Vector2 to, ref int searches)
    {
        if (Clear(at, to)) { r.Way = null; return to; }
        if (r.Way is null || r.Age > 8 || Vector2.Distance(r.To, to) > 60 || (r.Way.Count > 0 && !Clear(at, r.Way[0])))
        {
            if (searches >= MostSearches) return r.Way is { Count: > 0 } old ? old[0] : null;
            searches++;
            (r.Way, r.To, r.Age) = (FindWay(at, to), to, 0);
        }
        // Cut the corners that can be cut.
        while (r.Way.Count > 1 && Clear(at, r.Way[1])) r.Way.RemoveAt(0);
        if (r.Way.Count == 1 && Vector2.Distance(at, r.Way[0]) < 5) return at; // as close as it gets
        return r.Way.Count > 0 ? r.Way[0] : at;
    }

    /// <summary>Is the straight way between two places free of houses?</summary>
    private bool Clear(Vector2 a, Vector2 b)
    {
        var steps = (int)(Vector2.Distance(a, b) / 6) + 1;
        for (var i = 1; i <= steps; i++) if ((_cells[CellAt(Vector2.Lerp(a, b, i / (float)steps))] & Wall) != 0) return false;
        return true;
    }

    // Kept between searches: there are many.
    [ThreadStatic] private static float[]? _cost;
    [ThreadStatic] private static int[]? _before;
    [ThreadStatic] private static PriorityQueue<int, float>? _open;

    private List<Vector2> FindWay(Vector2 from, Vector2 to)
    {
        if (_cost is null || _before is null || _cost.Length != _cells.Length) (_cost, _before) = (new float[_cells.Length], new int[_cells.Length]);
        var (cost, before) = (_cost, _before);
        Array.Fill(cost, float.MaxValue);
        var start = CellAt(from);
        if ((_cells[start] & Wall) != 0) start = Free(from);
        // To a block means to its nearest side.
        var block = BlockAt(to) is >= 0 and var n ? Blocks[n] : null;
        var end = block is null ? Free(to) : -1;
        var target = block?.Center ?? Middle(end);
        var room = block?.Reach ?? 0;
        // A little more than the straight way: it looks ahead first, and the detour it may miss is small.
        float Left(int c) => Math.Max(0, Vector2.Distance(Middle(c), target) - room) * 1.2f;
        var open = _open ??= new PriorityQueue<int, float>();
        open.Clear();
        (cost[start], before[start]) = (0, -1);
        open.Enqueue(start, Left(start));
        var last = start;
        while (open.TryDequeue(out var here, out _))
        {
            if (here == end || (block is not null && block.IsNear(Middle(here), 22) && Vector2.Distance(block.Edge(Middle(here)), Middle(here)) < 22)) { last = here; break; }
            var (x, y) = (here % Wide, here / Wide);
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if ((dx == 0 && dy == 0) || x + dx < 0 || x + dx >= Wide || y + dy < 0 || y + dy >= Deep) continue;
                    var next = here + dx + dy * Wide;
                    if ((_cells[next] & Wall) != 0 || (dx != 0 && dy != 0 && ((_cells[here + dx] | _cells[here + dy * Wide]) & Wall) != 0)) continue;
                    // The middle of the street rather than along the walls.
                    var sum = cost[here] + Cell * (dx != 0 && dy != 0 ? 1.414f : 1) * ((_cells[next] & Curb) != 0 ? 1.5f : 1);
                    if (sum >= cost[next]) continue;
                    (cost[next], before[next]) = (sum, here);
                    open.Enqueue(next, sum + Left(next));
                }
        }
        var way = new List<Vector2>();
        for (var c = last; c >= 0; c = before[c]) way.Add(Middle(c));
        way.Reverse();
        if (block is null && last == end && Vector2.Distance(way[^1], to) < Cell) way[^1] = to;
        return way;
    }

    /// <summary>The closest place to stand outside the walls.</summary>
    private int Free(Vector2 p) => Free(p, _ => true);

    private int Free(Vector2 p, Func<Vector2, bool> fits)
    {
        var middle = CellAt(p);
        if ((_cells[middle] & Wall) == 0 && fits(Middle(middle))) return middle;
        // Close by first. Whatever is nearer than the edge of what was searched is the closest of all.
        for (var room = Cell * 4; ; room *= 3)
        {
            var (best, least) = (middle, float.MaxValue);
            foreach (var i in CellsAround(p, p, room))
                if ((_cells[i] & Wall) == 0 && Vector2.DistanceSquared(Middle(i), p) is var d && d < least && fits(Middle(i))) (best, least) = (i, d);
            if (least <= (room - Cell) * (room - Cell) || room > 2 * Half.X) return best;
        }
    }

    /// <summary>Keep squads that were pushed aside out of the walls.</summary>
    private Vector2 OutOfWalls(Vector2 p, float room = 8)
    {
        if (!IsCity) return p;
        foreach (var i in PlotOf(p))
        {
            var b = Blocks[i];
            if (!b.IsNear(p, room)) continue;
            var edge = b.Edge(p);
            var inside = b.Contains(p);
            var d = Vector2.Distance(p, edge);
            if (!inside && d >= room) continue;
            var away = d < 0.01f ? Vector2.Normalize(p - b.Center) : (inside ? edge - p : p - edge) / d;
            p = edge + away * room;
        }
        return p;
    }

    // --- Blocks and who holds them.

    /// <summary>Go into a block next to the squad, if there is room and no enemy in it.</summary>
    private bool EnterBlock(Squad s, float reach)
    {
        var (best, spot, least) = (-1, 0, reach);
        for (var i = 0; i < Blocks.Count; i++)
        {
            var b = Blocks[i];
            if (!b.IsNear(s.Position, reach)) continue;
            var d = Vector2.Distance(b.Edge(s.Position), s.Position);
            if (d >= least || _squads.Any(o => o.IsOnField && o.Block == i && o.Side != s.Side)) continue;
            var free = Enumerable.Range(0, b.Spots.Count).Where(k => !_squads.Any(o => o.IsOnField && o.Block == i && o.Spot == k)).OrderBy(k => Vector2.Distance(b.Spots[k], s.Position)).Cast<int?>().FirstOrDefault();
            if (free is { } k) (best, spot, least) = (i, k, d);
        }
        if (best < 0) return false;
        (s.Block, s.Spot) = (best, spot);
        s.Position = s.Goal = Blocks[best].Spots[spot];
        s.Route.Way = null;
        foreach (var m in s.People) m.Post = null;
        return true;
    }

    /// <summary>Back out onto the street, on the side it wants to go.</summary>
    private void LeaveBlock(Squad s)
    {
        if (s.Block < 0) return;
        var b = Blocks[s.Block];
        s.Block = -1;
        s.Route.Way = null;
        var edge = Enumerable.Range(0, b.Corners.Length).Select(i => (b.Corners[i] + b.Corners[(i + 1) % b.Corners.Length]) / 2).MinBy(m => Vector2.Distance(m, s.Position) + Vector2.Distance(m, s.Goal));
        s.Position = Middle(Free(OutOfWalls(edge)));
    }

    // --- Where a formation can stand.

    private readonly Dictionary<(int, int, int), Vector2> _places = new();

    /// <summary>In a town the places of the grid move to the nearest street.</summary>
    private void FindPlaces()
    {
        for (var side = 0; side < 2; side++)
            for (var row = 0; row < Rows; row++)
                for (var column = 0; column < Columns; column++)
                    _places[(side, column, row)] = Middle(Free(GridAt(side, column, row), p => !_places.Values.Any(q => Vector2.Distance(p, q) < 40)));
    }
}
