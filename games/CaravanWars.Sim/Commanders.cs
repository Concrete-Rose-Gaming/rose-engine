namespace CaravanWars.Sim;

/// <summary>How a commander goes about things.</summary>
public enum Personality { Cautious, Reckless, Methodical, Charismatic, Ruthless, Ambitious, Honorable, Cunning }

/// <summary>What a commander knows best.</summary>
public enum Speciality { Infantry, Armor, Drones, Air, Urban, Woods, Logistics, Recon }

/// <summary>
/// The officer at the head of a brigade, or the chief of a tribal one: drawn from a pool of names, ways and skills.
/// Each is loyal three ways: to the faction (which rises with victories and falls with hunger, defeats and neglect), to
/// themselves (ambition: how far they would go for their own sake) and to their soldiers (care: how much their lives
/// weigh with them).
/// </summary>
public sealed class Commander
{
    internal Commander(int id, string name, string rank, Personality personality, Speciality speciality, int attack, int defence, int logistics, float ambition, float care, float loyalty, bool chief)
    {
        (Id, Name, Rank, Personality, Speciality, Attack, Defence, Logistics, Ambition, Care, Loyalty, IsChief) = (id, name, rank, personality, speciality, attack, defence, logistics, ambition, care, loyalty, chief);
    }

    public int Id { get; }
    public string Name { get; }
    public string Rank { get; }
    public string Title => $"{Rank} {Name}";
    public Personality Personality { get; }
    public Speciality Speciality { get; }
    /// <summary>Skills, 1 to 5.</summary>
    public int Attack { get; }
    public int Defence { get; }
    public int Logistics { get; }
    /// <summary>Loyalty to themselves, 0 to 100.</summary>
    public float Ambition { get; }
    /// <summary>Loyalty to their soldiers, 0 to 100.</summary>
    public float Care { get; }
    /// <summary>Loyalty to the faction they serve, 0 to 100.</summary>
    public float Loyalty { get; internal set; }
    /// <summary>A tribal chief: an ally who leads their own people, not an officer.</summary>
    public bool IsChief { get; }
    public int Victories { get; internal set; }
    public int Defeats { get; internal set; }
    /// <summary>The brigade they lead, if any.</summary>
    public Army? Leads { get; internal set; }
    public bool IsDead { get; internal set; }

    public string Describe() =>
        $"{Personality}, a specialist in {SpecialityWords(Speciality)}. Attack {Attack}, defence {Defence}, logistics {Logistics}. " +
        $"Loyal to you {Loyalty:0}, to themselves {Ambition:0}, to their soldiers {Care:0}. {Victories} victories, {Defeats} defeats.";

    public static string SpecialityWords(Speciality s) => s switch
    {
        Speciality.Infantry => "infantry",
        Speciality.Armor => "armor",
        Speciality.Drones => "drones",
        Speciality.Air => "air power",
        Speciality.Urban => "street fighting",
        Speciality.Woods => "woods and hills",
        Speciality.Logistics => "supply",
        _ => "scouting",
    };

    public static string PersonalityWords(Personality p) => p switch
    {
        Personality.Cautious => "Spares men and gives ground: fewer losses, a little less punch",
        Personality.Reckless => "Hits hard and fast, and pays for it",
        Personality.Methodical => "Steady: always prepared, never brilliant",
        Personality.Charismatic => "The soldiers would follow them anywhere: better morale",
        Personality.Ruthless => "Gets results and leaves the conquered angry",
        Personality.Ambitious => "Wants more, and grows restless without victories",
        Personality.Honorable => "Keeps their word: loyalty barely moves",
        _ => "Finds the weak spot: better against the dug in",
    };
}

public sealed partial class Campaign
{
    private int _nextCommander;
    private readonly List<Commander> _commanders = new();
    private readonly Dictionary<Commander, Faction> _serves = new();

    public IReadOnlyList<Commander> CommandersOf(Faction f) => _commanders.Where(c => !c.IsDead && _serves.TryGetValue(c, out var s) && s == f).ToArray();

    /// <summary>Officers of this faction who lead nothing yet.</summary>
    public IEnumerable<Commander> FreeCommanders(Faction f) => CommandersOf(f).Where(c => c.Leads is null && !c.IsChief);

    // ---- The pool ----

    private static readonly string[] FirstNames =
    [
        "Avery", "Marcus", "Dolores", "Jamal", "Ruth", "Tomas", "Keisha", "Wade", "Lorna", "Darnell", "Ines", "Bo", "Cora", "Elijah", "Hattie",
        "Luis", "Mae", "Otis", "Priya", "Roscoe", "Sadie", "Tyrell", "Vera", "Wendell", "Yolanda", "Zeke", "Opal", "Hank", "Nia", "Cyrus",
        "Fern", "Gideon", "Imani", "Jesse", "Lottie", "Malik", "Nell", "Amos", "Bettye", "Clyde",
    ];

    private static readonly string[] LastNames =
    [
        "Hollis", "Bramlett", "Okafor", "Tate", "Whitaker", "Gaines", "Dupree", "McCrory", "Vance", "Pruitt", "Jernigan", "Beasley", "Castillo",
        "Fentress", "Odom", "Rucker", "Stamper", "Tolliver", "Yates", "Ashby", "Cothran", "Dowdy", "Embry", "Gentry", "Haskins", "Kimbro",
        "Lusk", "Maddox", "Nance", "Pickett", "Quarles", "Rector", "Scruggs", "Tidwell", "Upchurch", "Wofford",
    ];

    private static string RankOf(Faction f, bool chief) => chief ? "Chief" : f.Id switch
    {
        "nashville" => "Colonel",
        "murfreesboro" => "Comrade Commander",
        "knoxville" => "Captain",
        "chattanooga" => "Deacon-Captain",
        "memphis" => "Commander",
        _ => "Boss",
    };

    /// <summary>A new commander from the pool, the same for the same campaign every time.</summary>
    internal Commander Recruit(Faction f, bool chief = false, string? home = null)
    {
        var id = ++_nextCommander;
        uint Roll(int salt) => Mix((uint)id * 2654435761u ^ (uint)(salt + 1) * 40503u ^ (uint)f.Index * 97u);
        float Unit(int salt) => (Roll(salt) & 0xFFFFFF) / (float)0x1000000;
        int Skill(int salt) => 1 + (int)((Unit(salt) + Unit(salt + 50)) / 2 * 4.99f); // most are middling, few very good or very bad
        var name = $"{FirstNames[Roll(1) % FirstNames.Length]} {LastNames[Roll(2) % LastNames.Length]}";
        if (chief && home is not null) name += $" of {home}";
        var personality = (Personality)(Roll(3) % 8);
        var speciality = (Speciality)(Roll(4) % 8);
        var ambition = 15 + Unit(5) * 70 + (personality == Personality.Ambitious ? 20 : 0) - (personality == Personality.Honorable ? 20 : 0);
        var care = 15 + Unit(6) * 70 + (personality == Personality.Cautious ? 15 : 0) - (personality == Personality.Ruthless ? 25 : 0);
        var loyalty = chief ? 45 + Unit(7) * 20 : 55 + Unit(7) * 30;
        var c = new Commander(id, name, RankOf(f, chief), personality, speciality, Skill(8), Skill(9), Skill(10), Math.Clamp(ambition, 0, 100), Math.Clamp(care, 0, 100), loyalty, chief);
        _commanders.Add(c);
        _serves[c] = f;
        return c;
    }

    /// <summary>Every faction starts with a few officers; the computer puts them at the head of its armies.</summary>
    private void FirstCommanders()
    {
        foreach (var f in Factions.Where(f => !f.IsRebel))
            for (var i = 0; i < Rules.FirstCommanders; i++) Recruit(f);
    }

    // ---- Leading ----

    public string? CannotAssign(Commander c, Army a)
    {
        if (c.IsDead) return "They are dead";
        if (!_serves.TryGetValue(c, out var f) || f != a.Faction) return "Not one of your officers";
        if (c.IsChief) return "A chief leads only their own people";
        if (a.IsTribal) return "Allies have their own chiefs";
        if (a.IsWatch) return "A town watch";
        return null;
    }

    public bool Assign(Commander c, Army a)
    {
        if (CannotAssign(c, a) is not null) return false;
        if (c.Leads is { } old) old.Commander = null;
        if (a.Commander is { } before) before.Leads = null;
        (c.Leads, a.Commander) = (a, c);
        return true;
    }

    public void Relieve(Army a)
    {
        if (a.Commander is not { } c || c.IsChief) return;
        (c.Leads, a.Commander) = (null, null);
        // Taken off a command they wanted: the ambitious do not forget it.
        c.Loyalty = Math.Max(0, c.Loyalty - c.Ambition / 10);
    }

    /// <summary>
    /// How much better an army fights for its commander, in a particular battle if there is one: skills, what they know
    /// best when it is what this fight needs, and their ways.
    /// </summary>
    public float CommandOf(Army a, Battle? b = null, bool attacking = false)
    {
        if (a.Commander is not { } c) return 1;
        var edge = 1 + Rules.SkillEdge * ((attacking ? c.Attack : c.Defence) - 2.5f);
        if (b is null) edge = 1 + Rules.SkillEdge * ((c.Attack + c.Defence) / 2f - 2.5f);
        var power = a.Power;
        float Share(Func<UnitRule, bool> which) => power <= 0 ? 0 : Enum.GetValues<UnitKind>().Where(k => which(Rules.Of(k))).Sum(k => a.Men[(int)k] * Rules.Of(k).Power) / power;
        var fits = c.Speciality switch
        {
            Speciality.Infantry => Share(r => !r.IsVehicle) > 0.5f,
            Speciality.Armor => Share(r => r.IsVehicle && !r.Flies) > 0.4f,
            Speciality.Drones => Share(r => r.IsDrone) > 0.2f,
            Speciality.Air => Share(r => r.Flies && !r.IsDrone) > 0.2f,
            Speciality.Urban => b is not null && b.Zone.Size is TownSize.City or TownSize.Town,
            Speciality.Woods => Rules.IsHigh(a.Province.Terrain),
            Speciality.Recon => true,
            _ => false,
        };
        if (fits) edge *= c.Speciality == Speciality.Recon ? 1.06f : Rules.SpecialityEdge;
        edge *= c.Personality switch
        {
            Personality.Reckless => attacking ? 1.12f : 0.95f,
            Personality.Cautious => 0.96f,
            Personality.Cunning => attacking ? 1.06f : 1f,
            Personality.Charismatic => 1.04f,
            _ => 1f,
        };
        return edge;
    }

    /// <summary>The morale a brigade's squads start a battle with, and steady to: its commander's charisma and care.</summary>
    public float HeartOf(Army a) => a.Commander is not { } c ? 1 : 1 + (c.Personality == Personality.Charismatic ? 0.1f : 0) + (c.Care - 50) / 500f;

    /// <summary>What a commander saves on upkeep and adds to the speed of reinforcement.</summary>
    internal float SupplyEdge(Army a) => a.Commander is not { } c ? 1 : 1 + 0.06f * (c.Logistics - 2.5f) + (c.Speciality == Speciality.Logistics ? 0.15f : 0);

    // ---- Loyalty ----

    /// <summary>
    /// Once a day loyalty moves: towards what the commander's ways make of them, down with hunger and empty stores, down
    /// for the ambitious who sit idle; and when it runs out, they act.
    /// </summary>
    internal void KeepCommanders()
    {
        foreach (var c in _commanders.ToArray())
        {
            if (c.IsDead || !_serves.TryGetValue(c, out var f) || StateOf(f).IsOut) continue;
            var t = StateOf(f);
            var drift = c.Personality == Personality.Honorable ? 0.25f : 1f;
            var change = 0f;
            if (t.Starving) change -= 0.6f;
            else if (t.Stores < 0.8f) change -= 0.25f;
            if (c.IsChief) change -= Rules.ChiefDrift; // allies drift away unless they are given reason to stay
            else if (c.Leads is null && c.Ambition > 50) change -= 0.15f;
            else if (c.Leads is not null && c.Loyalty < 60) change += 0.05f;
            c.Loyalty = Math.Clamp(c.Loyalty + change * drift, 0, 100);
            if (c.Loyalty <= Rules.BreakingLoyalty) Break(c, f);
        }
    }

    /// <summary>A battle is over: commanders who won gain heart, those who lost lose it, and those who care see their dead.</summary>
    private void Remember(Battle b, int winner)
    {
        for (var side = 0; side < 2; side++)
            foreach (var a in b.SideArmies[side])
            {
                if (a.Commander is not { } c) continue;
                if (side == winner)
                {
                    c.Victories++;
                    c.Loyalty = Math.Min(100, c.Loyalty + (c.Personality == Personality.Ambitious ? 8 : 5));
                }
                else
                {
                    c.Defeats++;
                    c.Loyalty = Math.Max(0, c.Loyalty - 4);
                }
                // Those who care for their soldiers blame whoever sent them to die.
                var lost = b.Known.TryGetValue(a, out var had) ? 1 - a.Men.Sum() / Math.Max(1, had.Sum()) : 0;
                if (lost > 0.3f) c.Loyalty = Math.Max(0, c.Loyalty - lost * c.Care / 5);
            }
    }

    /// <summary>A brigade destroyed: its commander dies with it more often than not.</summary>
    private void Fallen(Army a)
    {
        if (a.Commander is not { } c) return;
        a.Commander = null;
        c.Leads = null;
        if (c.IsChief || (Mix((uint)c.Id * 7919u ^ (uint)_steps) & 1) == 0)
        {
            c.IsDead = true;
            Say($"{c.Title} has fallen with {a.Name}", a.Faction);
        }
    }

    /// <summary>
    /// When loyalty runs out. A chief simply takes their people home. An officer who cares about nothing but themselves
    /// takes the brigade with them and sets up for themselves; anyone else resigns.
    /// </summary>
    private void Break(Commander c, Faction f)
    {
        var army = c.Leads;
        if (c.IsChief)
        {
            c.IsDead = true; // gone from the story
            if (army is not null)
            {
                Say($"{c.Title} takes {army.Name} home: they owe {f.Name} nothing more", f);
                Disband(army);
            }
            return;
        }
        if (StateOf(f).Breaking is not null) return; // one at a time
        StateOf(f).Breaking = c;
        // The faction is told, and can still do something about it: the computer answers at once.
        if (EventList.FirstOrDefault(e => e.Id == "commander-breaks") is { } card && Fire(f, card)) return;
        StateOf(f).Breaking = null;
        Leave(c, f);
    }

    /// <summary>The commander goes: with the brigade if they are ambitious enough, alone otherwise.</summary>
    internal void Leave(Commander c, Faction f)
    {
        var army = c.Leads;
        c.IsDead = true;
        if (army is not null) (army.Commander, c.Leads) = (null, null);
        if (army is not null && c.Ambition >= Rules.WarlordAmbition && !army.IsFighting)
        {
            Say($"{c.Title} breaks with {f.Name} and takes {army.Name} with them", f);
            Disband(army);
        }
        else Say($"{c.Title} resigns from {f.Name}", f);
    }

    /// <summary>An army goes home: its people settle where it stands.</summary>
    private void Disband(Army a)
    {
        Settle(CountyOf(a.Province), a.Men.Sum(), 0);
        Array.Clear(a.Men);
        _armies.Remove(a);
    }

    /// <summary>Now and then a new officer offers their services.</summary>
    private void NewOfficers()
    {
        if ((int)Days % Rules.OfficerEvery != 0) return;
        foreach (var f in Factions.Where(f => !f.IsRebel && !StateOf(f).IsOut))
            if (FreeCommanders(f).Count() < 3)
            {
                var c = Recruit(f);
                if (f == Player) Say($"{c.Title} offers their services: {c.Personality.ToString().ToLowerInvariant()}, a specialist in {Commander.SpecialityWords(c.Speciality)}", f);
            }
    }

    /// <summary>The computer puts its best free officers at the head of its biggest armies.</summary>
    private void Appoint(Faction f)
    {
        foreach (var a in _armies.Where(a => a.Faction == f && a.Commander is null && !a.IsTribal && !a.IsWatch).OrderByDescending(a => a.Power).ToArray())
        {
            if (FreeCommanders(f).OrderByDescending(c => c.Attack + c.Defence + c.Logistics).FirstOrDefault() is not { } c) break;
            Assign(c, a);
        }
    }

    // ---- Tribal brigades ----

    /// <summary>
    /// A tribal brigade: a band under its own chief who fights beside a faction as an ally, not under its orders. It
    /// lives off the land, takes no recruits, and stays only while its chief is content.
    /// </summary>
    internal Army Tribe(Faction f, County at, float men, string? why = null)
    {
        var chief = Recruit(f, chief: true, home: at.Province.Name);
        var army = new Army(_nextArmy++, f, $"{at.Province.Name} Band", at.Province) { IsTribal = true, SignsUp = false, Commander = chief, Training = 0.3f };
        army.Men[(int)f.Doctrine.Volunteer] = men;
        chief.Leads = army;
        _armies.Add(army);
        Say(why ?? $"{chief.Title} brings {men:0} fighters to stand with {f.Name}", f);
        return army;
    }

    /// <summary>Gifts keep a chief content.</summary>
    public string? CannotHonor(Army a) => a.Commander is not { IsChief: true } ? "Not an allied band" : StateOf(a.Faction).Stock.Covers(Rules.ChiefGift) ? null : "Cannot afford it";

    public bool Honor(Army a)
    {
        if (CannotHonor(a) is not null || !Pay(a.Faction, Rules.ChiefGift)) return false;
        a.Commander!.Loyalty = Math.Min(100, a.Commander.Loyalty + Rules.ChiefGiftLoyalty);
        return true;
    }

    /// <summary>
    /// A rising: some of those who rose would rather fight beside the neighbour they trust most than set up on their
    /// own. They come as a band under a local chief.
    /// </summary>
    internal void BandsFrom(County c, Faction against)
    {
        var friend = c.Province.Neighbors.Select(n => _counties[n].Owner).OfType<Faction>().Distinct()
            .Where(f => f != against && !f.IsRebel && AtWar(f, against) && c.Influence[f.Index] >= Rules.BandInfluence)
            .OrderByDescending(f => c.Influence[f.Index]).ThenBy(f => f.Index).FirstOrDefault();
        if (friend is null) return;
        var men = Math.Max(20, RebelsIn(c) * 0.4f);
        Leave(c, men);
        Tribe(friend, c, men, $"Some of those who rose in {c.Province.Name} County come to fight beside {friend.Name} as a band");
    }

    /// <summary>The computer leads every tribal band, the player's too: they go after the nearest enemy, and stay near home.</summary>
    internal void LeadBands()
    {
        foreach (var a in _armies.Where(a => a.IsTribal && !a.IsMarching && !a.IsFighting && a.IsPresent).ToArray())
        {
            var f = a.Faction;
            var strength = a.Power * StrengthOf(a);
            var target = a.Province.Neighbors.Select(n => _counties[n]).Where(c => c.Owner is { } o && AtWar(f, o))
                .Where(c => EnemyPower(f, c) * Rules.GoodOdds < strength).OrderBy(c => EnemyPower(f, c)).ThenBy(c => c.Province.Index).FirstOrDefault();
            if (target is not null) March(a, target.Province, byComputer: true);
        }
    }
}
