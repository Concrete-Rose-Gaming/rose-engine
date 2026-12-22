using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>A body of troops standing in a province or marching to the next one on its route.</summary>
public sealed class Army
{
    internal readonly List<Province> Path = new();
    internal readonly float[] Men = new float[Enum.GetValues<UnitKind>().Length];

    internal Army(int id, Faction faction, string name, Province at)
    {
        Id = id;
        Faction = faction;
        Name = name;
        Province = at;
    }

    public int Id { get; }
    public Faction Faction { get; }
    public string Name { get; }
    /// <summary>Take on willing locals wherever it stands.</summary>
    public bool SignsUp { get; internal set; } = true;
    /// <summary>Ordered to storm the part of its own city an enemy holds. Without the order it keeps to its side.</summary>
    public bool Storms { get; internal set; }
    /// <summary>Its commander, or the chief of a tribal band.</summary>
    public Commander? Commander { get; internal set; }
    /// <summary>A tribal band: it fights beside its faction as an ally, under its own chief, and takes nobody's orders.</summary>
    public bool IsTribal { get; internal init; }
    /// <summary>For a brigade: what it is meant to be, which it fills itself up to.</summary>
    public BrigadePlan? Plan { get; internal init; }
    public bool Reinforces { get; internal set; } = true;
    /// <summary>What it costs to keep, times the usual: more far from home, double cut off.</summary>
    public float Upkeep { get; internal set; } = 1;
    /// <summary>Locals who joined at the last count.</summary>
    public float Joined { get; internal set; }
    public int Troops => (int)MathF.Round(Men.Sum());
    public int Count(UnitKind kind) => (int)MathF.Round(Men[(int)kind]);
    /// <summary>Fighting strength on open ground: one militiaman is 1.</summary>
    public float Power => Enum.GetValues<UnitKind>().Sum(k => Men[(int)k] * Rules.Of(k).Power);
    /// <summary>Somebody to take and hold land. Aircraft alone cannot.</summary>
    /// <summary>Its ground troops are all vehicles, so it drives.</summary>
    /// <summary>0 for raw recruits, 1 for veterans: how much better they fight (see <see cref="Campaign.TrainingEdge"/>).</summary>
    public float Training { get; internal set; }

    /// <summary>Men joining: the army's training becomes the average of old hands and new.</summary>
    internal void Add(UnitKind kind, float men, float training)
    {
        var had = Men.Sum();
        if (had + men > 0) Training = (Training * had + training * men) / (had + men);
        Men[(int)kind] += men;
    }

    public bool IsFull => Plan is null || Plan.Parts.All(p => Men[(int)p.Kind] >= p.Squads * Rules.Of(p.Kind).Men - 0.5f);
    public bool Drives => Enum.GetValues<UnitKind>().Where(k => Men[(int)k] >= 1 && !Rules.Of(k).Flies).All(k => Rules.Of(k).IsVehicle) && HasGroundTroops;
    public bool HasGroundTroops => Enum.GetValues<UnitKind>().Any(k => Men[(int)k] >= 1 && !Rules.Of(k).Flies);
    public bool HasAircraft => Enum.GetValues<UnitKind>().Any(k => Men[(int)k] >= 1 && Rules.Of(k).Flies);
    /// <summary>It moves as fast as its slowest unit.</summary>
    public float Speed => Enum.GetValues<UnitKind>().Where(k => Men[(int)k] > 0.5f).Select(k => Rules.Of(k).Speed).DefaultIfEmpty(1f).Min();
    /// <summary>Where it stands, or the province it is marching out of.</summary>
    public Province Province { get; internal set; }
    /// <summary>Provinces still ahead, next first. Empty when it is not marching.</summary>
    public IReadOnlyList<Province> Route => Path;
    /// <summary>0..1 of the way from <see cref="Province"/> to the next one.</summary>
    public float Progress { get; internal set; }
    public bool IsMarching => Path.Count > 0;
    public bool IsFighting { get; internal set; }
    /// <summary>0 to 100. Falls while enemies hold the road home.</summary>
    public float Supply { get; internal set; } = 100;
    public bool IsCutOff { get; internal set; }
    internal Province? CameFrom { get; set; }
    internal int ArrivedAt { get; set; }
    /// <summary>The step until which it regroups after a fight.</summary>
    internal int RestUntil { get; set; }
    /// <summary>A town's own watch, which exists only while it fights.</summary>
    public bool IsWatch { get; internal init; }
    /// <summary>Beaten and falling back: it neither fights nor takes orders until it gets there.</summary>
    public bool IsRetreating { get; internal set; }
    /// <summary>In its province, and not out on the road.</summary>
    internal bool IsPresent => Progress == 0 && !IsRetreating;
    public Province? Destination => Path.Count > 0 ? Path[^1] : null;
    public Vector2 Position => Path.Count == 0 ? Province.Center : Vector2.Lerp(Province.Center, Path[0].Center, Progress);
}
