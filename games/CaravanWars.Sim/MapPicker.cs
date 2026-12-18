using System.Numerics;
using Rose;

namespace CaravanWars.Sim;

/// <summary>Finds which raised province a line of sight hits first, counting both tops and side walls.</summary>
public static class MapPicker
{
    /// <param name="heights">Top height of each province, by index.</param>
    public static Province? Pick(ProvinceMap map, ReadOnlySpan<float> heights, Ray ray)
    {
        Province? best = null;
        var nearest = float.MaxValue;
        var origin = new Vector2(ray.Origin.X, ray.Origin.Z);
        var direction = new Vector2(ray.Direction.X, ray.Direction.Z);
        foreach (var p in map.Provinces)
        {
            var top = heights[p.Index];
            if (ray.TryHitHeight(top, out var t) && t < nearest)
            {
                var hit = ray.At(t);
                if (p.Contains(new Vector2(hit.X, hit.Z))) (best, nearest) = (p, t);
            }
            foreach (var rings in p.Polygons)
                foreach (var ring in rings)
                    for (var i = 0; i < ring.Length; i++)
                    {
                        // Where the ray crosses this edge seen from above, then check the height there.
                        var a = ring[i];
                        var edge = ring[(i + 1) % ring.Length] - a;
                        var det = Cross(direction, edge);
                        if (MathF.Abs(det) < 1e-9f) continue;
                        var along = Cross(a - origin, edge) / det;
                        var u = Cross(a - origin, direction) / det;
                        if (along <= 0 || along >= nearest || u < 0 || u > 1) continue;
                        var y = ray.Origin.Y + ray.Direction.Y * along;
                        if (y >= 0 && y <= top) (best, nearest) = (p, along);
                    }
        }
        return best;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
