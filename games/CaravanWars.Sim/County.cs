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
    internal readonly float[] Influence, EnvoyDay;

    internal County(Province province, int factions)
    {
        Province = province;
        Influence = new float[factions];
        EnvoyDay = new float[factions];
        Array.Fill(EnvoyDay, float.MinValue);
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
    public Faction? Capturer { get; internal set; }
    /// <summary>0..1 of the way to changing hands.</summary>
    public float CaptureProgress { get; internal set; }

    public float InfluenceOf(Faction f) => Influence[f.Index];
}

/// <summary>What changes about a faction during a game.</summary>
public sealed class Treasury
{
    public Goods Stock { get; internal set; }
    /// <summary>Null once the faction has been beaten.</summary>
    public Province? Capital { get; internal set; }
    public bool IsOut => Capital is null;
    /// <summary>Out of food or fuel at the last count: troops are deserting.</summary>
    public bool Starving { get; internal set; }
}
