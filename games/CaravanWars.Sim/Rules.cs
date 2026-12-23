using System.Globalization;
using Rose.Data;

namespace CaravanWars.Sim;

/// <summary>An amount of each thing a faction can stockpile.</summary>
[DataStruct]
public partial record struct Goods(float Food, float Fuel, float Scrap)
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
/// <summary>
/// One kind of unit: what it costs, how it fights, what it is good at. A data asset, one file per kind in
/// <c>Data/Units</c>: change one in the inspector (F1, Windows, Data) and the game changes with it.
/// </summary>
[DataAsset]
public sealed partial class UnitDef : DataAsset
{
    [DataTip("Which unit this is. Every kind has exactly one file")]
    public UnitKind Kind;
    public string Name = "";
    [DataTip("One line for the recruit menu")]
    public string Effect = "";
    [DataTip("Its place in a formation")]
    public Role Role = Role.Line;

    [DataTip("In the group you recruit, and in a full squad")]
    public int Men = 20;
    public Goods Cost;
    [DataTip("Days to recruit a group")]
    public float Days = 2;
    [DataTip("A day, for the whole group")]
    public Goods Upkeep;

    [DataTip("How hard a group hits, against militia's 5")]
    public float Power = 5;
    [DataTip("How fast it marches on the map, against militia's 1")]
    public float Speed = 1;
    [DataTip("Metres it can shoot in a battle")]
    public float Range = 130;
    [DataTip("Metres a second in a battle, on open ground")]
    public float Pace = 13;
    [DataTip("An army fields at most this many squads of the kind; more men make them larger")]
    public int MostSquads = 10;

    [DataTip("Drives on roads, shoots on the move, cannot hide, dig in or go indoors")]
    public bool IsVehicle;
    [DataTip("Men in each vehicle")]
    public int Crew = 1;
    [DataTip("An aeroplane: it has to keep moving, so it makes one pass after another")]
    public bool Circles;
    [DataTip("How hard losses hit its morale. Less is braver; 0 never runs")]
    [DataRange(0, 2)]
    public float Nerve = 1;
    [DataTip("How much it gets out of digging in")]
    public float Digs = 1;
    [DataTip("At home in the woods: moves freely there, hides better, and hits harder from hiding")]
    public bool Woodsman;
    [DataTip("How many militia each one counts for when it comes to keeping a county quiet, beside its strength")]
    public float Order = 1;

    [DataTip("A machine: built at drone works by any faction, run by a few operators, and never afraid")]
    public bool IsDrone;
    [DataTip("People it takes to run one: what it draws from manpower")]
    public float Operators = 1;
    [DataTip("How much it takes to destroy one. 0: as tough as it is strong (its power)")]
    public float Armor;
    [DataTip("Attacks from straight above: walls, trenches and woods do not help against it")]
    public bool Plunges;
    [DataTip("Each one strikes once and is gone")]
    public bool Expends;
    [DataTip("Carries no weapon. It finds the hidden for its side, and lets its side shoot further")]
    public bool Spots;

    /// <summary>Goes straight over houses, rivers and woods, sees and is seen from everywhere, and cannot hold land.</summary>
    public bool Flies => Role == Role.Air;
    public float Toughness => Armor > 0 ? Armor : Power;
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
    private static readonly SiteRule[] Sites = Enum.GetValues<SiteKind>().Select(Make).ToArray();
    public static BuildingRule Of(BuildingKind kind) => Buildings[(int)kind];
    /// <summary>A kind of unit, from the game's data (see <see cref="CaravanData"/>).</summary>
    public static UnitDef Of(UnitKind kind) => CaravanData.Units[(int)kind];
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
