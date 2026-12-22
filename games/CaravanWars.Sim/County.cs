namespace CaravanWars.Sim;

public enum ProjectKind { Building, Site, Road }

/// <summary>Something being built or repaired. A county works on one at a time.</summary>
public sealed class Project
{
    public required ProjectKind Kind { get; init; }
    public BuildingKind Building { get; init; }
    public Site? Site { get; init; }
    public required string Name { get; init; }
    public required float TotalDays { get; init; }
    public float DaysLeft { get; internal set; }
    public float Done => 1f - DaysLeft / TotalDays;
}

/// <summary>What changes about a province during a game. The land itself is <see cref="Province"/>.</summary>
public sealed class County
{
    internal readonly List<BuildingKind> BuildingList = new();
    internal readonly HashSet<Site> RestoredSites = new();
    internal float[] Influence, EnvoyDay;

    internal County(Province province, int factions)
    {
        Province = province;
        Influence = new float[factions];
        EnvoyDay = new float[factions];
        Array.Fill(EnvoyDay, float.MinValue);
    }

    /// <summary>Make room for one more.</summary>
    internal void AddFaction()
    {
        Array.Resize(ref Influence, Influence.Length + 1);
        Array.Resize(ref EnvoyDay, EnvoyDay.Length + 1);
    }

    public Province Province { get; }
    public Faction? Owner { get; internal set; }
    public IReadOnlyList<BuildingKind> Buildings => BuildingList;
    public bool Has(BuildingKind kind) => BuildingList.Contains(kind);
    public bool IsRestored(Site site) => RestoredSites.Contains(site);
    /// <summary>Is the interstate through here fit to drive?</summary>
    public bool RoadRepaired { get; internal set; }
    public Project? Project { get; internal set; }
    public UnitKind? Recruiting { get; internal set; }
    public float RecruitDaysLeft { get; internal set; }
    /// <summary>How many squads the batch in training holds.</summary>
    public int RecruitSquads { get; internal set; } = 1;
    public Faction? Capturer { get; internal set; }
    /// <summary>Its zones of control, the middle first. The county falls when one side has them all.</summary>
    public IReadOnlyList<Zone> Zones { get; internal set; } = [];
    /// <summary>Who won the last fight here and is pressing on.</summary>
    internal Faction? Pressing { get; set; }
    /// <summary>0..1 of the way to changing hands.</summary>
    public float CaptureProgress { get; internal set; }

    // --- People and market. Updated once a day by Campaign.Economy.cs.
    internal readonly float[] Folk = new float[4], Savings = new float[4], Lives = new float[4], Jobs = new float[4];
    internal readonly float[] Price = new float[4], Made = new float[4], Wanted = new float[4], Got = new float[4], Store = new float[4], In = new float[4], Out = new float[4];

    public float People => Folk.Sum();
    public float PeopleIn(Livelihood work) => Folk[(int)work];
    /// <summary>All savings in the county, in caps.</summary>
    public float Wealth => Savings.Sum();
    /// <summary>Savings per hundred people.</summary>
    public float WealthEach => People < 1 ? 0 : Wealth / People * 100f;
    /// <summary>Standard of living, 0 to 100: mostly food, then fuel, wares and savings.</summary>
    public float Life { get; internal set; } = 45;
    public float LifeOf(Livelihood work) => Lives[(int)work];
    /// <summary>Share of the jobs of one kind that are filled.</summary>
    public float Staffing(Livelihood work) => Jobs[(int)work] < 1 ? 1 : Math.Min(1, Folk[(int)work] / Jobs[(int)work]);
    public float PriceOf(Good good) => Price[(int)good];
    /// <summary>Savings per hundred people of one kind.</summary>
    public float WealthEachOf(Livelihood work) => Folk[(int)work] < 1 ? 0 : Savings[(int)work] / Folk[(int)work] * 100f;
    public float JobsFor(Livelihood work) => Jobs[(int)work];
    /// <summary>1 is the base price, 2 is double.</summary>
    public float PriceLevel(Good good) => Price[(int)good] / Rules.BasePrice(good);
    public float MadeOf(Good good) => Made[(int)good];
    public float WantedOf(Good good) => Wanted[(int)good];
    /// <summary>Goods a day arriving from other counties, less what leaves.</summary>
    public float NetImport(Good good) => In[(int)good] - Out[(int)good];
    public float TradeVolume => In.Sum() + Out.Sum();

    internal readonly float[] Unmet = new float[4];
    internal readonly Need[] Lacks = new Need[4];
    /// <summary>How badly off these households are, 0 to 1. Above a quarter they start to leave.</summary>
    public float UnmetOf(Livelihood work) => Unmet[(int)work];
    /// <summary>What they lack most.</summary>
    public Need LackOf(Livelihood work) => Lacks[(int)work];
    /// <summary>People a day who moved here or away lately.</summary>
    public float Arrived { get; internal set; }
    public float Left { get; internal set; }
    public Need LeftFor { get; internal set; }

    // --- Cultures. Kept up by Campaign.Cultures.cs.
    internal float[] Mix = [], Moods = [];
    /// <summary>The share of people here who belong to a culture, 0 to 1.</summary>
    public float ShareOf(Culture culture) => Mix[culture.Index];
    /// <summary>0 to 100.</summary>
    public float HappinessOf(Culture culture) => Moods[culture.Index];
    /// <summary>How happy people are, 0 to 100, with everyone counted.</summary>
    public float Happiness { get; internal set; } = 50;
    /// <summary>What is left of the anger at being conquered, and of the thanks for help, 0 to 1.</summary>
    public float Grudge { get; internal set; }
    public float Relief { get; internal set; }
    /// <summary>Happiness from something that happened lately (an event), fading over the weeks.</summary>
    public float Lately { get; internal set; }
    public string LatelyWhy { get; internal set; } = "";
    /// <summary>Points of happiness lost over people taken as soldiers lately.</summary>
    public float Drafted { get; internal set; }
    /// <summary>How far people are with organizing a rising, 0 to 100. At 100 they take up arms.</summary>
    public float Anger { get; internal set; }
    /// <summary>How often it rose so far.</summary>
    public int Risings { get; internal set; }
    /// <summary>After a rising is over, nobody has the strength for another before this day.</summary>
    public float QuietUntil { get; internal set; }
    /// <summary>Days under the same ruler.</summary>
    public int Ruled { get; internal set; }
    /// <summary>It runs its own affairs and pays half.</summary>
    public bool SelfRule { get; internal set; }

    public float InfluenceOf(Faction f) => Influence[f.Index];
}

/// <summary>What changes about a faction during a game.</summary>
public sealed class Treasury
{
    public Goods Stock { get; internal set; }
    public Levy Levy { get; internal set; } = Levy.Normal;
    public Creed Creed { get; internal set; }
    /// <summary>The culture its rulers come from.</summary>
    public Culture Culture { get; internal set; } = Culture.OnlyOne[0];
    /// <summary>Points of happiness lost over the dead of its wars.</summary>
    public float Grief { get; internal set; }
    /// <summary>Null once the faction has been beaten.</summary>
    public Province? Capital { get; internal set; }
    public bool IsOut => Capital is null;
    /// <summary>For a faction that rose: the neighbour it wants to join, and for how many days it has held out.</summary>
    public Faction? Aim { get; internal set; }
    internal int Held { get; set; }
    /// <summary>Events it has had (by id), the one before, and when the next is due.</summary>
    internal HashSet<string> Seen { get; } = new();
    internal string? Last { get; set; }
    internal float NextEvent { get; set; }
    /// <summary>Steps of its story so far, and the day each was taken.</summary>
    public Dictionary<string, float> Flags { get; } = new();
    /// <summary>Out of food or fuel at the last count: troops are deserting.</summary>
    public bool Starving { get; internal set; }
    /// <summary>People ready to serve; less than zero until first asked (see <see cref="Campaign.ManpowerOf"/>).</summary>
    public float Manpower { get; internal set; } = -1;
    /// <summary>Squads a recruit order trains at once.</summary>
    public int Batch { get; internal set; } = 1;
    /// <summary>How well its stores keep its armies going, counted once a day (see <see cref="Campaign.StoresOf"/>).</summary>
    public float Stores { get; internal set; } = 1;
    /// <summary>The commander whose loyalty has run out, while the faction decides what to do about them.</summary>
    public Commander? Breaking { get; internal set; }
    /// <summary>The day until which its troops fight with broken morale.</summary>
    public float ShakenUntil { get; internal set; }
}
