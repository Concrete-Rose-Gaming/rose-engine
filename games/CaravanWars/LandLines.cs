using System.Numerics;
using CaravanWars.Sim;
using Rose.Geometry;

namespace CaravanWars;

/// <summary>Lays roads and rivers over the raised counties: they ramp up cliffs instead of vanishing into them.</summary>
internal sealed class LandLines(ProvinceMap map, float[] tops)
{
    private const float Step = 1f;
    /// <summary>Climb per km. Steeper ramps hug the cliffs; gentler ones reach further out from them.</summary>
    private const float Slope = 3f;

    private Province? _last;

    public float HeightAt(Vector2 p)
    {
        if (_last is null || !_last.Contains(p)) _last = map.At(p);
        return _last is null ? 0f : tops[_last.Index];
    }

    /// <summary>Evenly spaced points along a line, each with a height that clears the land under the whole width.</summary>
    public List<Vector3> Drape(Vector2[] line, float width)
    {
        var flat = Infrastructure.Walk(line, Step).ToList();
        var height = new float[flat.Count];
        for (var i = 0; i < flat.Count; i++)
        {
            var side = Side(flat, i) * (width * 0.5f + 0.6f);
            height[i] = Math.Max(HeightAt(flat[i]), Math.Max(HeightAt(flat[i] + side), HeightAt(flat[i] - side)));
        }
        for (var i = 1; i < height.Length; i++) height[i] = Math.Max(height[i], height[i - 1] - Slope * Vector2.Distance(flat[i], flat[i - 1]));
        for (var i = height.Length - 2; i >= 0; i--) height[i] = Math.Max(height[i], height[i + 1] - Slope * Vector2.Distance(flat[i], flat[i + 1]));
        return flat.Select((p, i) => new Vector3(p.X, height[i], p.Y)).ToList();
    }

    public static void AddRibbon(MeshBuilder b, List<Vector3> path, float width, float above, Vector4 color)
    {
        var flat = path.Select(p => new Vector2(p.X, p.Z)).ToList();
        for (var i = 0; i + 1 < path.Count; i++)
        {
            var (l0, r0) = Edges(i);
            var (l1, r1) = Edges(i + 1);
            b.AddTriangle(l0, l1, r1, color);
            b.AddTriangle(l0, r1, r0, color);
        }

        (Vector3 Left, Vector3 Right) Edges(int i)
        {
            var s = Side(flat, i) * (width * 0.5f);
            var up = path[i] + new Vector3(0, above, 0);
            return (up + new Vector3(s.X, 0, s.Y), up - new Vector3(s.X, 0, s.Y));
        }
    }

    /// <summary>Unit vector to the left of the direction of travel.</summary>
    private static Vector2 Side(List<Vector2> line, int i)
    {
        var d = line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)];
        var length = d.Length();
        return length < 1e-5f ? Vector2.UnitY : new Vector2(-d.Y, d.X) / length;
    }
}
