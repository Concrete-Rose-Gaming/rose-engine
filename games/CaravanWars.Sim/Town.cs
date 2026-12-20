using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>A street of a town: its middle line, and how wide it is, in metres.</summary>
public readonly record struct Street(Vector2[] Line, float Width);

/// <summary>A city block: the houses between a few streets. Squads hold it as a whole and fire from its edges.</summary>
public sealed class Block
{
    public Block(Vector2[] corners)
    {
        Corners = corners;
        var (area, middle) = (0f, Vector2.Zero);
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            var cross = a.X * b.Y - b.X * a.Y;
            area += cross / 2;
            middle += (a + b) * cross;
        }
        Area = MathF.Abs(area);
        Center = middle / (6 * area);
        if (!Contains(Center)) Center = Deepest();
        Reach = corners.Max(c => Vector2.Distance(c, Center));
        Spots = Places();
        Posts = Windows().ToArray();
    }

    public Vector2[] Corners { get; }
    public Vector2 Center { get; }
    public float Area { get; }
    /// <summary>From the middle to the farthest corner.</summary>
    public float Reach { get; }
    /// <summary>Where the squads in it gather: room for one in a small block, for up to three in a large one.</summary>
    public IReadOnlyList<Vector2> Spots { get; }

    /// <summary>Windows and roof edges that look out on the streets, one for each soldier.</summary>
    public IReadOnlyList<Vector2> Posts { get; }

    public bool Contains(Vector2 p)
    {
        var inside = false;
        for (int i = 0, k = Corners.Length - 1; i < Corners.Length; k = i++)
        {
            var (a, b) = (Corners[i], Corners[k]);
            if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>The point of its edge closest to p.</summary>
    public Vector2 Edge(Vector2 p)
    {
        var (best, least) = (Corners[0], float.MaxValue);
        for (var i = 0; i < Corners.Length; i++)
        {
            var (a, way) = (Corners[i], Corners[(i + 1) % Corners.Length] - Corners[i]);
            var q = a + way * Math.Clamp(Vector2.Dot(p - a, way) / Math.Max(0.01f, way.LengthSquared()), 0, 1);
            var d = Vector2.DistanceSquared(p, q);
            if (d < least) (best, least) = (q, d);
        }
        return best;
    }

    public bool IsNear(Vector2 p, float distance) => Vector2.DistanceSquared(p, Center) < (Reach + distance) * (Reach + distance);

    /// <summary>Does the straight line from a to b pass through?</summary>
    public bool Blocks(Vector2 a, Vector2 b)
    {
        var way = b - a;
        var t = Math.Clamp(Vector2.Dot(Center - a, way) / Math.Max(0.01f, way.LengthSquared()), 0, 1);
        return IsNear(a + way * t, 0) && (FirstCrossing(a, b) is not null || Contains(a));
    }

    /// <summary>How much of the way from a, inside, to b lies within the block.</summary>
    public float Within(Vector2 a, Vector2 b) => (FirstCrossing(a, b) ?? 1) * Vector2.Distance(a, b);

    private float? FirstCrossing(Vector2 a, Vector2 b)
    {
        float? first = null;
        var d = b - a;
        for (var i = 0; i < Corners.Length; i++)
        {
            var (p, e) = (Corners[i], Corners[(i + 1) % Corners.Length] - Corners[i]);
            var cross = d.X * e.Y - d.Y * e.X;
            if (MathF.Abs(cross) < 0.0001f) continue;
            var w = p - a;
            var (t, u) = ((w.X * e.Y - w.Y * e.X) / cross, (w.X * d.Y - w.Y * d.X) / cross);
            if (t is >= 0 and <= 1 && u is >= 0 and <= 1 && t < (first ?? 2)) first = t;
        }
        return first;
    }

    private Vector2 Deepest()
    {
        var (min, max) = (Corners.Aggregate(Vector2.Min), Corners.Aggregate(Vector2.Max));
        var (best, most) = (Corners[0], -1f);
        for (var i = 1; i < 12; i++)
            for (var k = 1; k < 12; k++)
            {
                var p = min + (max - min) * new Vector2(i, k) / 12;
                if (Contains(p) && Vector2.Distance(p, Edge(p)) is var d && d > most) (best, most) = (p, d);
            }
        return best;
    }

    /// <summary>Places to shoot from: all along the outer houses, and a second row behind them.</summary>
    private IEnumerable<Vector2> Windows()
    {
        foreach (var deep in new[] { 6f, 15f })
            for (var i = 0; i < Corners.Length; i++)
            {
                var (a, b) = (Corners[i], Corners[(i + 1) % Corners.Length]);
                var way = Vector2.Normalize(b - a);
                var count = (int)((Vector2.Distance(a, b) - 2 * deep) / 8);
                for (var k = 0; k <= count; k++)
                {
                    var on = a + way * (deep + k * 8);
                    var side = new Vector2(-way.Y, way.X) * deep;
                    if (Contains(on + side)) yield return on + side;
                    else if (Contains(on - side)) yield return on - side;
                }
            }
    }

    private Vector2[] Places()
    {
        var count = Area < 17_000 ? 1 : Area < 33_000 ? 2 : 3;
        if (count == 1) return [Center];
        // Along its longest side.
        var along = Enumerable.Range(0, Corners.Length).Select(i => Corners[(i + 1) % Corners.Length] - Corners[i]).MaxBy(e => e.LengthSquared());
        var gap = along.Length() / count;
        along = Vector2.Normalize(along);
        var spots = Enumerable.Range(0, count).Select(i => Center + along * (i - (count - 1) / 2f) * gap).ToArray();
        return spots.All(Contains) ? spots : [Center];
    }
}

/// <summary>The streets and blocks of one zone, north up. Real ones where the map files have them.</summary>
public sealed class TownPlan
{
    public List<Street> Streets { get; } = new();
    public List<Vector2[]> Blocks { get; } = new();

    /// <summary>Plans by county code and zone.</summary>
    public static Dictionary<(int Fips, int Zone), TownPlan> Read(string text)
    {
        var plans = new Dictionary<(int, int), TownPlan>();
        TownPlan? plan = null;
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int Number(int i) => i < f.Length && int.TryParse(f[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new InvalidDataException($"Bad street line '{line}'");
            Vector2[] Points(int from) => f[from..].Select(p => ProvinceMap.Point(p) * 100).ToArray();
            switch (f[0])
            {
                case "zone":
                    plan = new TownPlan();
                    if (!plans.TryAdd((Number(1), Number(2)), plan)) throw new InvalidDataException($"'{line}' is listed twice");
                    break;
                case "street" when plan is not null && f.Length >= 4: plan.Streets.Add(new Street(Points(2), Number(1))); break;
                case "block" when plan is not null && f.Length >= 4: plan.Blocks.Add(Points(1)); break;
                default: throw new InvalidDataException($"Bad street line '{line}'");
            }
        }
        return plans;
    }
}
