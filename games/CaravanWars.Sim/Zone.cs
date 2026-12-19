using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>How built up a place is, which decides what a battle there looks like.</summary>
public enum TownSize { Open, Village, Town, City }

/// <summary>A part of a county as the map file gives it.</summary>
public readonly record struct ZoneSite(string Name, Vector2 Center);

/// <summary>
/// A part of a county that has to be won by itself. Most counties are one zone; the big urban ones are up to
/// five, and an army works its way through them towards the middle.
/// </summary>
public sealed class Zone
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required Vector2 Center { get; init; }
    public required TownSize Size { get; init; }
    /// <summary>Who holds it. The same as the county's owner, unless the county is being fought over.</summary>
    public Faction? Owner { get; internal set; }
    /// <summary>Local militia who defend their own town and go nowhere else.</summary>
    public float Watch { get; internal set; }
    internal int DaysAlone;

    public static float WatchWanted(TownSize size) => size switch { TownSize.City => 180, TownSize.Town => 100, TownSize.Village => 60, _ => 0 };
}
