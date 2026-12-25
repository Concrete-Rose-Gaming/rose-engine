using System.Numerics;
using Rose.Geometry;

namespace Rose.Tests;

public class GeometryTests
{
    private static Vector2[] Square(float x, float y, float size) => [new(x, y), new(x + size, y), new(x + size, y + size), new(x, y + size)];

    private static float Area(List<Vector2> triangles)
    {
        var sum = 0f;
        for (var i = 0; i < triangles.Count; i += 3)
        {
            var a = Polygon.SignedArea([triangles[i], triangles[i + 1], triangles[i + 2]]);
            Assert.True(a > 0, "every triangle winds counter-clockwise");
            sum += a;
        }
        return sum;
    }

    [Fact]
    public void ConcaveRingTriangulatesToItsOwnAreaWhicheverWayItWinds()
    {
        Vector2[] l = [new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 3), new(0, 3)];
        Assert.InRange(Area(Polygon.Triangulate([l])), 5.999f, 6.001f);
        Assert.InRange(Area(Polygon.Triangulate([l.Reverse().ToArray()])), 5.999f, 6.001f);
    }

    [Fact]
    public void HolesAreCutOut()
    {
        Vector2[][] rings = [Square(0, 0, 10), Square(1, 1, 2), Square(6, 5, 3)];
        Assert.InRange(Area(Polygon.Triangulate(rings)), 86.99f, 87.01f);
        Assert.False(Polygon.Contains(rings, new Vector2(2, 2)));
        Assert.True(Polygon.Contains(rings, new Vector2(5, 2)));
    }

    [Fact]
    public void BadRingsEndInsteadOfHanging()
    {
        Assert.Empty(Polygon.Triangulate([]));
        Assert.Empty(Polygon.Triangulate([[new(0, 0), new(1, 1), new(2, 2), new(3, 3)]]));
        Polygon.Triangulate([[new(0, 0), new(4, 4), new(4, 0), new(0, 4), new(2, 9)]]); // crosses itself
    }

    [Fact]
    public void PrismTrianglesFaceOutwards()
    {
        var b = new MeshBuilder();
        b.AddPrism([Square(-1, -1, 2)], 0, 2, Vector4.One, Vector4.One, Vector4.One);
        var mesh = b.Build();
        Assert.Equal(10 * 3, mesh.Indices.Length); // two for the top, two per wall, open underneath
        var middle = new Vector3(0, 1, 0);
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            Assert.True(Vector3.Dot(a.Normal, a.Position - middle) > 0, $"triangle {i / 3} faces inwards");
        }
    }

    [Fact]
    public void BorderStaysInsideTheShape()
    {
        var ring = Square(0, 0, 10);
        var b = new MeshBuilder();
        b.AddBorder([ring], 1f, 2f, Vector4.One);
        foreach (var v in b.Build().Vertices)
        {
            Assert.InRange(v.Position.X, -0.001f, 10.001f);
            Assert.InRange(v.Position.Z, -0.001f, 10.001f);
            Assert.True(v.Normal.Y > 0.99f);
        }
    }

    [Fact]
    public void ColoursPackRedFirst() => Assert.Equal(0xFF0080FFu, MeshBuilder.Pack(new Vector4(1f, 0.5f, 0f, 1f)));
}
