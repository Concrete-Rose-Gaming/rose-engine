using System.Numerics;

namespace Rose.Geometry;

/// <summary>
/// Flat polygon helpers for maps and extruded shapes. A polygon is a list of rings: the outer
/// boundary first, then holes. Rings are open (the last point is not a repeat of the first).
/// </summary>
public static class Polygon
{
    /// <summary>Area of one ring: positive when it winds counter-clockwise (+x right, +y up).</summary>
    /// <param name="ring">The corners in order.</param>
    public static float SignedArea(ReadOnlySpan<Vector2> ring)
    {
        if (ring.Length < 3) return 0f;
        // Relative to the first point, so rings far from the origin keep their precision.
        var o = ring[0];
        double sum = 0;
        for (var i = 1; i + 1 < ring.Length; i++)
            sum += Cross(ring[i] - o, ring[i + 1] - o);
        return (float)(sum * 0.5);
    }

    /// <summary>Area-weighted centre of one ring.</summary>
    /// <param name="ring">The corners in order. At least one.</param>
    public static Vector2 Centroid(ReadOnlySpan<Vector2> ring)
    {
        if (ring.IsEmpty) throw new ArgumentException("A ring needs points", nameof(ring));
        var o = ring[0];
        double area = 0, x = 0, y = 0;
        for (var i = 1; i + 1 < ring.Length; i++)
        {
            var a = ring[i] - o;
            var b = ring[i + 1] - o;
            double c = Cross(a, b);
            area += c;
            x += (a.X + b.X) * c;
            y += (a.Y + b.Y) * c;
        }
        if (Math.Abs(area) < 1e-12) return o;
        return o + new Vector2((float)(x / (3 * area)), (float)(y / (3 * area)));
    }

    /// <summary>Even-odd test over every ring, so points inside a hole are outside the polygon.</summary>
    /// <param name="rings">The outline, then any holes in it.</param>
    /// <param name="p">The point.</param>
    public static bool Contains(IReadOnlyList<Vector2[]> rings, Vector2 p)
    {
        var inside = false;
        foreach (var ring in rings)
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                var a = ring[i];
                var b = ring[j];
                if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
        return inside;
    }

    /// <summary>
    /// Ear clipping, with holes bridged into the outer ring. Returns counter-clockwise triangles
    /// as points, whichever way the input rings wind. Meant for load time: cost grows with the square of the point count.
    /// </summary>
    /// <param name="rings">The outline, then any holes in it.</param>
    public static List<Vector2> Triangulate(IReadOnlyList<Vector2[]> rings)
    {
        if (rings.Count == 0) return [];
        var loop = Oriented(rings[0], counterClockwise: true);
        // Rightmost hole first, so each bridge can only meet the outer ring or an already merged hole.
        foreach (var hole in rings.Skip(1).Where(h => h.Length >= 3).OrderByDescending(h => h.Max(p => p.X)))
            Bridge(loop, Oriented(hole, counterClockwise: false));

        var result = new List<Vector2>(Math.Max(0, (loop.Count - 2) * 3));
        var i = 0;
        var sinceEar = 0;
        while (loop.Count > 3)
        {
            var n = loop.Count;
            i %= n;
            var a = loop[(i + n - 1) % n];
            var b = loop[i];
            var c = loop[(i + 1) % n];
            var cross = Cross(b - a, c - b);
            // Zero-area corners carry no surface: drop the point without emitting a triangle. But a bridge's end is in the
            // loop twice, and dropping one of them would open the hole's seam, so those wait until nothing else is left.
            // If a full lap finds no ear the ring crosses itself; clip anyway rather than loop forever.
            var degenerate = MathF.Abs(cross) <= 1e-9f;
            var drop = degenerate && (a == c || sinceEar > n || loop.IndexOf(b) == loop.LastIndexOf(b));
            if (drop || (!degenerate && cross > 0 && IsEar(loop, a, b, c)) || sinceEar > n)
            {
                if (!degenerate) { result.Add(a); result.Add(b); result.Add(c); }
                loop.RemoveAt(i);
                sinceEar = 0;
                // Step past the neighbour, which spreads the cuts out and avoids long thin fans.
                i++;
                continue;
            }
            i++;
            sinceEar++;
        }
        if (loop.Count == 3 && MathF.Abs(Cross(loop[1] - loop[0], loop[2] - loop[1])) > 1e-9f) result.AddRange(loop);
        return result;
    }

    /// <summary>A copy of <paramref name="ring"/> wound the way asked.</summary>
    /// <param name="ring">The corners in order. They are not changed.</param>
    /// <param name="counterClockwise">Which way round the copy goes.</param>
    public static List<Vector2> Oriented(ReadOnlySpan<Vector2> ring, bool counterClockwise)
    {
        var list = new List<Vector2>(ring.Length);
        foreach (var p in ring) list.Add(p);
        if (SignedArea(ring) > 0 != counterClockwise) list.Reverse();
        return list;
    }

    private static bool IsEar(List<Vector2> loop, Vector2 a, Vector2 b, Vector2 c)
    {
        foreach (var p in loop)
        {
            if (p == a || p == b || p == c) continue; // bridges repeat points on purpose
            if (Cross(b - a, p - a) >= 0 && Cross(c - b, p - b) >= 0 && Cross(a - c, p - c) >= 0) return false;
        }
        return true;
    }

    /// <summary>Join a clockwise hole to the loop with a two-way bridge from its rightmost point.</summary>
    private static void Bridge(List<Vector2> loop, List<Vector2> hole)
    {
        var h = 0;
        for (var i = 1; i < hole.Count; i++) if (hole[i].X > hole[h].X) h = i;
        var from = hole[h];

        // Nearest loop point the hole can see, to its right: holes not merged yet all lie to the left.
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < loop.Count; i++)
        {
            var d = Vector2.DistanceSquared(loop[i], from);
            if (loop[i].X <= from.X || d >= bestDistance || !InCone(loop, i, from) || Blocked(loop, from, loop[i]) || Blocked(hole, from, loop[i])) continue;
            best = i;
            bestDistance = d;
        }
        if (best < 0) return; // the hole is not inside the outer ring: ignore it

        var insert = new List<Vector2>(hole.Count + 2);
        for (var k = 0; k <= hole.Count; k++) insert.Add(hole[(h + k) % hole.Count]);
        insert.Add(loop[best]);
        loop.InsertRange(best + 1, insert);
    }

    /// <summary>Is <paramref name="p"/> on the inner side of the corner at <paramref name="i"/>?</summary>
    private static bool InCone(List<Vector2> loop, int i, Vector2 p)
    {
        var a = loop[(i + loop.Count - 1) % loop.Count];
        var b = loop[i];
        var c = loop[(i + 1) % loop.Count];
        var afterFirst = Cross(b - a, p - b) > 0;
        var beforeSecond = Cross(c - b, p - b) > 0;
        return Cross(b - a, c - b) >= 0 ? afterFirst && beforeSecond : afterFirst || beforeSecond;
    }

    private static bool Blocked(List<Vector2> ring, Vector2 from, Vector2 to)
    {
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            if (a == from || b == from || a == to || b == to) continue;
            if (Cross(to - from, a - from) > 0 != Cross(to - from, b - from) > 0 &&
                Cross(b - a, from - a) > 0 != Cross(b - a, to - a) > 0) return true;
        }
        return false;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
