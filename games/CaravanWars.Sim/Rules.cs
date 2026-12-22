using System.Globalization;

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

    /// <summary>"+2 food, +3 scrap a day": what something brings in.</summary>
    public string Gain()
    {
        var parts = new[] { (Food, "food"), (Fuel, "fuel"), (Scrap, "scrap") }.Where(x => x.Item1 != 0).Select(x => "+" + x.Item1.ToString("0.#", CultureInfo.InvariantCulture) + " " + x.Item2);
        return string.Join(", ", parts) + " a day";
    }
}

public enum BuildingKind { Farm, Scrapyard, Still, Barracks, RadioTower, Fort, Workshop, TradingPost, Airfield, DroneWorks }
public enum UnitKind
{
    Militia, Rangers, Trucks,
    BlockGuard, BluffGuard, CropDusters,
    Regulars, Commandos, ArmoredCars, Gunships,
    RedGuards, Partisans, Mountaineers, Faithful, Troopers, Choppers,
    Tanks,
    // Drones, which anyone with drone works can build.
    ScoutQuads, GrenadeQuads, SuicideDrones, BomberDrones, TurretDrones, RobotDogs,
}

/// <summary>The place of a unit in a formation, whoever it belongs to.</summary>
public enum Role { Line, Rifles, Vehicles, Air }

public sealed record BuildingRule(string Name, Goods Cost, float Days, Goods Yield, string Effect)
{
    /// <summary>One that is there for what it makes.</summary>
    internal BuildingRule(string name, Goods cost, float days, Goods yield) : this(name, cost, days, yield, yield.Gain()) { }
}
/// <param name="Men">In the group you recruit, and in a full squad.</param>
/// <param name="Range">Metres it can shoot in a battle.</param>
/// <param name="Pace">Metres a second in a battle, on open ground.</param>
/// <param name="MostSquads">An army fields at most this many squads of the kind; more men make them larger.</param>
/// <param name="Crew">Men in each vehicle.</param>
/// <param name="IsVehicle">Drives on roads, shoots on the move, cannot hide, dig in or go indoors.</param>
public sealed record UnitRule(string Name, int Men, Goods Cost, float Days, float Power, float Speed, Goods Upkeep, string Effect, float Range, float Pace, int MostSquads, bool IsVehicle = false, int Crew = 1)
{
    public Role Role { get; init; } = IsVehicle ? Role.Vehicles : Role.Line;
    /// <summary>Goes straight over houses, rivers and woods, sees and is seen from everywhere, and cannot hold land.</summary>
    public bool Flies => Role == Role.Air;
    /// <summary>An aeroplane: it has to keep moving, so it makes one pass after another.</summary>
    public bool Circles { get; init; }
    /// <summary>How hard losses hit its morale. Less is braver.</summary>
    public float Nerve { get; init; } = 1;
    /// <summary>How much it gets out of digging in.</summary>
    public float Digs { get; init; } = 1;
    /// <summary>At home in the woods: moves freely there, hides better, and hits harder from hiding.</summary>
    public bool Woodsman { get; init; }
    /// <summary>How many militia each one counts for when it comes to keeping a county quiet, beside its strength.</summary>
    public float Order { get; init; } = 1;
    /// <summary>A machine: built at drone works by any faction, flown or driven by a few operators, and never afraid.</summary>
    public bool IsDrone { get; init; }
    /// <summary>People it takes to run one: what it draws from manpower.</summary>
    public float Operators { get; init; } = 1;
    /// <summary>How much it takes to destroy one, as against how hard it hits: most are as tough as they are strong.</summary>
    public float? Armor { get; init; }
    public float Toughness => Armor ?? Power;
    /// <summary>Attacks from straight above: walls, trenches and woods do not help against it.</summary>
    public bool Plunges { get; init; }
    /// <summary>Each one strikes once and is gone.</summary>
    public bool Expends { get; init; }
    /// <summary>Carries no weapon. It finds the hidden for its side, and lets its side shoot further.</summary>
    public bool Spots { get; init; }
    /// <summary>The building it is made in.</summary>
    public BuildingKind Workshop => IsDrone ? BuildingKind.DroneWorks : Flies ? BuildingKind.Airfield : BuildingKind.Barracks;
}
public sealed record SiteRule(Goods Cost, float Days, Goods Yield, string Effect)
{
    internal SiteRule(Goods cost, float days, Goods yield) : this(cost, days, yield, yield.Gain()) { }
}

/// <summary>Every number that balances the game, in one place. Yields and upkeep are per day.</summary>
public static class Rules
{
    public static readonly Goods StartingGoods = new(120, 30, 120);
    /// <summary>What each county beyond the first adds to the stores a faction starts with.</summary>
    public static readonly Goods StartingPerCounty = new(6, 1, 3);
    public static readonly Goods CapitalYield = new(14, 2, 6);
    public const int StartingMilitia = 100;
    public const int BuildingSlots = 3, CapitalSlots = 5;

    /// <summary>
    /// Km a day on foot across country, along a ruined interstate, and along a repaired one: soldiers cross a county
    /// in eight to ten hours. Times a unit's speed.
    /// </summary>
    public const float MarchSpeed = 95f, BrokenRoadSpeed = 110f, RoadSpeed = 125f;
    /// <summary>The same for a column of vehicles alone: gun trucks drive across a county in about an hour on a good road.</summary>
    public const float DriveSpeed = 190f, BrokenDriveSpeed = 320f, GoodDriveSpeed = 505f;
    /// <summary>Km a day in the air, times the aircraft's speed: helicopters fly about 140 km an hour.</summary>
    public const float FlySpeed = 1000f;
    public static readonly Goods RoadCost = new(0, 0, 25), RoadYield = new(0, 0, 1);
    public const float RoadDays = 4f;

    /// <summary>A share in words: 0.25 is "25%".</summary>
    public static string Percent(float share) => $"{MathF.Round(share * 100):0}%";

    // Looked up for every county every day and on every frame, so each rule is made once.
    private static readonly BuildingRule[] Buildings = Enum.GetValues<BuildingKind>().Select(Make).ToArray();
    private static readonly UnitRule[] Units = Enum.GetValues<UnitKind>().Select(Make).ToArray();
    private static readonly SiteRule[] Sites = Enum.GetValues<SiteKind>().Select(Make).ToArray();
    public static BuildingRule Of(BuildingKind kind) => Buildings[(int)kind];
    public static UnitRule Of(UnitKind kind) => Units[(int)kind];
    public static SiteRule Of(SiteKind kind) => Sites[(int)kind];

    private static BuildingRule Make(BuildingKind kind) => kind switch
    {
        BuildingKind.Farm => new("Farm", new(0, 0, 30), 4, new(3, 0, 0)),
        BuildingKind.Scrapyard => new("Scrapyard", new(0, 0, 35), 4, new(0, 0, 2)),
        BuildingKind.Still => new("Fuel still", new(0, 0, 40), 5, new(0, 2, 0)),
        BuildingKind.Barracks => new("Barracks", new(0, 0, 50), 6, default, "Recruit units here"),
        BuildingKind.RadioTower => new("Radio tower", new(0, 5, 40), 5, default, "Spreads influence faster to the counties around"),
        BuildingKind.Fort => new("Fort", new(0, 0, 60), 7, default, $"Defenders fight {(FortDefence - 1) * 100:0}% better, capture takes twice as long"),
        BuildingKind.Workshop => new("Workshop", new(0, 0, 45), 5, default, "Turns scrap into wares, which people want once they are fed. Many jobs"),
        BuildingKind.TradingPost => new("Trading post", new(0, 0, 40), 4, default, "Much more trade with the counties around"),
        BuildingKind.Airfield => new("Airfield", new(0, 15, 80), 8, default, "Recruit aircraft here"),
        BuildingKind.DroneWorks => new("Drone works", new(0, 20, 70), 6, default, "Build drones here: quadcopters, bombers, suicide drones, turret drones and robot dogs"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static UnitRule Make(UnitKind kind) => kind switch
    {
        UnitKind.Militia => new("Militia", 20, new(20, 0, 5), 2, 5f, 1.0f, new(2, 0, 0), "Cheap", Range: 130, Pace: 13, MostSquads: 16),
        UnitKind.Rangers => new("Rangers", 20, new(30, 0, 20), 4, 8.5f, 1.3f, new(2.4f, 0, 0), "Stronger and faster", Range: 185, Pace: 17, MostSquads: 10) { Role = Role.Rifles },
        UnitKind.Trucks => new("Gun trucks", 12, new(20, 20, 45), 6, 16.7f, 1.9f, new(1, 1, 0), "Strongest and fastest, burns fuel", Range: 155, Pace: 30, MostSquads: 8, IsVehicle: true, Crew: 3),

        // New Egypt: the city defends itself, block by block.
        UnitKind.BlockGuard => new("Block Guard", 30, new(18, 0, 4), 1.5f, 4.2f, 1.0f, new(2.2f, 0, 0), "Thirty neighbors at a time, quick and cheap to raise", Range: 125, Pace: 12, MostSquads: 18),
        UnitKind.BluffGuard => new("Bluff Guard", 20, new(26, 0, 14), 3, 7.5f, 0.9f, new(2.2f, 0, 0), "Hard to move once dug in", Range: 165, Pace: 12, MostSquads: 10) { Role = Role.Rifles, Digs = 1.9f, Nerve = 0.8f },
        UnitKind.CropDusters => new("Crop dusters", 2, new(10, 25, 45), 5, 70f, 3.2f, new(0.5f, 1.2f, 0), "Fast passes over the enemy. Fragile", Range: 120, Pace: 52, MostSquads: 5, IsVehicle: true) { Role = Role.Air, Circles = true },

        // The Board of Security: what is left of the army.
        UnitKind.Regulars => new("Regulars", 20, new(52, 0, 30), 5, 13f, 1.2f, new(3, 0, 0.3f), "Professional soldiers. Slow to train", Range: 155, Pace: 15, MostSquads: 12) { Nerve = 0.8f },
        UnitKind.Commandos => new("Commandos", 12, new(55, 0, 40), 7, 20f, 1.5f, new(2.4f, 0, 0.3f), "The best shots there are. Hide in woods", Range: 185, Pace: 18, MostSquads: 6) { Role = Role.Rifles, Nerve = 0.7f, Woodsman = true },
        UnitKind.ArmoredCars => new("Armored cars", 12, new(40, 30, 80), 8, 30f, 1.9f, new(1.5f, 1.5f, 0.4f), "Armored, with heavy guns", Range: 155, Pace: 28, MostSquads: 6, IsVehicle: true, Crew: 3) { Nerve = 0.8f },
        UnitKind.Tanks => new("Tanks", 4, new(60, 60, 150), 12, 95f, 1.4f, new(2, 3, 0.8f), "Heavy armor and a big gun. Thirsty, and slow to build", Range: 230, Pace: 22, MostSquads: 4, IsVehicle: true, Crew: 4) { Nerve = 0.6f },
        UnitKind.Gunships => new("Gunships", 4, new(30, 50, 130), 12, 85f, 3.6f, new(1, 2.5f, 0.8f), "Army attack helicopters. Nothing hits harder", Range: 165, Pace: 42, MostSquads: 5, IsVehicle: true, Crew: 2) { Role = Role.Air, Nerve = 0.8f },

        // The others: militia, former police and mountain units.
        UnitKind.RedGuards => new("Red Guards", 40, new(30, 0, 6), 2.5f, 4.4f, 1.0f, new(3.6f, 0, 0), "Workers with rifles, forty at a time", Range: 130, Pace: 14, MostSquads: 18) { Nerve = 0.9f },
        UnitKind.Partisans => new("Partisans", 20, new(26, 0, 12), 3, 7f, 1.3f, new(2.2f, 0, 0), "Strike from the woods", Range: 160, Pace: 16, MostSquads: 10) { Role = Role.Rifles, Woodsman = true },
        UnitKind.Mountaineers => new("Mountaineers", 20, new(30, 0, 18), 4, 8.8f, 1.35f, new(2.4f, 0, 0), "Long range, and deadly from the woods", Range: 185, Pace: 15, MostSquads: 10) { Role = Role.Rifles, Woodsman = true },
        UnitKind.Faithful => new("The Faithful", 20, new(20, 0, 5), 2, 5.2f, 1.0f, new(2, 0, 0), "Militia that rarely run", Range: 130, Pace: 13, MostSquads: 16) { Nerve = 0.5f },
        UnitKind.Troopers => new("Troopers", 20, new(28, 0, 18), 4, 8.4f, 1.1f, new(2.4f, 0, 0), "Former police. They keep a restless county quiet", Range: 130, Pace: 15, MostSquads: 10) { Role = Role.Rifles, Digs = 1.3f, Order = 2.5f },
        // Drones: cheap in people, fragile, and fearless. Men here are the machines; Operators the people behind them.
        UnitKind.ScoutQuads => new("Scout quads", 6, new(4, 6, 20), 2, 1f, 3.0f, new(0.3f, 0.5f, 0.1f), "Unarmed. Find the hidden for your whole side, and let it shoot further", Range: 260, Pace: 30, MostSquads: 2, IsVehicle: true) { Role = Role.Air, IsDrone = true, Spots = true, Operators = 0.34f, Armor = 3, Nerve = 0 },
        UnitKind.GrenadeQuads => new("Grenade quads", 8, new(6, 8, 30), 3, 9f, 2.8f, new(0.4f, 0.6f, 0.2f), "Drop grenades straight down: walls, trenches and woods do not help", Range: 90, Pace: 26, MostSquads: 4, IsVehicle: true) { Role = Role.Air, IsDrone = true, Plunges = true, Operators = 0.25f, Armor = 3, Nerve = 0 },
        UnitKind.SuicideDrones => new("Suicide drones", 10, new(4, 10, 30), 3, 200f, 3.4f, new(0.3f, 0.6f, 0.2f), "Strike from far off and from above, once each", Range: 280, Pace: 45, MostSquads: 3, IsVehicle: true) { Role = Role.Air, IsDrone = true, Plunges = true, Expends = true, Operators = 0.2f, Armor = 3, Nerve = 0 },
        UnitKind.BomberDrones => new("Bomber drones", 3, new(6, 20, 70), 7, 60f, 3.6f, new(0.5f, 1.4f, 0.4f), "Heavy bombs from above, pass after pass. Fragile", Range: 150, Pace: 40, MostSquads: 3, IsVehicle: true) { Role = Role.Air, IsDrone = true, Circles = true, Plunges = true, Operators = 0.67f, Armor = 14, Nerve = 0 },
        UnitKind.TurretDrones => new("Turret drones", 4, new(6, 16, 60), 6, 28f, 2.6f, new(0.4f, 1.2f, 0.4f), "A machine gun that flies and hovers", Range: 170, Pace: 24, MostSquads: 3, IsVehicle: true) { Role = Role.Air, IsDrone = true, Operators = 0.5f, Armor = 12, Nerve = 0 },
        UnitKind.RobotDogs => new("Robot dogs", 6, new(8, 10, 60), 6, 18f, 1.4f, new(0.4f, 1.0f, 0.5f), "Turrets on four legs: go where wheels cannot, and never panic", Range: 140, Pace: 14, MostSquads: 4, IsVehicle: true) { IsDrone = true, Operators = 0.34f, Armor = 16, Nerve = 0 },
        UnitKind.Choppers => new("Helicopters", 4, new(20, 35, 70), 8, 45f, 3.2f, new(1, 1.6f, 0), "Salvaged, with guns in the doors", Range: 145, Pace: 38, MostSquads: 5, IsVehicle: true, Crew: 2) { Role = Role.Air },
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static SiteRule Make(SiteKind kind) => kind switch
    {
        SiteKind.Bridge => new(new(0, 0, 60), 8, new(1, 0, 3)),
        SiteKind.Dam => new(new(0, 0, 80), 10, new(2, 0, 3)),
        SiteKind.Nuclear => new(new(0, 40, 200), 20, new(0, 6, 8)),
        SiteKind.Refinery => new(new(0, 0, 110), 12, new(0, 6, 0)),
        SiteKind.Research => new(new(0, 20, 120), 14, default, $"Influence spreads {Percent(ResearchInfluence - 1)} faster, building takes {Percent(1 - ResearchWork)} less time"),
        SiteKind.Distillery => new(new(0, 0, 50), 6, new(0, 3, 0)),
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

    /// <summary>Mountains, plateau, ridges and the rim: where mountain folk fight best.</summary>
    public static bool IsHigh(Terrain terrain) => terrain is Terrain.Mountain or Terrain.Plateau or Terrain.Ridge or Terrain.Rim;

    /// <summary>In a battle the land counts for less than that: most cover is where a squad stands.</summary>
    public static float HomeCover(Terrain terrain) => 1 + (Cover(terrain) - 1) * 0.4f;
    /// <summary>How much better an owner fights in a county with a fort.</summary>
    public const float FortDefence = 1.5f;

    /// <summary>What the computer expects a town to be worth to its defenders. A battle uses the streets and buildings instead.</summary>
    public static float TownDefence(TownSize size) => size switch { TownSize.City => 1.2f, TownSize.Town => 1.1f, TownSize.Village => 1.05f, _ => 1 };
    /// <summary>A computer army of this many men may split to fight in two places.</summary>
    public const int SplitFrom = 240;
    /// <summary>The computer sets out to attack when it is this many times as strong as it needs to be, and gives up below the second.</summary>
    public const float GoodOdds = 1.33f, HopelessOdds = 0.7f;

    /// <summary>With a research site: how much faster influence spreads, and how long building takes of what it did.</summary>
    public const float ResearchInfluence = 1.5f, ResearchWork = 0.75f;

    // Influence, 0 to 100 for each faction in each county.
    public const float AnnexInfluence = 50f, AnnexLead = 15f, EnvoyInfluence = 20f, EnvoyWait = 3f;
    /// <summary>Every county held makes the next one dearer to win over.</summary>
    public static Goods EnvoyCost(int counties) => new Goods(12, 0, 10) * (0.9f + 0.1f * counties);
    /// <summary>The most of each thing a faction can store.</summary>
    public static float Storage(int counties) => 250 + 25 * counties;

    // Capture, in days for one army with nobody in the way.
    public const float CaptureUnclaimedDays = 3f, CaptureEnemyDays = 4f;
    /// <summary>How much longer a county takes to capture when its people are wholly behind its owner.</summary>
    public const float LoyalHoldOut = 0.75f;

    // Diplomacy. Opinion runs from -100 to 100.
    public static readonly Goods GiftCost = new(15, 0, 25), TradeYield = new(3, 0, 3);
    public const float GiftOpinion = 14f, TradeOpinion = 5f, AllianceOpinion = 45f, TruceDays = 15f;

    // People. Counts are everyone living off a kind of work, children included.

    /// <summary>How many are alive at the start. Cities fell harder than the countryside, so this squeezes the difference.</summary>
    public static float Survivors(int before) => 8f * MathF.Pow(before, 0.6f);

    /// <summary>The yields above are the government's share at the normal levy. Counties make this many times as much.</summary>
    public const float OutputPerYield = 4f;
    public static float ShareOf(Levy levy) => levy switch { Levy.Low => 0.15f, Levy.High => 0.40f, _ => 0.25f };

    /// <summary>Part of people's savings that goes each day: to the levy, and to leaks and bad luck.</summary>
    public static float SavingsLost(Levy? levy) => levy switch { null => 0.01f, Levy.Low => 0.012f, Levy.High => 0.035f, _ => 0.018f };

    /// <summary>Daily wants of a thousand people who can afford them.</summary>
    public static float Want(Good good) => good switch { Good.Food => 1.3f, Good.Fuel => 0.12f, Good.Scrap => 0.28f, _ => 0.30f };
    /// <summary>Price in caps when there is just enough.</summary>
    public static float BasePrice(Good good) => good switch { Good.Food => 2f, Good.Fuel => 4f, Good.Scrap => 3f, _ => 7f };

    public const float LandJobs = 1400, FarmJobs = 1800, CityJobs = 9000;
    public static float WorkerJobs(BuildingKind kind) => kind switch
    {
        BuildingKind.Workshop => 2200, BuildingKind.Scrapyard => 1300, BuildingKind.Still => 900, BuildingKind.Barracks => 400, BuildingKind.RadioTower => 100, BuildingKind.Airfield => 300, _ => 0,
    };
    public static float WorkerJobs(SiteKind kind) => kind switch
    {
        SiteKind.Nuclear => 1800, SiteKind.Refinery => 1600, SiteKind.Research => 1200, SiteKind.Distillery => 900, SiteKind.Dam => 700, _ => 300,
    };
    /// <summary>Who works there, or null if it runs itself.</summary>
    public static Livelihood? JobsIn(BuildingKind kind) => kind switch
    {
        BuildingKind.Farm => Livelihood.Farmer, BuildingKind.TradingPost => Livelihood.Trader, BuildingKind.Fort => null, _ => Livelihood.Worker,
    };
    public const float WorkshopScrap = 3f, WorkshopWares = 7f, HandmadeWares = 0.4f;

    /// <summary>Most goods a day across a county line: no road, a ruined interstate, a repaired one, and more with a trading post.</summary>
    public const float TrackTrade = 2f, BrokenRoadTrade = 5f, RoadTrade = 14f, PostTrade = 6f;

    // Happiness, 0 to 100 for each culture in each county. Campaign.Cultures.cs adds these up.
    /// <summary>What people feel when nothing in particular goes well or badly.</summary>
    public const float PlainHappiness = 50;
    /// <summary>The living standard people have come to expect. Above it they are grateful, below it they are not.</summary>
    public const float PlainLife = 55;
    /// <summary>Having what a culture cares about most, or lacking it.</summary>
    public const float TasteHappiness = 8;
    public const float GrudgeHappiness = 20, ReliefHappiness = 15;
    /// <summary>Points lost for each share of the people who die as soldiers, or are taken as soldiers from one county.</summary>
    public const float GriefPerDead = 2500, DraftPerMan = 500;
    /// <summary>People get used to whoever rules them: up to this much, after so many days.</summary>
    public const float CustomHappiness = 14, CustomDays = 250;
    public static readonly Goods ReliefCost = new(25, 0, 10);
    /// <summary>Below this, a county turns on whoever runs it and starts to organize.</summary>
    public const float RestlessHappiness = 35;
    /// <summary>Organizing a rising goes from 0 to 100. At the first of these the government hears of it, from the second on a county rises along with its neighbour.</summary>
    public const float WarnAnger = 40, JoinAnger = 75;
    /// <summary>Days without another rising after one is over, twice as long each time it happens again, and days rebels hold out before they join the neighbour they rose for.</summary>
    public const float QuietDays = 60, HeldDays = 12;
    public const int MostRisings = 6;
    /// <summary>The share of people who could be asked to fight.</summary>
    public const float FightingAge = 0.04f;
    /// <summary>Days between one event and the next for a faction, on average.</summary>
    public const float EventEvery = 32f;
    /// <summary>Influence a faction starts with in its counties more than two steps from its capital.</summary>
    public const float FarInfluence = 65f;
    /// <summary>Days after the start before any computer faction will declare a war: the land rebuilds first.</summary>
    public const float OpeningPeace = 90f;
    /// <summary>Of the pool, the share ready at the start, and the share that becomes ready each day (times the doctrine's volunteers).</summary>
    public const float StartingManpower = 0.3f, ManpowerRefill = 0.015f;
    /// <summary>Squads a recruit order can train at once; each squad past the first adds this share to the time.</summary>
    public static readonly int[] Batches = [1, 2, 4];
    public const float BatchTime = 0.25f;
    /// <summary>Upkeep: added for each county the supplies cross that is not one's own, and the whole when cut off.</summary>
    public const float AbroadUpkeep = 0.2f, CutOffUpkeep = 2f;
    /// <summary>Share of an army that deserts each day its faction is out of food, times its upkeep.</summary>
    public const float ShortDesertion = 0.025f;
    /// <summary>Morale in battle while a truce the soldiers despise holds: they start shaken and never steady.</summary>
    public const float TruceSpirit = 0.5f;
    /// <summary>How much better fully trained soldiers fight than raw recruits.</summary>
    public const float VeteranEdge = 0.5f;
    /// <summary>Of a squad of suicide drones, the share that dives each second it has a target.</summary>
    public const float DroneDives = 0.18f;
    /// <summary>Days of upkeep in store at which a faction's armies are fully effective.</summary>
    public const float StoresDays = 10f;
    /// <summary>Commanders: how many each faction starts with, and how often a new one turns up (days).</summary>
    public const int FirstCommanders = 3, OfficerEvery = 45;
    /// <summary>What a point of skill above the middling 2.5 is worth in battle, and knowing exactly what the fight needs.</summary>
    public const float SkillEdge = 0.04f, SpecialityEdge = 1.15f;
    /// <summary>Loyalty: where it breaks, the ambition that takes a brigade along, and a chief's daily drift.</summary>
    public const float BreakingLoyalty = 10f, WarlordAmbition = 70f, ChiefDrift = 0.12f;
    /// <summary>A gift that keeps a chief content, and how much.</summary>
    public static readonly Goods ChiefGift = new(25, 0, 15);
    public const float ChiefGiftLoyalty = 15f;
    /// <summary>The influence a neighbour needs in a risen county for some of the rebels to come and fight beside it.</summary>
    public const float BandInfluence = 25f;
    /// <summary>Scout quadcopters: how much further (squared) they see the hidden, and how much further their side shoots.</summary>
    public const float ScoutSight = 9f, ScoutRange = 1.15f;
    /// <summary>What a won battle teaches the winners, and a lost one the survivors.</summary>
    public const float WonTraining = 0.08f, LostTraining = 0.03f;
    /// <summary>How long a truce offered to the Board in the first days holds.</summary>
    public const float OfferedTruce = 180f;
    /// <summary>With this many counties a free state starts to act like the others.</summary>
    public const int GreatPower = 25;
    public static readonly Goods RebelGoods = new(60, 0, 30);
    /// <summary>What a county with self-rule pays, and how much its people like it.</summary>
    public const float SelfRuleShare = 0.5f, SelfRuleHappiness = 6;

    // Moving. A household that goes without for a while looks for somewhere better within a few days' walk.

    /// <summary>Households that go without more than this, 0 to 1, are in need: they think of leaving, or of joining an army.</summary>
    public const float InNeed = 0.25f;
    /// <summary>Share of a kind of household that leaves each day, by how much it goes without.</summary>
    public static float Leaving(float unmet) => Math.Clamp((unmet - InNeed) * 0.04f, 0, 0.03f);
    public const int GatherDays = 4;
    public const float SmallestGroup = 40, FamilySpeed = 0.26f, FarthestWalk = 9; // families walk about 25 km a day

    /// <summary>Locals join an army only where its side is this well liked, and only while there is food to spare.</summary>
    public const float SignUpInfluence = 20, SignUpFood = 60, SignUpSpare = 2, SignUpScrap = 10;
    /// <summary>Soldiers who go home at a time.</summary>
    public const int SentHome = 20;

    // Battles: what plans and formations do. The finer points of fighting are in Skirmish*.cs, beside the code.

    /// <summary>Militia side by side that make a line.</summary>
    public const int LineLength = 3;
    /// <summary>How many times harder to hit squads in a line are, and trucks with militia beside them.</summary>
    public const float LineCover = 1.2f, EscortCover = 1.25f;
    /// <summary>How much harder people are to hit while they run from place to place, and in an assault.</summary>
    public const float MovingCover = 1.3f, AssaultCover = 1.7f;
    /// <summary>An attacker with this many times the strength that is left to the defender may take twice as long.</summary>
    public const float ClearlyStronger = 1.25f;
    /// <summary>How much harder rifles find it to bring down an aircraft than vehicle guns and other aircraft do.</summary>
    public const float AirCover = 1.35f;
    public const float OverwatchPower = 1.15f, SpotterRange = 1.15f, AssaultPower = 1.35f;
    /// <summary>An army falls back by itself when it has less than this share of its strength left.</summary>
    public static float GivesUpAt(Resolve resolve) => resolve switch { Resolve.Careful => 0.65f, Resolve.Steady => 0.38f, _ => 0f };
}
