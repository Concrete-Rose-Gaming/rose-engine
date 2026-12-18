using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

public enum LineKind { Interstate, Railroad, River, Stream }

public sealed record MapLine(LineKind Kind, string Name, Vector2[] Points);

public enum SiteKind { Bridge, Dam, Nuclear, Refinery, Research, Distillery }

public sealed record Site(SiteKind Kind, string Name, Vector2 Position, Province Province);

/// <summary>What the old world left behind: roads, rails, rivers and the works worth fighting over.</summary>
public sealed class Infrastructure
{
    private readonly SortedSet<string>[] _roads;
    private readonly bool[] _rail;
    private readonly HashSet<(int, int)> _roadLinks = new();

    public Infrastructure(ProvinceMap map, IReadOnlyList<MapLine> lines, IReadOnlyList<Site> sites)
    {
        Lines = lines;
        Sites = sites;
        _roads = map.Provinces.Select(_ => new SortedSet<string>(StringComparer.Ordinal)).ToArray();
        _rail = new bool[map.Provinces.Count];
        foreach (var line in lines)
        {
            if (line.Kind is not (LineKind.Interstate or LineKind.Railroad)) continue;
            Province? last = null;
            foreach (var point in Walk(line.Points, 0.5f))
            {
                var here = last is not null && last.Contains(point) ? last : map.At(point);
                if (here is null || here == last) { last = here; continue; }
                if (line.Kind == LineKind.Railroad) _rail[here.Index] = true;
                else
                {
                    _roads[here.Index].Add(line.Name);
                    if (last is not null && last.Neighbors.Contains(here.Index)) _roadLinks.Add(Key(last, here));
                }
                last = here;
            }
        }
    }

    public IReadOnlyList<MapLine> Lines { get; }
    public IReadOnlyList<Site> Sites { get; }

    public IReadOnlyCollection<string> InterstatesIn(Province p) => _roads[p.Index];
    public bool HasRailroad(Province p) => _rail[p.Index];
    public IEnumerable<Site> SitesIn(Province p) => Sites.Where(s => s.Province == p);
    /// <summary>Does an interstate cross the border between these two?</summary>
    public bool RoadBetween(Province a, Province b) => _roadLinks.Contains(Key(a, b));

    private static (int, int) Key(Province a, Province b) => (Math.Min(a.Index, b.Index), Math.Max(a.Index, b.Index));

    /// <summary>Points along a line no further apart than <paramref name="step"/> km, corners included.</summary>
    public static IEnumerable<Vector2> Walk(Vector2[] points, float step)
    {
        yield return points[0];
        for (var i = 1; i < points.Length; i++)
        {
            var n = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(points[i - 1], points[i]) / step));
            for (var k = 1; k <= n; k++) yield return Vector2.Lerp(points[i - 1], points[i], k / (float)n);
        }
    }

    public static Infrastructure Parse(ProvinceMap map, string lines, string sites)
    {
        var parsedLines = new List<MapLine>();
        foreach (var line in ProvinceMap.Lines(lines))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 3 || !Enum.TryParse<LineKind>(f[0], ignoreCase: true, out var kind)) throw new InvalidDataException($"Bad map line '{line[..Math.Min(60, line.Length)]}'");
            var points = f[2].Split(' ').Select(ProvinceMap.Point).ToArray();
            if (points.Length < 2) throw new InvalidDataException($"{f[1]} needs at least two points");
            parsedLines.Add(new MapLine(kind, f[1], points));
        }
        var parsedSites = new List<Site>();
        foreach (var line in ProvinceMap.Lines(sites))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 4 || !Enum.TryParse<SiteKind>(f[0], out var kind)) throw new InvalidDataException($"Bad site line '{line}'");
            var at = f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (at.Length != 2 || !double.TryParse(at[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) || !double.TryParse(at[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
                throw new InvalidDataException($"{f[1]} has a bad position '{f[2]}'; write latitude then longitude");
            var province = map.Find(f[3]) ?? throw new InvalidDataException($"{f[1]} is in '{f[3]}', which is not a county on the map");
            parsedSites.Add(new Site(kind, f[1], Albers.Project(lat, lon), province));
        }
        return new Infrastructure(map, parsedLines, parsedSites);
    }
}

/// <summary>The map's projection: contiguous US Albers on a sphere, km. The same numbers as tools/map/build_map.py.</summary>
public static class Albers
{
    private const double Rad = Math.PI / 180, Radius = 6371.0;
    private static readonly double N = (Math.Sin(29.5 * Rad) + Math.Sin(45.5 * Rad)) / 2;
    private static readonly double C = Math.Pow(Math.Cos(29.5 * Rad), 2) + 2 * N * Math.Sin(29.5 * Rad);

    private static double Rho(double latitude) => Math.Sqrt(C - 2 * N * Math.Sin(latitude * Rad)) / N;

    public static Vector2 Project(double latitude, double longitude)
    {
        var theta = N * (longitude + 96) * Rad;
        return new Vector2((float)(Radius * Rho(latitude) * Math.Sin(theta)), (float)(Radius * (Rho(37.5) - Rho(latitude) * Math.Cos(theta))));
    }
}
