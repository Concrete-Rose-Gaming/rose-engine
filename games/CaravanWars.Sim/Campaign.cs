using System.Globalization;

namespace CaravanWars.Sim;

/// <summary>One side in the game, as it begins.</summary>
/// <param name="Color">0xRRGGBB.</param>
/// <param name="Start">Provinces held at the start; the first holds the capital.</param>
public sealed record Faction(int Index, string Id, string Name, string City, uint Color, IReadOnlyList<Province> Start)
{
    public Province Capital => Start[0];
}

/// <summary>The state of one game: who the factions are and who holds each province.</summary>
public sealed class Campaign
{
    private readonly Faction?[] _owners;

    public Campaign(ProvinceMap map, IReadOnlyList<Faction> factions)
    {
        Map = map;
        Factions = factions;
        _owners = new Faction?[map.Provinces.Count];
        foreach (var f in factions)
            foreach (var p in f.Start)
            {
                if (_owners[p.Index] is { } other) throw new InvalidDataException($"Both {other.Name} and {f.Name} start in {p.Name}");
                _owners[p.Index] = f;
            }
    }

    public ProvinceMap Map { get; }
    public IReadOnlyList<Faction> Factions { get; }

    /// <summary>Null while nobody holds it.</summary>
    public Faction? OwnerOf(Province p) => _owners[p.Index];

    public void SetOwner(Province p, Faction? owner) => _owners[p.Index] = owner;

    public int CountProvinces(Faction f) => _owners.Count(o => o == f);

    public static Campaign StartTennessee()
    {
        var map = ProvinceMap.LoadTennessee();
        return new Campaign(map, ParseFactions(map, ProvinceMap.Resource("tennessee.factions")));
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
