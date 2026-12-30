using System.Numerics;
using System.Runtime.InteropServices;

namespace Rose.Geometry;

/// <summary>One mesh vertex, 28 bytes. Keep in sync with the vertex attributes in MeshRenderer and mesh.vert.hlsl.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Normal">The direction that the surface faces. Its length is 1.</param>
/// <param name="Color">Its colour, packed as <see cref="MeshBuilder.Pack"/> does.</param>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct MeshVertex(Vector3 Position, Vector3 Normal, uint Color);

/// <summary>Geometry on the CPU: vertices plus a 32-bit triangle index list.</summary>
/// <param name="Vertices">The corners.</param>
/// <param name="Indices">Three numbers of corners for each triangle, clockwise seen from the front.</param>
public sealed record MeshData(MeshVertex[] Vertices, uint[] Indices);

/// <summary>
/// Builds meshes in code. World space is left-handed (+x right, +y up, +z forward), and a triangle
/// faces the side it looks clockwise from; back faces are not drawn. Flat shapes given as
/// <see cref="Vector2"/> lie on the ground: x stays x, y becomes z.
/// </summary>
public sealed class MeshBuilder
{
    private readonly List<MeshVertex> _vertices = new();
    private readonly List<uint> _indices = new();

    /// <summary>How many corners there are so far.</summary>
    public int VertexCount => _vertices.Count;
    /// <summary>How many triangles there are so far.</summary>
    public int TriangleCount => _indices.Count / 3;

    /// <summary>What was added so far, as a mesh. The builder can go on after it.</summary>
    public MeshData Build() => new(_vertices.ToArray(), _indices.ToArray());

    /// <summary>Pack a 0..1 colour the way <see cref="MeshVertex.Color"/> stores it (R in the low byte).</summary>
    /// <param name="color">Red, green, blue and how solid it is, each from 0 to 1.</param>
    public static uint Pack(Vector4 color)
    {
        var c = Vector4.Clamp(color, Vector4.Zero, Vector4.One) * 255f + new Vector4(0.5f);
        return (uint)c.X | (uint)c.Y << 8 | (uint)c.Z << 16 | (uint)c.W << 24;
    }

    /// <summary>One flat-shaded triangle, clockwise seen from its front.</summary>
    /// <param name="a">The first corner.</param>
    /// <param name="b">The second corner.</param>
    /// <param name="c">The third corner.</param>
    /// <param name="color">The colour, each number from 0 to 1.</param>
    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 color) => AddTriangle(a, b, c, color, color, color);

    /// <summary>One flat-shaded triangle with a colour at each corner, clockwise seen from its front. One without an area is left out.</summary>
    /// <param name="a">The first corner.</param>
    /// <param name="b">The second corner.</param>
    /// <param name="c">The third corner.</param>
    /// <param name="colorA">The colour at the first.</param>
    /// <param name="colorB">The colour at the second.</param>
    /// <param name="colorC">The colour at the third.</param>
    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 colorA, Vector4 colorB, Vector4 colorC)
    {
        var cross = Vector3.Cross(b - a, c - a);
        var length = cross.Length();
        if (length < 1e-12f) return;
        var n = cross / length;
        var first = (uint)_vertices.Count;
        _vertices.Add(new MeshVertex(a, n, Pack(colorA)));
        _vertices.Add(new MeshVertex(b, n, Pack(colorB)));
        _vertices.Add(new MeshVertex(c, n, Pack(colorC)));
        _indices.Add(first);
        _indices.Add(first + 1);
        _indices.Add(first + 2);
    }

    /// <summary>One flat quad, corners clockwise seen from its front.</summary>
    /// <param name="a">The first corner.</param>
    /// <param name="b">The second corner.</param>
    /// <param name="c">The third corner.</param>
    /// <param name="d">The fourth corner.</param>
    /// <param name="colorA">The colour at the first.</param>
    /// <param name="colorB">The colour at the second.</param>
    /// <param name="colorC">The colour at the third.</param>
    /// <param name="colorD">The colour at the fourth.</param>
    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 colorA, Vector4 colorB, Vector4 colorC, Vector4 colorD)
    {
        AddTriangle(a, b, c, colorA, colorB, colorC);
        AddTriangle(a, c, d, colorA, colorC, colorD);
    }

    /// <summary>A polygon lying at height <paramref name="y"/>, facing up.</summary>
    /// <param name="rings">The outline, then any holes in it, as x and z.</param>
    /// <param name="y">The height it lies at.</param>
    /// <param name="color">Its colour.</param>
    public void AddPolygon(IReadOnlyList<Vector2[]> rings, float y, Vector4 color)
    {
        var points = Polygon.Triangulate(rings);
        for (var i = 0; i + 2 < points.Count; i += 3)
            AddTriangle(Ground(points[i], y), Ground(points[i + 2], y), Ground(points[i + 1], y), color);
    }

    /// <summary>
    /// A polygon pulled up into a block: its top, and walls that fade from <paramref name="wallTop"/>
    /// to <paramref name="wallBottom"/>. The underside is left open because a map is never seen from below.
    /// </summary>
    /// <param name="rings">The outline, then any holes in it, as x and z.</param>
    /// <param name="bottom">The height of its underside.</param>
    /// <param name="top">The height of its top.</param>
    /// <param name="topColor">The colour of the top.</param>
    /// <param name="wallTop">The colour of the walls at the top.</param>
    /// <param name="wallBottom">The colour of the walls at the bottom.</param>
    public void AddPrism(IReadOnlyList<Vector2[]> rings, float bottom, float top, Vector4 topColor, Vector4 wallTop, Vector4 wallBottom)
    {
        AddPolygon(rings, top, topColor);
        for (var r = 0; r < rings.Count; r++)
        {
            // Outer ring counter-clockwise, holes clockwise: the solid is always on the left.
            var ring = Polygon.Oriented(rings[r], counterClockwise: r == 0);
            for (var i = 0; i < ring.Count; i++)
            {
                var p = ring[i];
                var q = ring[(i + 1) % ring.Count];
                AddQuad(Ground(p, bottom), Ground(p, top), Ground(q, top), Ground(q, bottom), wallBottom, wallTop, wallTop, wallBottom);
            }
        }
    }

    /// <summary>A flat band of <paramref name="width"/> just inside the polygon's edges, for borders and highlights.</summary>
    /// <param name="rings">The outline, then any holes in it, as x and z.</param>
    /// <param name="y">The height it lies at.</param>
    /// <param name="width">How wide the band is.</param>
    /// <param name="color">Its colour.</param>
    public void AddBorder(IReadOnlyList<Vector2[]> rings, float y, float width, Vector4 color)
    {
        for (var r = 0; r < rings.Count; r++)
        {
            var ring = Polygon.Oriented(rings[r], counterClockwise: r == 0);
            for (var i = ring.Count - 1; i >= 0 && ring.Count > 3; i--)
                if (ring[i] == ring[(i + 1) % ring.Count]) ring.RemoveAt(i);
            var n = ring.Count;
            var inner = new Vector2[n];
            for (var i = 0; i < n; i++)
            {
                var before = Left(ring[(i + n - 1) % n], ring[i]);
                var after = Left(ring[i], ring[(i + 1) % n]);
                var miter = before + after;
                var length = miter.LengthSquared();
                // offset = width / cos(half angle), limited so needle corners don't shoot across the shape.
                inner[i] = ring[i] + (length < 0.25f ? after * width : miter * (2f / length) * width);
            }
            for (var i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                AddTriangle(Ground(ring[i], y), Ground(inner[i], y), Ground(inner[j], y), color);
                AddTriangle(Ground(ring[i], y), Ground(inner[j], y), Ground(ring[j], y), color);
            }
        }
    }

    /// <summary>An upright cone of flat facets, coloured from base to tip. Low side counts make rocks and peaks.</summary>
    /// <param name="center">The middle of its base.</param>
    /// <param name="radius">How far the base reaches from there.</param>
    /// <param name="height">How high it is.</param>
    /// <param name="sides">How many sides it has, at least 3.</param>
    /// <param name="baseColor">The colour at the base.</param>
    /// <param name="tipColor">The colour at the tip.</param>
    /// <param name="turn">How far it is turned, in radians.</param>
    public void AddCone(Vector3 center, float radius, float height, int sides, Vector4 baseColor, Vector4 tipColor, float turn = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);
        var tip = center + new Vector3(0, height, 0);
        Vector3 Rim(int i)
        {
            var (s, c) = MathF.SinCos(turn + i * MathF.Tau / sides);
            return center + new Vector3(c * radius, 0, s * radius);
        }
        for (var i = 0; i < sides; i++) AddTriangle(Rim(i), tip, Rim(i + 1), baseColor, tipColor, baseColor);
    }

    private static Vector3 Ground(Vector2 p, float y) => new(p.X, y, p.Y);

    private static Vector2 Left(Vector2 a, Vector2 b)
    {
        var d = Vector2.Normalize(b - a);
        return new Vector2(-d.Y, d.X);
    }
}
