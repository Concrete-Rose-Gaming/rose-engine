namespace CaravanWars.Sim;

/// <summary>
/// What makes a faction itself: the troops it can raise and the way it rules. Everything else is the same for all.
/// Numbers are multipliers unless they say points; 1 and 0 change nothing.
/// </summary>
public sealed record Doctrine(string Id)
{
    /// <summary>Its own kinds of unit, and the drones anyone can build.</summary>
    public bool CanRaise(UnitKind kind) => Roster.Contains(kind) || Rules.Of(kind).IsDrone;

    /// <summary>What it recruits: troops of the line, specialists, vehicles, aircraft. Drones come on top (see <see cref="CanRaise"/>).</summary>
    public UnitKind[] Roster { get; init; } = [UnitKind.Militia, UnitKind.Rangers, UnitKind.Trucks, UnitKind.Choppers];
    public (UnitKind Kind, int Men)[] Start { get; init; } = [(UnitKind.Militia, Rules.StartingMilitia)];
    /// <summary>Troops it starts with away from the capital, by county name: where a big faction keeps order.</summary>
    public (string County, UnitKind Kind, int Men)[] Garrisons { get; init; } = [];
    /// <summary>How much more of what its counties make it collects.</summary>
    public float Tax { get; init; } = 1;
    /// <summary>It starts with a fort and barracks wherever it keeps a garrison: bases, not just camps.</summary>
    public bool Bases { get; init; }
    /// <summary>
    /// How it gets soldiers. Most take whoever will come: locals sign up with armies, and recruits train in the usual
    /// time. A professional army takes no volunteers, trains its recruits longer, and turns out trained soldiers.
    /// </summary>
    public bool SignUps { get; init; } = true;
    public float TrainingDays { get; init; } = 1;
    /// <summary>How trained its new soldiers are, from 0 (raw) to 1 (veterans), and those it starts with.</summary>
    public float RecruitTraining { get; init; }
    public float StartTraining { get; init; }
    /// <summary>The share of its pool that will ever be ready to serve: less where people do not trust it to come back.</summary>
    public float ManpowerShare { get; init; } = 1;
    /// <summary>Days before the computer takes it on the attack, beyond its own land and against anyone but rebels.</summary>
    public float Mobilizes { get; init; }
    /// <summary>What locals become when they sign up with an army.</summary>
    public UnitKind Volunteer { get; init; } = UnitKind.Militia;
    public float Volunteers { get; init; } = 1;
    /// <summary>How well its troops fight in its own counties, and in high country.</summary>
    public float AtHome { get; init; } = 1;
    public float InHills { get; init; } = 1;
    public float Influence { get; init; } = 1;
    public float EnvoyCost { get; init; } = 1;
    /// <summary>How many people stand watch in its towns.</summary>
    public float Watch { get; init; } = 1;
    /// <summary>
    /// How close its farthest counties are to rising on the first day (anger, of the 100 at which they rise). Nearer
    /// the capital it is less, down to a quarter next door, and people there are more used to its rule.
    /// </summary>
    public float Resented { get; init; }
    /// <summary>Points of happiness for people of other cultures under its rule.</summary>
    public float Strangers { get; init; }
    /// <summary>The computer builds one barracks for so many counties: those who train slowly need more.</summary>
    internal int Barracks { get; init; } = 8;
    public string StrangersSay { get; init; } = "";
    /// <summary>Points of happiness where everyone works for a wage, and where everyone trades. Counties are somewhere in between.</summary>
    public float Workers { get; init; }
    public float Traders { get; init; }
    /// <summary>What a player should know before choosing it, good and bad.</summary>
    public string[] Strong { get; init; } = [];
    public string[] Weak { get; init; } = [];

    /// <summary>No ways of its own: what tests of the general rules play with.</summary>
    public static readonly Doctrine Plain = new("plain");
    /// <summary>Counties that rose: militia, whatever rifles they had, and trucks.</summary>
    public static readonly Doctrine Rebels = new("rebels") { Roster = [UnitKind.Militia, UnitKind.Partisans, UnitKind.Trucks], Volunteers = 1.2f };

    private static readonly Doctrine[] All =
    [
        new("memphis")
        {
            Roster = [UnitKind.BlockGuard, UnitKind.BluffGuard, UnitKind.Trucks, UnitKind.CropDusters], Start = [(UnitKind.BlockGuard, 120)], Volunteer = UnitKind.BlockGuard,
            AtHome = 1.2f, Watch = 1.5f, Influence = 0.75f, EnvoyCost = 1.4f,
            Strong = ["Large units, quick and cheap to raise", $"Fights {Rules.Percent(0.2f)} better in its own counties", "Larger town watches"],
            Weak = [$"Influence spreads {Rules.Percent(0.25f)} slower", $"Envoys cost {Rules.Percent(0.4f)} more"],
        },
        new("nashville")
        {
            // A few highly trained units, not a mass army, and a professional's way of replacing them.
            Roster = [UnitKind.Regulars, UnitKind.Commandos, UnitKind.ArmoredCars, UnitKind.Gunships, UnitKind.Tanks], Start = [(UnitKind.Regulars, 60), (UnitKind.Commandos, 24), (UnitKind.ArmoredCars, 8)],
            Garrisons =
            [
                ("Montgomery", UnitKind.Regulars, 20), ("Madison", UnitKind.Regulars, 20), ("Madison", UnitKind.ArmoredCars, 8),
                ("Maury", UnitKind.Regulars, 20), ("Putnam", UnitKind.Regulars, 20), ("Sumner", UnitKind.Regulars, 20),
                ("Sullivan", UnitKind.Regulars, 20), ("Washington", UnitKind.Regulars, 20), ("Hamblen", UnitKind.Regulars, 20),
            ],
            SignUps = false, TrainingDays = 1.6f, Mobilizes = 30, RecruitTraining = 0.6f, StartTraining = 1, ManpowerShare = 0.35f,
            Volunteers = 0.8f, AtHome = 1.2f, Watch = 1.8f, Bases = true, Tax = 1.5f, Barracks = 4, Influence = 1.2f, EnvoyCost = 0.8f, Resented = 80,
            Strong = ["The best troops in the state", "Real army gunships", $"People trust the uniform: influence spreads {Rules.Percent(0.2f)} faster", $"Disciplined: fights {Rules.Percent(0.2f)} better in its own counties", $"A state that still collects taxes: {Rules.Percent(0.5f)} more from each county", "Bases with forts and barracks across the state, and a strong watch"],
            Weak = ["Few soldiers, and slow to train more: nobody signs up, and recruits train for longer", $"People do not trust it with their sons: only {Rules.Percent(0.35f)} of its pool will ever serve", "Hated, most of all far from Nashville: the counties at the edges of the state are close to rising"],
        },
        new("murfreesboro")
        {
            Roster = [UnitKind.RedGuards, UnitKind.Partisans, UnitKind.Trucks, UnitKind.Choppers], Start = [(UnitKind.RedGuards, 120)], Volunteer = UnitKind.RedGuards,
            Volunteers = 1.3f, Workers = 14, Traders = -60,
            Strong = ["Recruits forty at a time", $"{Rules.Percent(0.3f)} more locals sign up", "Workers are happier"],
            Weak = ["Poorly armed, one for one", "Traders resent it"],
        },
        new("knoxville")
        {
            Roster = [UnitKind.Militia, UnitKind.Mountaineers, UnitKind.Trucks, UnitKind.Choppers], Start = [(UnitKind.Militia, 60), (UnitKind.Mountaineers, 24)],
            InHills = 1.1f, Volunteers = 0.8f, Strangers = -9, StrangersSay = "They know that flag",
            Strong = [$"Fights {Rules.Percent(0.1f)} better in mountains, ridges and hills", "Mountaineers ambush from the woods"],
            Weak = ["Every other culture is unhappier under it, and rises sooner", "Fewer locals sign up"],
        },
        new("chattanooga")
        {
            Roster = [UnitKind.Faithful, UnitKind.Troopers, UnitKind.Trucks, UnitKind.Choppers], Start = [(UnitKind.Faithful, 100)], Volunteer = UnitKind.Faithful,
            Influence = 1.35f, EnvoyCost = 0.85f,
            Strong = [$"Preachers: influence spreads {Rules.Percent(0.35f)} faster", "The Faithful rarely run", "Troopers, former police, keep restless counties quiet"],
            Weak = ["No long-range troops"],
        },
    ];

    public static Doctrine Of(string faction) => All.FirstOrDefault(d => d.Id == faction) ?? Plain;
}
