namespace CaravanWars.Sim;

/// <summary>An amount of each thing a faction can stockpile.</summary>
public readonly record struct Goods(float Food, float Fuel, float Scrap)
{
    public static Goods operator +(Goods a, Goods b) => new(a.Food + b.Food, a.Fuel + b.Fuel, a.Scrap + b.Scrap);
    public static Goods operator -(Goods a, Goods b) => new(a.Food - b.Food, a.Fuel - b.Fuel, a.Scrap - b.Scrap);
    public static Goods operator *(Goods a, float by) => new(a.Food * by, a.Fuel * by, a.Scrap * by);
    public bool Covers(Goods cost) => Food >= cost.Food && Fuel >= cost.Fuel && Scrap >= cost.Scrap;

    /// <summary>"30 scrap, 20 food": only what is not zero.</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Food != 0) parts.Add($"{Food:0} food");
        if (Fuel != 0) parts.Add($"{Fuel:0} fuel");
        if (Scrap != 0) parts.Add($"{Scrap:0} scrap");
        return parts.Count == 0 ? "free" : string.Join(", ", parts);
    }
}

public enum BuildingKind { Farm, Scrapyard, Still, Barracks, RadioTower, Fort }
public enum UnitKind { Militia, Rangers, Trucks }

public sealed record BuildingRule(string Name, Goods Cost, float Days, Goods Yield, string Effect);
public sealed record UnitRule(string Name, int Men, Goods Cost, float Days, float Power, float Speed, Goods Upkeep, string Effect);
public sealed record SiteRule(Goods Cost, float Days, Goods Yield, string Effect);

/// <summary>Every number that balances the game, in one place. Yields and upkeep are per day.</summary>
public static class Rules
{
    public static readonly Goods StartingGoods = new(120, 30, 120);
    public static readonly Goods CapitalYield = new(14, 2, 6);
    public const int StartingMilitia = 500;
    public const int BuildingSlots = 2, CapitalSlots = 4;

    /// <summary>Km a day across country, along a ruined interstate, and along a repaired one.</summary>
    public const float MarchSpeed = 30f, BrokenRoadSpeed = 42f, RoadSpeed = 70f;
    public static readonly Goods RoadCost = new(0, 0, 25), RoadYield = new(0, 0, 1);
    public const float RoadDays = 4f;

    public static BuildingRule Of(BuildingKind kind) => kind switch
    {
        BuildingKind.Farm => new("Farm", new(0, 0, 30), 4, new(3, 0, 0), "+3 food a day"),
        BuildingKind.Scrapyard => new("Scrapyard", new(0, 0, 35), 4, new(0, 0, 2), "+2 scrap a day"),
        BuildingKind.Still => new("Fuel still", new(0, 0, 40), 5, new(0, 2, 0), "+2 fuel a day"),
        BuildingKind.Barracks => new("Barracks", new(0, 0, 50), 6, default, "Recruit units here"),
        BuildingKind.RadioTower => new("Radio tower", new(0, 5, 40), 5, default, "Spreads influence faster to the counties around"),
        BuildingKind.Fort => new("Fort", new(0, 0, 60), 7, default, "Defenders fight 50% better, capture takes twice as long"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static UnitRule Of(UnitKind kind) => kind switch
    {
        UnitKind.Militia => new("Militia", 100, new(20, 0, 5), 2, 1.0f, 1.0f, new(2, 0, 0), "Cheap"),
        UnitKind.Rangers => new("Rangers", 100, new(30, 0, 20), 4, 1.7f, 1.3f, new(2.4f, 0, 0), "Stronger and faster"),
        UnitKind.Trucks => new("Gun trucks", 50, new(20, 20, 45), 6, 4.0f, 1.9f, new(1, 1, 0), "Strongest and fastest, burns fuel"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static SiteRule Of(SiteKind kind) => kind switch
    {
        SiteKind.Bridge => new(new(0, 0, 60), 8, new(1, 0, 3), "+3 scrap, +1 food a day"),
        SiteKind.Dam => new(new(0, 0, 80), 10, new(2, 0, 3), "+3 scrap, +2 food a day"),
        SiteKind.Nuclear => new(new(0, 40, 200), 20, new(0, 6, 8), "+8 scrap, +6 fuel a day"),
        SiteKind.Refinery => new(new(0, 0, 110), 12, new(0, 6, 0), "+6 fuel a day"),
        SiteKind.Research => new(new(0, 20, 120), 14, default, "Influence spreads 50% faster, building takes 25% less time"),
        SiteKind.Distillery => new(new(0, 0, 50), 6, new(0, 3, 0), "+3 fuel a day"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>What the land gives before anyone improves it.</summary>
    public static Goods Yield(Terrain terrain) => terrain switch
    {
        Terrain.Plain or Terrain.Basin => new(1.5f, 0, 0.5f),
        Terrain.Bottomland or Terrain.RiverValley => new(1.2f, 0, 0.5f),
        Terrain.Rim or Terrain.Ridge => new(1, 0, 0.5f),
        _ => new(0.5f, 0, 1),
    };

    /// <summary>How much the ground helps whoever is defending their own county.</summary>
    public static float Cover(Terrain terrain) => terrain switch
    {
        Terrain.Mountain => 1.5f,
        Terrain.Plateau => 1.35f,
        Terrain.Ridge or Terrain.Rim => 1.2f,
        _ => 1.1f,
    };

    // Influence, 0 to 100 for each faction in each county.
    public const float AnnexInfluence = 50f, AnnexLead = 15f, EnvoyInfluence = 20f, EnvoyWait = 3f;
    /// <summary>Every county held makes the next one dearer to win over.</summary>
    public static Goods EnvoyCost(int counties) => new Goods(12, 0, 10) * (0.9f + 0.1f * counties);
    /// <summary>The most of each thing a faction can store.</summary>
    public static float Storage(int counties) => 250 + 25 * counties;

    // Capture, in days for one army with nobody in the way.
    public const float CaptureUnclaimedDays = 3f, CaptureEnemyDays = 4f;

    // Diplomacy. Opinion runs from -100 to 100.
    public static readonly Goods GiftCost = new(15, 0, 25), TradeYield = new(3, 0, 3);
    public const float GiftOpinion = 14f, TradeOpinion = 5f, AllianceOpinion = 45f, TruceDays = 15f;
}
