using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>
/// The board: every province, who borders whom, and the scenery around them. Read from the text files
/// that tools/map/build_map.py writes, so adding a state is a new map file rather than new code.
/// </summary>
public sealed class ProvinceMap
{
    /// <summary>Postal codes by the number a county's FIPS code starts with. A dash is a number nobody uses.</summary>
    private static readonly string[] States =
        "- AL AK - AZ AR CA - CO CT DE DC FL GA - HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA - RI SC SD TN TX UT VT VA - WA WV WI WY".Split(' ');

    private readonly Dictionary<string, Province> _byName = new(StringComparer.OrdinalIgnoreCase);

    private ProvinceMap(List<Province> provinces, List<IReadOnlyList<Vector2[]>> scenery)
    {
        Provinces = provinces;
        Scenery = scenery;
        // Many states have a Jackson or a Washington, so the bare name is for counties that share it with no other.
        foreach (var same in provinces.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)) if (same.Count() == 1) _byName[same.Key] = same.First();
        foreach (var p in provinces)
        {
            _byName[p.Fips.ToString("00000", CultureInfo.InvariantCulture)] = p;
            if (States.ElementAtOrDefault(p.Fips / 1000) is { } state) _byName[$"{p.Name}, {state}"] = p;
        }
        Min = provinces.Aggregate(new Vector2(float.MaxValue), (m, p) => Vector2.Min(m, p.Min));
        Max = provinces.Aggregate(new Vector2(float.MinValue), (m, p) => Vector2.Max(m, p.Max));
    }

    public IReadOnlyList<Province> Provinces { get; }
    /// <summary>Land outside the game: polygons of neighbouring states' counties.</summary>
    public IReadOnlyList<IReadOnlyList<Vector2[]>> Scenery { get; }
    public Vector2 Min { get; }
    public Vector2 Max { get; }

    /// <summary>A county by name, "Knox, TN" or FIPS code. The bare name finds nothing if several states have one.</summary>
    public Province? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The counties in a list like "Shelby, Knox, TN, 47037".</summary>
    internal IEnumerable<Province> FindAll(string list, string who)
    {
        var parts = list.Split(',', StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var name = parts[i];
            if (i + 1 < parts.Length && parts[i + 1].Length == 2 && States.Contains(parts[i + 1])) name += ", " + parts[++i];
            yield return Find(name) ?? throw new InvalidDataException($"{who} '{name}', which is not a county on the map. If several states have one, write it like 'Knox, TN' or as a FIPS code");
        }
    }

    public Province? At(Vector2 point) => Provinces.FirstOrDefault(p => p.Contains(point));

    public static ProvinceMap LoadTennessee() => Parse(Resource("tennessee.map"), Resource("tennessee.provinces"), Resource("tennessee.people"), Resource("tennessee.zones"), Resource("tennessee.streets"));

    internal static string Resource(string name)
    {
        using var stream = typeof(ProvinceMap).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException($"Map resource '{name}' is not embedded");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <param name="people">Optional populations; a county without one gets a typical rural figure.</param>
    public static ProvinceMap Parse(string map, string facts, string people = "", string zones = "", string streets = "")
    {
        var provinces = new List<Province>();
        var scenery = new List<IReadOnlyList<Vector2[]>>();
        string? header = null;
        var polygons = new List<IReadOnlyList<Vector2[]>>();

        void Finish()
        {
            if (header is null) return;
            var parts = header.Split(' ', 3);
            if (parts.Length != 3 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var fips)) throw new InvalidDataException($"Bad map line '{header}'");
            if (polygons.Count == 0) throw new InvalidDataException($"'{header}' has no shape");
            if (parts[0] == "province") provinces.Add(new Province(provinces.Count, fips, parts[2], polygons.ToArray()));
            else scenery.AddRange(polygons);
            polygons.Clear();
        }

        foreach (var line in Lines(map))
        {
            if (line.StartsWith("province ", StringComparison.Ordinal) || line.StartsWith("scenery ", StringComparison.Ordinal))
            {
                Finish();
                header = line;
            }
            else if (header is null) throw new InvalidDataException("The map starts with a shape that has no name");
            else polygons.Add(line.Split('/').Select(ring => ring.Split(' ').Select(Point).ToArray()).ToArray());
        }
        Finish();
        if (provinces.Count == 0) throw new InvalidDataException("The map has no provinces");

        ReadFacts(provinces, facts);
        ReadPeople(provinces, people);
        ReadZones(provinces, zones);
        ReadStreets(provinces, streets);
        FindNeighbors(provinces);
        return new ProvinceMap(provinces, scenery);
    }

    internal static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#');

    internal static Vector2 Point(string text)
    {
        var comma = text.IndexOf(',');
        if (comma < 0 || !int.TryParse(text.AsSpan(0, comma), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(text.AsSpan(comma + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y))
            throw new InvalidDataException($"Bad map point '{text}'");
        return new Vector2(x / 100f, y / 100f);
    }

    private static void ReadFacts(List<Province> provinces, string facts)
    {
        var missing = provinces.ToDictionary(p => p.Fips);
        foreach (var line in Lines(facts))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 4 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var fips)) throw new InvalidDataException($"Bad province line '{line}'");
            if (!missing.Remove(fips, out var p)) throw new InvalidDataException($"'{line}' is not on the map, or is listed twice");
            if (p.Name != f[1]) throw new InvalidDataException($"Province {fips} is {p.Name} on the map but {f[1]} in the province list");
            if (!Enum.TryParse<Region>(f[2], out var region) || !Enum.TryParse<Terrain>(f[3], out var terrain)) throw new InvalidDataException($"Unknown region or terrain in '{line}'");
            p.Region = region;
            p.Terrain = terrain;
        }
        if (missing.Count > 0) throw new InvalidDataException($"No region or terrain for {string.Join(", ", missing.Values.Select(p => p.Name))}");
    }

    private static void ReadZones(List<Province> provinces, string zones)
    {
        string[] winds = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        foreach (var line in Lines(zones))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 3 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var fips) || f[1].Length == 0) throw new InvalidDataException($"Bad zone line '{line}'");
            var p = provinces.Find(x => x.Fips == fips) ?? throw new InvalidDataException($"'{line}' is not on the map");
            var all = new List<ZoneSite> { new(f[1], p.Center) };
            foreach (var part in f[2].Split(',', StringSplitOptions.TrimEntries))
            {
                var cut = part.LastIndexOf(' ');
                var wind = cut < 0 ? -1 : Array.IndexOf(winds, part[(cut + 1)..]);
                if (wind < 0) throw new InvalidDataException($"'{part}' needs a name and a direction, like 'Bartlett NE'");
                var (sin, cos) = MathF.SinCos(wind * MathF.PI / 4);
                // As far out as the county allows, but not so far that the towns lose touch. "near" is the inner ring of a
                // big city, a little turned so it does not line up with the outer one.
                var name = part[..cut];
                var near = name.EndsWith(" near", StringComparison.Ordinal);
                if (near)
                {
                    name = name[..^5];
                    (sin, cos) = MathF.SinCos((wind + 0.35f) * MathF.PI / 4);
                }
                var far = 14f;
                while (far > 6 && !p.Contains(p.Center + new Vector2(sin, cos) * (far + 3))) far -= 0.5f;
                all.Add(new(name, p.Center + new Vector2(sin, cos) * (near ? far * 0.5f : far)));
            }
            p.ZoneSites = all;
        }
    }

    private static void ReadStreets(List<Province> provinces, string streets)
    {
        var plans = TownPlan.Read(streets);
        foreach (var p in provinces)
            if (p.ZoneSites.Count > 1)
                p.TownPlans = p.ZoneSites.Select((z, i) => plans.GetValueOrDefault((p.Fips, i)) ?? throw new InvalidDataException($"No streets for {z.Name} (zone {p.Fips} {i}): run tools/map/build_streets.py")).ToArray();
    }

    private static void ReadPeople(List<Province> provinces, string people)
    {
        foreach (var line in Lines(people))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 3 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var fips) || !int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var count))
                throw new InvalidDataException($"Bad population line '{line}'");
            var p = provinces.Find(x => x.Fips == fips) ?? throw new InvalidDataException($"'{line}' is not on the map");
            p.PeopleBefore = count;
        }
    }

    /// <summary>Neighbours walk their shared border through exactly the same points, so a shared edge is a shared border.</summary>
    private static void FindNeighbors(List<Province> provinces)
    {
        var owners = new Dictionary<(Vector2, Vector2), int>();
        foreach (var p in provinces)
            foreach (var ring in p.Polygons.SelectMany(rings => rings))
                for (var i = 0; i < ring.Length; i++)
                {
                    var a = ring[i];
                    var b = ring[(i + 1) % ring.Length];
                    var edge = a.X < b.X || (a.X == b.X && a.Y < b.Y) ? (a, b) : (b, a);
                    if (!owners.TryAdd(edge, p.Index) && owners[edge] is var other && other != p.Index)
                    {
                        p.AddNeighbor(other);
                        provinces[other].AddNeighbor(p.Index);
                    }
                }
    }
}
