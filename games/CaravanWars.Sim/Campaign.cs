using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>One side in the game, as it begins.</summary>
/// <param name="Color">0xRRGGBB.</param>
/// <param name="Start">Provinces held at the start; the first holds the capital.</param>
public sealed record Faction(int Index, string Id, string Name, string City, uint Color, IReadOnlyList<Province> Start)
{
    public Province Capital => Start[0];
}

/// <summary>The state of one game: who the factions are, who holds each province and where the armies are.</summary>
public sealed class Campaign
{
    /// <summary>Army speed in km a day: on foot across country, and along an interstate.</summary>
    public const float MarchSpeed = 30f, RoadSpeed = 60f;
    private const int StartingTroops = 500;

    private readonly Faction?[] _owners;
    private readonly List<Army> _armies = new();

    public Campaign(ProvinceMap map, IReadOnlyList<Faction> factions, Infrastructure? infrastructure = null)
    {
        Map = map;
        Infrastructure = infrastructure ?? new Infrastructure(map, [], []);
        Factions = factions;
        _owners = new Faction?[map.Provinces.Count];
        foreach (var f in factions)
            foreach (var p in f.Start)
            {
                if (_owners[p.Index] is { } other) throw new InvalidDataException($"Both {other.Name} and {f.Name} start in {p.Name}");
                _owners[p.Index] = f;
            }
        foreach (var f in factions) _armies.Add(new Army(_armies.Count, f, $"{f.City} Guard", StartingTroops, f.Capital));
    }

    public ProvinceMap Map { get; }
    public IReadOnlyList<Faction> Factions { get; }
    public Infrastructure Infrastructure { get; }
    public IReadOnlyList<Army> Armies => _armies;
    /// <summary>Days since the start.</summary>
    public double Days { get; private set; }

    /// <summary>Null while nobody holds it.</summary>
    public Faction? OwnerOf(Province p) => _owners[p.Index];

    public void SetOwner(Province p, Faction? owner) => _owners[p.Index] = owner;

    public int CountProvinces(Faction f) => _owners.Count(o => o == f);

    /// <summary>Days an army needs from the middle of one province to the middle of the next.</summary>
    public float MarchDays(Province from, Province to) =>
        Vector2.Distance(from.Center, to.Center) / (Infrastructure.RoadBetween(from, to) ? RoadSpeed : MarchSpeed);

    /// <summary>The quickest way between two provinces, without the starting one. Empty if they are the same or not connected.</summary>
    public List<Province> FindRoute(Province from, Province to)
    {
        var days = new float[Map.Provinces.Count];
        Array.Fill(days, float.MaxValue);
        days[from.Index] = 0;
        var cameFrom = new int[days.Length];
        Array.Fill(cameFrom, -1);
        var open = new PriorityQueue<int, (float, int)>(); // the index breaks ties, so every machine finds the same route
        open.Enqueue(from.Index, (0, from.Index));
        while (open.TryDequeue(out var i, out var priority))
        {
            if (i == to.Index) break;
            if (priority.Item1 > days[i]) continue;
            foreach (var n in Map.Provinces[i].Neighbors)
            {
                var d = days[i] + MarchDays(Map.Provinces[i], Map.Provinces[n]);
                if (d >= days[n]) continue;
                days[n] = d;
                cameFrom[n] = i;
                open.Enqueue(n, (d, n));
            }
        }
        var route = new List<Province>();
        for (var i = to.Index; i != from.Index && i >= 0; i = cameFrom[i])
        {
            if (cameFrom[i] < 0) return [];
            route.Add(Map.Provinces[i]);
        }
        route.Reverse();
        return route;
    }

    /// <summary>Send an army somewhere. One already on the road first reaches the province it is heading into.</summary>
    /// <returns>False if there is no way there.</returns>
    public bool March(Army army, Province to)
    {
        var committed = army.IsMarching && army.Progress > 0 ? army.Path[0] : null;
        var start = committed ?? army.Province;
        var route = FindRoute(start, to);
        if (route.Count == 0 && start != to) return false;
        army.Path.Clear();
        if (committed is not null) army.Path.Add(committed);
        army.Path.AddRange(route);
        return true;
    }

    /// <summary>Days until the army gets where it is going.</summary>
    public float DaysLeft(Army army)
    {
        var days = 0f;
        var from = army.Province;
        foreach (var next in army.Path)
        {
            days += MarchDays(from, next) * (from == army.Province ? 1f - army.Progress : 1f);
            from = next;
        }
        return days;
    }

    /// <summary>Let time pass. Armies march; nothing fights or takes land yet.</summary>
    public void Advance(float days)
    {
        Days += days;
        foreach (var army in _armies)
        {
            var left = days;
            while (left > 0 && army.IsMarching)
            {
                var leg = MarchDays(army.Province, army.Path[0]);
                var needed = leg * (1f - army.Progress);
                if (left < needed)
                {
                    army.Progress += left / leg;
                    break;
                }
                left -= needed;
                army.Province = army.Path[0];
                army.Path.RemoveAt(0);
                army.Progress = 0;
            }
        }
    }

    public static Campaign StartTennessee()
    {
        var map = ProvinceMap.LoadTennessee();
        var works = Infrastructure.Parse(map, ProvinceMap.Resource("tennessee.lines"), ProvinceMap.Resource("tennessee.sites"));
        return new Campaign(map, ParseFactions(map, ProvinceMap.Resource("tennessee.factions")), works);
    }

    public static IReadOnlyList<Faction> ParseFactions(ProvinceMap map, string text)
    {
        var factions = new List<Faction>();
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 5 || f.Any(x => x.Length == 0)) throw new InvalidDataException($"Bad faction line '{line}'");
            if (factions.Any(x => x.Id == f[0])) throw new InvalidDataException($"Faction '{f[0]}' is listed twice");
            if (f[3].Length != 6 || !uint.TryParse(f[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color))
                throw new InvalidDataException($"{f[1]} has a bad colour '{f[3]}'; write it as RRGGBB");
            var start = f[4].Split(',', StringSplitOptions.TrimEntries)
                .Select(n => map.Find(n) ?? throw new InvalidDataException($"{f[1]} starts in '{n}', which is not a county on the map")).ToArray();
            factions.Add(new Faction(factions.Count, f[0], f[1], f[2], color, start));
        }
        return factions;
    }
}
