using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>A body of troops standing in a province or marching to the next one on its route.</summary>
public sealed class Army
{
    internal readonly List<Province> Path = new();

    internal Army(int id, Faction faction, string name, int troops, Province at)
    {
        Id = id;
        Faction = faction;
        Name = name;
        Troops = troops;
        Province = at;
    }

    public int Id { get; }
    public Faction Faction { get; }
    public string Name { get; }
    public int Troops { get; internal set; }
    /// <summary>Where it stands, or the province it is marching out of.</summary>
    public Province Province { get; internal set; }
    /// <summary>Provinces still ahead, next first. Empty when it is not marching.</summary>
    public IReadOnlyList<Province> Route => Path;
    /// <summary>0..1 of the way from <see cref="Province"/> to the next one.</summary>
    public float Progress { get; internal set; }
    public bool IsMarching => Path.Count > 0;
    public Province? Destination => Path.Count > 0 ? Path[^1] : null;
    public Vector2 Position => Path.Count == 0 ? Province.Center : Vector2.Lerp(Province.Center, Path[0].Center, Progress);
}
