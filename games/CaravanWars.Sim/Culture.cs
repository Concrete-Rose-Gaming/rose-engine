using System.Globalization;

namespace CaravanWars.Sim;

/// <summary>What a culture cares about most. Where they have it they are happier, where they lack it they grumble.</summary>
public enum Taste { Plenty, Trade, Roads, LowLevy, Order, Work, OwnWays, Machines, Peace }

/// <summary>A people with ways of their own. Cultures of one group understand each other.</summary>
/// <param name="Color">0xRRGGBB.</param>
public sealed record Culture(int Index, string Id, string Name, string Group, uint Color, Taste Taste, IReadOnlyList<string> Homes, string About)
{
    /// <summary>Spread over every county instead of at home in some.</summary>
    public bool IsEverywhere => Homes.Contains("everywhere");

    /// <summary>For maps without a file: everyone is alike.</summary>
    internal static readonly Culture[] OnlyOne = [new(0, "people", "People", "People", 0xC9C2B4, Taste.Plenty, ["everywhere"], "")];

    public static Culture[] Parse(ProvinceMap map, string text)
    {
        var cultures = new List<Culture>();
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 7) throw new InvalidDataException($"A culture has 7 parts, found {f.Length}: {line}");
            if (cultures.Any(c => c.Id == f[0])) throw new InvalidDataException($"Two cultures are called '{f[0]}'");
            if (!uint.TryParse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color)) throw new InvalidDataException($"{f[1]}: '{f[3]}' is not a colour like 8FA83C");
            if (!Enum.TryParse<Taste>(f[4], out var taste)) throw new InvalidDataException($"{f[1]}: nobody can care about '{f[4]}', only {string.Join(", ", Enum.GetNames<Taste>())}");
            var homes = f[5].Split(',', StringSplitOptions.TrimEntries);
            foreach (var home in homes)
                if (home != "everywhere" && !Enum.TryParse<Terrain>(home, out _) && map.Find(home) is null) throw new InvalidDataException($"{f[1]}: there is no terrain or county called '{home}'");
            cultures.Add(new Culture(cultures.Count, f[0], f[1], f[2], color, taste, homes, f[6]));
        }
        if (cultures.Count == 0) throw new InvalidDataException("There are no cultures");
        return cultures.ToArray();
    }

    internal bool IsAtHomeIn(Province p) => Homes.Contains(p.Terrain.ToString()) || Homes.Contains(p.Name);
}

/// <summary>How a government treats the cultures on its land.</summary>
public enum Creed { Equal, OwnFirst }

/// <summary>One thing that makes people more or less happy, in points.</summary>
public readonly record struct Feeling(string Why, float Points);
