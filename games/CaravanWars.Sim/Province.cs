using System.Numerics;
using Rose.Geometry;

namespace CaravanWars.Sim;

public enum Region { West, Middle, East }

public enum Terrain { Bottomland, Plain, RiverValley, Rim, Basin, Plateau, Ridge, Mountain }

/// <summary>One county: the unit of land the game is played over. Positions are km on the US Albers projection (x east, y north).</summary>
public sealed class Province
{
    private readonly List<int> _neighbors = new();

    internal Province(int index, int fips, string name, IReadOnlyList<Vector2[]>[] polygons)
    {
        Index = index;
        Fips = fips;
        Name = name;
        Polygons = polygons;
        var largest = polygons.MaxBy(p => MathF.Abs(Polygon.SignedArea(p[0])))!;
        Center = Polygon.Centroid(largest[0]);
        Area = polygons.Sum(p => p.Select((ring, i) => MathF.Abs(Polygon.SignedArea(ring)) * (i == 0 ? 1 : -1)).Sum());
        ZoneSites = [new ZoneSite(name, Center)];
        Min = new Vector2(float.MaxValue);
        Max = new Vector2(float.MinValue);
        foreach (var point in polygons.SelectMany(p => p[0]))
        {
            Min = Vector2.Min(Min, point);
            Max = Vector2.Max(Max, point);
        }
    }

    /// <summary>Position in <see cref="ProvinceMap.Provinces"/>.</summary>
    public int Index { get; }
    /// <summary>The county's federal code: stable across maps, so saves should use this and not the index.</summary>
    public int Fips { get; }
    public string Name { get; }
    /// <summary>Each polygon is an outer ring then any holes.</summary>
    public IReadOnlyList<IReadOnlyList<Vector2[]>> Polygons { get; }
    public Vector2 Center { get; }
    public Vector2 Min { get; }
    public Vector2 Max { get; }
    /// <summary>Square km.</summary>
    public float Area { get; }
    /// <summary>Population before the collapse.</summary>
    public int PeopleBefore { get; internal set; } = 20_000;
    /// <summary>Its zones of control, the middle first. Never empty.</summary>
    public IReadOnlyList<ZoneSite> ZoneSites { get; internal set; } = [];
    /// <summary>Streets and city blocks of each zone; empty for open country.</summary>
    public IReadOnlyList<TownPlan> TownPlans { get; internal set; } = [];
    public Region Region { get; internal set; }
    public Terrain Terrain { get; internal set; }
    /// <summary>Indices of provinces that share a border (touching at a single corner does not count), ascending.</summary>
    public IReadOnlyList<int> Neighbors => _neighbors;

    public bool Contains(Vector2 p) =>
        p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y && Polygons.Any(rings => Polygon.Contains(rings, p));

    internal void AddNeighbor(int index)
    {
        var at = _neighbors.BinarySearch(index);
        if (at < 0) _neighbors.Insert(~at, index);
    }
}
