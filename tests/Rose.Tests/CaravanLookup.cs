using CaravanWars.Sim;

namespace Rose.Tests;

/// <summary>Find things by name, so a new faction or state does not shift what a test is about.</summary>
internal static class CaravanLookup
{
    public static Faction Faction(this Campaign c, string id) => c.Factions.Single(f => f.Id == id);
    /// <summary>The faction's first army.</summary>
    public static Army ArmyOf(this Campaign c, string id) => c.Armies.First(a => a.Faction.Id == id);
}
