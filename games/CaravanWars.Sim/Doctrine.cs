using Rose.Data;

namespace CaravanWars.Sim;

/// <summary>
/// What makes a faction itself: the troops it can raise and the way it rules. Everything else is the same for all.
/// Numbers are multipliers unless they say points; 1 and 0 change nothing. A data asset, one file per faction in
/// <c>Data/Doctrines</c>: change one in the inspector (F1, Windows, Data) and the game changes with it.
/// </summary>
[DataAsset]
public sealed partial class Doctrine : DataAsset
{
    [DataTip("The faction it belongs to, by its id in tennessee.factions")]
    public string FactionId = "plain";

    /// <summary>Its own kinds of unit, and the drones anyone can build.</summary>
    public bool CanRaise(UnitKind kind) => Roster.Contains(kind) || Rules.Of(kind).IsDrone;

    [DataTip("What it recruits: troops of the line, specialists, vehicles, aircraft, then anything else. Drones come on top")]
    public List<UnitKind> Roster = [UnitKind.Militia, UnitKind.Rangers, UnitKind.Trucks, UnitKind.Choppers];
    [DataTip("The troops it starts with, in its capital")]
    public List<Troops> Start = [new(UnitKind.Militia, Rules.StartingMilitia)];
    [DataTip("Troops it starts with away from the capital, by county: where a big faction keeps order")]
    public List<Garrison> Garrisons = [];
    [DataTip("How much more of what its counties make it collects")]
    public float Tax = 1;
    [DataTip("It starts with a fort and barracks wherever it keeps a garrison: bases, not just camps")]
    public bool Bases;
    [DataTip("Locals sign up with its armies. A professional army takes no volunteers")]
    public bool SignUps = true;
    [DataTip("How long its recruits train, against the usual time")]
    public float TrainingDays = 1;
    [DataTip("How trained its new soldiers are, from 0 (raw) to 1 (veterans)")]
    [DataRange(0, 1)]
    public float RecruitTraining;
    [DataTip("How trained the troops it starts with are, from 0 (raw) to 1 (veterans)")]
    [DataRange(0, 1)]
    public float StartTraining;
    [DataTip("The share of its pool that will ever be ready to serve: less where people do not trust it to come back")]
    [DataRange(0, 1)]
    public float ManpowerShare = 1;
    [DataTip("Days before the computer takes it on the attack, beyond its own land and against anyone but rebels")]
    public float Mobilizes;
    [DataTip("What locals become when they sign up with an army")]
    public UnitKind Volunteer = UnitKind.Militia;
    [DataTip("How many locals sign up, against the usual")]
    public float Volunteers = 1;
    [DataTip("How well its troops fight in its own counties")]
    public float AtHome = 1;
    [DataTip("How well its troops fight in high country")]
    public float InHills = 1;
    [DataTip("How fast its influence spreads")]
    public float Influence = 1;
    [DataTip("What its envoys cost")]
    public float EnvoyCost = 1;
    [DataTip("How many people stand watch in its towns")]
    public float Watch = 1;
    [DataTip("How close its farthest counties are to rising on the first day (anger, of the 100 at which they rise). Nearer the capital it is less, down to a quarter next door")]
    [DataRange(0, 100)]
    public float Resented;
    [DataTip("Points of happiness for people of other cultures under its rule")]
    public float Strangers;
    [DataTip("What those people say about it")]
    public string StrangersSay = "";
    [DataTip("The computer builds one barracks for so many counties: those who train slowly need more")]
    public int Barracks = 8;
    [DataTip("Points of happiness where everyone works for a wage")]
    public float Workers;
    [DataTip("Points of happiness where everyone trades")]
    public float Traders;
    [DataTip("What a player should know before choosing it: the good")]
    public List<string> Strong = [];
    [DataTip("What a player should know before choosing it: the bad")]
    public List<string> Weak = [];

    /// <summary>No ways of its own: what tests of the general rules play with.</summary>
    public static Doctrine Plain { get; } = new();

    /// <summary>Counties that rose: militia, whatever rifles they had, and trucks.</summary>
    public static Doctrine Rebels => CaravanData.DoctrineOf("rebels") ?? Plain;

    public static Doctrine Of(string faction) => CaravanData.DoctrineOf(faction) ?? Plain;
}

/// <summary>So many men of a kind.</summary>
[DataStruct]
public partial record struct Troops(UnitKind Kind, int Men);

/// <summary>Troops kept in a county, by name.</summary>
[DataStruct]
public partial record struct Garrison(string County, UnitKind Kind, int Men);
