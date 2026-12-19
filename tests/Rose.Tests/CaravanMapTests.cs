using System.Numerics;
using CaravanWars.Sim;
using Rose.Geometry;

namespace Rose.Tests;

public class CaravanMapTests
{
    private static readonly ProvinceMap Map = ProvinceMap.LoadTennessee();

    private static string[] Around(string name) => Map.Find(name)!.Neighbors.Select(i => Map.Provinces[i].Name).Order().ToArray();

    [Fact]
    public void TennesseeHasAllItsCounties()
    {
        Assert.Equal(95, Map.Provinces.Count);
        Assert.Equal(21, Map.Provinces.Count(p => p.Region == Region.West));
        Assert.Equal(41, Map.Provinces.Count(p => p.Region == Region.Middle));
        Assert.Equal(33, Map.Provinces.Count(p => p.Region == Region.East));
        // The state covers about 109,000 sq km, water included.
        Assert.InRange(Map.Provinces.Sum(p => p.Area), 107_000f, 111_000f);
    }

    [Fact]
    public void NeighboursMatchTheRealMap()
    {
        Assert.Equal(["Fayette", "Tipton"], Around("Shelby"));
        Assert.Equal(["Cheatham", "Robertson", "Rutherford", "Sumner", "Williamson", "Wilson"], Around("Davidson"));
        foreach (var p in Map.Provinces)
            foreach (var n in p.Neighbors) Assert.Contains(p.Index, Map.Provinces[n].Neighbors);
    }

    [Fact]
    public void EveryCountyCanBeReachedFromMemphis()
    {
        var seen = new HashSet<int> { Map.Find("Shelby")!.Index };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out var i))
            foreach (var n in Map.Provinces[i].Neighbors)
                if (seen.Add(n)) queue.Enqueue(n);
        Assert.Equal(95, seen.Count);
    }

    [Fact]
    public void EveryShapeOnTheMapTriangulatesCompletely()
    {
        foreach (var rings in Map.Provinces.SelectMany(p => p.Polygons).Concat(Map.Scenery))
        {
            var want = MathF.Abs(Polygon.SignedArea(rings[0])) - rings.Skip(1).Sum(r => MathF.Abs(Polygon.SignedArea(r)));
            var t = Polygon.Triangulate(rings);
            var got = 0f;
            for (var i = 0; i < t.Count; i += 3) got += Polygon.SignedArea([t[i], t[i + 1], t[i + 2]]);
            Assert.True(MathF.Abs(got - want) <= want * 0.002f + 0.05f, $"area {got}, wanted {want}");
        }
    }

    [Fact]
    public void PickingFindsEachCountyFromAboveAndWallsFromTheSide()
    {
        var heights = new float[95];
        Array.Fill(heights, 5f);
        foreach (var p in Map.Provinces)
        {
            if (!p.Contains(p.Center)) continue; // a crescent's centre can lie outside it
            Assert.Same(p, MapPicker.Pick(Map, heights, new Ray(new Vector3(p.Center.X, 300, p.Center.Y), -Vector3.UnitY)));
            Assert.Same(p, Map.At(p.Center));
        }
        // Level with the land, below its top: only a wall can stop this.
        var shelby = Map.Find("Shelby")!;
        Assert.Same(shelby, MapPicker.Pick(Map, heights, new Ray(new Vector3(shelby.Center.X, 2, shelby.Min.Y - 100), Vector3.UnitZ)));
        Assert.Null(MapPicker.Pick(Map, heights, new Ray(new Vector3(0, 300, 0), Vector3.UnitY)));
    }

    [Fact]
    public void FiveFactionsStartWhereTheyShould()
    {
        var c = Campaign.StartTennessee();
        Assert.Equal(["Shelby", "Davidson", "Rutherford", "Knox", "Hamilton"], c.Factions.Select(f => f.Capital.Name).ToArray());
        foreach (var f in c.Factions) Assert.Same(f, c.OwnerOf(f.Capital));
        Assert.Equal(5, c.Map.Provinces.Count(p => c.OwnerOf(p) is not null));
        // The two Nashville factions begin face to face; nobody else does.
        Assert.Contains(c.Faction("murfreesboro").Capital.Index, c.Faction("nashville").Capital.Neighbors);
        c.SetOwner(c.Faction("murfreesboro").Capital, c.Faction("nashville"));
        Assert.Equal(2, c.CountProvinces(c.Faction("nashville")));
        Assert.Equal(0, c.CountProvinces(c.Faction("murfreesboro")));
    }

    [Theory]
    [InlineData("a | A | A | 112233 | Atlantis", "not a county")]
    [InlineData("a | A | A | blue | Knox", "bad colour")]
    [InlineData("a | A | A | 112233 | Knox\na | B | B | 112233 | Shelby", "listed twice")]
    [InlineData("a | A | A | 112233 | Knox\nb | B | B | 112233 | Knox", "start in Knox")]
    public void BrokenFactionsSayWhatIsWrong(string text, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => new Campaign(Map, Campaign.ParseFactions(Map, text))).Message);

    [Theory]
    [InlineData("province 1 A\n0,0 100,0 100,100", "", "No region or terrain for A")]
    [InlineData("province 1 A\n0,0 100,0 100,100", "1 | B | West | Plain", "in the province list")]
    [InlineData("province 1 A\n0,0 100;0", "", "Bad map point")]
    [InlineData("0,0 100,0 100,100", "", "no name")]
    public void BrokenMapsSayWhatIsWrong(string map, string facts, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => ProvinceMap.Parse(map, facts)).Message);
}
