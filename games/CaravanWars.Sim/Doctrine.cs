namespace CaravanWars.Sim;

/// <summary>
/// What makes a faction itself: the troops it can raise and the way it rules. Everything else is the same for all.
/// Numbers are multipliers unless they say points; 1 and 0 change nothing.
/// </summary>
public sealed record Doctrine(string Id)
{
    /// <summary>What it recruits: troops of the line, specialists, vehicles, aircraft.</summary>
    public UnitKind[] Roster { get; init; } = [UnitKind.Militia, UnitKind.Rangers, UnitKind.Trucks, UnitKind.Choppers];
    public (UnitKind Kind, int Men)[] Start { get; init; } = [(UnitKind.Militia, Rules.StartingMilitia)];
    /// <summary>Troops it starts with away from the capital, by county name: where a big faction keeps order.</summary>
    public (string County, UnitKind Kind, int Men)[] Garrisons { get; init; } = [];
    /// <summary>How much more of what its counties make it collects.</summary>
    public float Tax { get; init; } = 1;
    /// <summary>It starts with a fort and barracks wherever it keeps a garrison: bases, not just camps.</summary>
    public bool Bases { get; init; }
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
            Roster = [UnitKind.Regulars, UnitKind.Commandos, UnitKind.ArmoredCars, UnitKind.Gunships, UnitKind.Tanks], Start = [(UnitKind.Regulars, 120), (UnitKind.ArmoredCars, 12)],
            Garrisons =
            [
                ("Montgomery", UnitKind.Regulars, 40), ("Madison", UnitKind.Regulars, 40), ("Madison", UnitKind.ArmoredCars, 12),
                ("Maury", UnitKind.Regulars, 40), ("Putnam", UnitKind.Regulars, 40), ("Sumner", UnitKind.Regulars, 40),
                ("Sullivan", UnitKind.Regulars, 40), ("Washington", UnitKind.Regulars, 40), ("Hamblen", UnitKind.Regulars, 40),
            ],
            Volunteers = 0.8f, AtHome = 1.2f, Watch = 1.8f, Bases = true, Tax = 1.5f, Barracks = 4, Influence = 1.2f, EnvoyCost = 0.8f,
            Strong = ["The best troops in the state", "Real army gunships", $"People trust the uniform: influence spreads {Rules.Percent(0.2f)} faster", $"Disciplined: fights {Rules.Percent(0.2f)} better in its own counties", $"A state that still collects taxes: {Rules.Percent(0.5f)} more from each county", "Bases with forts and barracks across the state, and a strong watch"],
            Weak = ["Expensive, and slow to train", "Locals who sign up are only militia"],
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
