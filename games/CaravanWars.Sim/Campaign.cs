using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>One side in the game, as it begins.</summary>
/// <param name="Color">0xRRGGBB.</param>
/// <param name="Start">Provinces held at the start; the first holds the capital.</param>
/// <param name="Situation">What it is like to begin there, for the first screen.</param>
/// <param name="FullName">What it calls itself on paper.</param>
public sealed record Faction(int Index, string Id, string Name, string City, uint Color, IReadOnlyList<Province> Start, string Situation = "", string FullName = "")
{
    /// <summary>It was not there at the start: it rose against somebody.</summary>
    public bool IsRebel { get; init; }
    /// <summary>Its troops and its ways.</summary>
    public Doctrine Doctrine { get; init; } = Doctrine.Plain;
    public Province Capital => Start[0];
}

/// <summary>A line in the campaign's log.</summary>
/// <param name="Major">News everyone hears, not only those it is about.</param>
public sealed record Message(float Day, string Text, IReadOnlyList<Faction> About, bool Major);

/// <summary>
/// The state of one game and the orders that change it. Time moves in fixed steps, with no randomness,
/// so the same orders always give the same game. Each order has a question beside it that says why it
/// is not possible (null when it is), which is what the interface shows.
/// </summary>
public sealed partial class Campaign
{
    private const int StepsPerDay = 96; // a quarter of an hour each

    private readonly County[] _counties;
    private readonly List<Faction> _factions;
    private readonly List<Treasury> _treasuries;
    private readonly List<Army> _armies = new();
    private readonly List<Message> _log = new();
    private int _nextArmy, _steps;
    private double _owed;

    public Campaign(ProvinceMap map, IReadOnlyList<Faction> factions, Infrastructure? infrastructure = null, IReadOnlyList<Culture>? cultures = null)
    {
        Map = map;
        Infrastructure = infrastructure ?? new Infrastructure(map, [], []);
        _factions = factions.ToList();
        _founders = factions.Count;
        Cultures = cultures ?? Culture.OnlyOne;
        _counties = map.Provinces.Select(p => new County(p, factions.Count)).ToArray();
        Edges = map.Provinces.SelectMany(p => p.Neighbors.Where(n => n > p.Index).Select(n => new TradeRoute(p, map.Provinces[n], Infrastructure.RoadBetween(p, map.Provinces[n])))).ToArray();
        foreach (var c in _counties) c.Zones = MakeZones(c.Province, factions.Any(f => f.Capital == c.Province));
        _treasuries = factions.Select(f => new Treasury { Stock = Rules.StartingGoods + Rules.StartingPerCounty * (f.Start.Count - 1), Capital = f.Capital }).ToList();
        _relations = new Relation[factions.Count, factions.Count];
        _opinions = new float[factions.Count, factions.Count];
        foreach (var a in factions)
            foreach (var b in factions)
                if (a.Index < b.Index) _relations[a.Index, b.Index] = new Relation();
        foreach (var f in factions)
        {
            // Two steps from the capital people know who rules them; further out a faction holds the land less surely.
            var near = f.Capital.Neighbors.SelectMany(n => map.Provinces[n].Neighbors.Append(n)).Append(f.Capital.Index).ToHashSet();
            foreach (var p in f.Start)
            {
                if (OwnerOf(p) is { } other) throw new InvalidDataException($"Both {other.Name} and {f.Name} start in {p.Name}");
                _counties[p.Index].Owner = f;
                _counties[p.Index].Influence[f.Index] = near.Contains(p.Index) ? 100 : Rules.FarInfluence;
                _counties[p.Index].Ruled = (int)Rules.CustomDays; // they have run it since the war
                if (f.Doctrine.Resented > 0 && p != f.Capital)
                {
                    // Hated rulers, hated most far from their capital: out there nobody is used to them and counties are
                    // close to rising; near the capital people have lived with them for years.
                    var far = Outskirts(f.Capital, p);
                    _counties[p.Index].Ruled = (int)(Rules.CustomDays * Math.Clamp(1 - 2 * far, 0, 1));
                    _counties[p.Index].Anger = f.Doctrine.Resented * (0.25f + 0.75f * far) + p.Index * 7919 % 9;
                }
                foreach (var z in _counties[p.Index].Zones) (z.Owner, z.Watch) = (f, Zone.WatchWanted(z.Size) * f.Doctrine.Watch);
            }
            _counties[f.Capital.Index].BuildingList.Add(BuildingKind.Barracks);
            _counties[f.Capital.Index].RoadRepaired = Infrastructure.InterstatesIn(f.Capital).Count > 0;
            foreach (var (kind, men) in f.Doctrine.Start) Raise(f, f.Capital, kind, men, f.Doctrine.StartTraining);
            foreach (var (county, kind, men) in f.Doctrine.Garrisons)
                if (map.Find(county) is { } at && OwnerOf(at) == f)
                {
                    Raise(f, at, kind, men, f.Doctrine.StartTraining);
                    if (f.Doctrine.Bases)
                        foreach (var kind2 in new[] { BuildingKind.Fort, BuildingKind.Barracks })
                            if (!_counties[at.Index].Has(kind2)) _counties[at.Index].BuildingList.Add(kind2);
                }
        }
        Settle();
        SettleCultures();
        FirstCommanders();
        // Factions that begin as neighbours start wary of each other, but with time to settle in.
        foreach (var a in factions)
            foreach (var b in factions)
                if (a.Index < b.Index && a.Capital.Neighbors.Contains(b.Capital.Index))
                {
                    Between(a, b).TruceUntil = 40;
                    Feel(a, b, -20);
                    Feel(b, a, -20);
                }
    }

    public ProvinceMap Map { get; }
    /// <summary>Those the game began with, then those that rose since. A rising that is over leaves its place to the next.</summary>
    public IReadOnlyList<Faction> Factions => _factions;
    /// <summary>Whoever counts in this game: the first ones, beaten or not, and the risings that are still going.</summary>
    public IEnumerable<Faction> FactionsNow => _factions.Where(f => !f.IsRebel || !StateOf(f).IsOut);
    public Infrastructure Infrastructure { get; }
    public IReadOnlyList<Army> Armies => _armies;
    /// <summary>Days since the start.</summary>
    public double Days => _steps / (double)StepsPerDay;

    /// <summary>The game begins at noon on the first of January, 2080.</summary>
    public static readonly DateTime Start = new(2080, 1, 1, 12, 0, 0, DateTimeKind.Unspecified);

    /// <summary>The date and hour now.</summary>
    public DateTime Date => Start.AddMinutes(Math.Round(Days * 24 * 60));
    /// <summary>The faction a person is playing, if any.</summary>
    public Faction? Player { get; set; }
    /// <summary>Let the computer run every faction but the player's.</summary>
    public bool ComputerPlays { get; set; }
    /// <summary>The computer plays the player's faction too: for watching how it would play, decisions and all.</summary>
    public bool Autopilot { get; set; }

    /// <summary>A faction a person plays: the player's, unless the computer has the controls (see <see cref="Autopilot"/>).</summary>
    public bool IsHuman(Faction f) => f == Player && !Autopilot;
    /// <summary>What has happened, oldest first. Only the latest hundred are kept.</summary>
    public IReadOnlyList<Message> Log => _log;

    public County CountyOf(Province p) => _counties[p.Index];
    public Treasury StateOf(Faction f) => _treasuries[f.Index];
    /// <summary>Null while nobody holds it.</summary>
    public Faction? OwnerOf(Province p) => _counties[p.Index].Owner;
    public int CountProvinces(Faction f) => _counties.Count(c => c.Owner == f);
    public float PowerOf(Faction f) => _armies.Where(a => a.Faction == f).Sum(a => a.Power);
    public int TroopsOf(Faction f) => _armies.Where(a => a.Faction == f).Sum(a => a.Troops);

    private void Say(string text, params Faction[] about) => Note(text, about, false);
    private void Announce(string text, params Faction[] about) => Note(text, about, true);

    private void Note(string text, Faction[] about, bool major)
    {
        _log.Add(new Message((float)Days, text, about, major));
        if (_log.Count > 100) _log.RemoveAt(0);
    }

    /// <summary>Hand a faction goods out of nowhere: for scenarios and tests.</summary>
    public void Grant(Faction f, Goods goods) => StateOf(f).Stock += goods;

    private bool Pay(Faction f, Goods cost)
    {
        if (!StateOf(f).Stock.Covers(cost)) return false;
        StateOf(f).Stock -= cost;
        return true;
    }

    /// <summary>May this faction's armies go into that province?</summary>
    public bool MayEnter(Faction f, Province p) =>
        OwnerOf(p) is not { } owner || owner == f || Between(f, owner).Stance != Stance.Peace;

    /// <summary>Days an army needs from the middle of one province to the middle of the next.</summary>
    /// <param name="drives">Vehicles alone, which go much faster, above all on a good road.</param>
    public float MarchDays(Province from, Province to, float speed = 1f, bool drives = false)
    {
        var road = !Infrastructure.RoadBetween(from, to) ? (drives ? Rules.DriveSpeed : Rules.MarchSpeed)
            : CountyOf(from).RoadRepaired && CountyOf(to).RoadRepaired ? (drives ? Rules.GoodDriveSpeed : Rules.RoadSpeed)
            : drives ? Rules.BrokenDriveSpeed : Rules.BrokenRoadSpeed;
        return Vector2.Distance(from.Center, to.Center) / (road * speed);
    }

    /// <summary>The same for an army: as fast as its slowest, on foot, driving, or flying over everything.</summary>
    private float LegDays(Army army, Province from, Province to) =>
        army.HasGroundTroops ? MarchDays(from, to, army.Speed, army.Drives) : Vector2.Distance(from.Center, to.Center) / (Rules.FlySpeed * army.Speed);

    /// <summary>The quickest way between two provinces, without the starting one. Empty if they are the same or there is no way.</summary>
    /// <param name="f">Keep out of land this faction may not enter. Null goes anywhere.</param>
    public List<Province> FindRoute(Province from, Province to, Faction? f = null)
    {
        var days = new float[Map.Provinces.Count];
        Array.Fill(days, float.MaxValue);
        days[from.Index] = 0;
        var cameFrom = new int[days.Length];
        Array.Fill(cameFrom, -1);
        var open = new PriorityQueue<int, (float, int)>(); // the index breaks ties, so every machine finds the same route
        open.Enqueue(from.Index, (0, from.Index));
        while (open.TryDequeue(out var i, out var priority))
        {
            if (i == to.Index) break;
            if (priority.Item1 > days[i]) continue;
            foreach (var n in Map.Provinces[i].Neighbors)
            {
                // An army caught inside closed land may still walk out of it.
                if (f is not null && !MayEnter(f, Map.Provinces[n]) && MayEnter(f, Map.Provinces[i])) continue;
                var d = days[i] + MarchDays(Map.Provinces[i], Map.Provinces[n]);
                if (d >= days[n]) continue;
                days[n] = d;
                cameFrom[n] = i;
                open.Enqueue(n, (d, n));
            }
        }
        var route = new List<Province>();
        for (var i = to.Index; i != from.Index && i >= 0; i = cameFrom[i])
        {
            if (cameFrom[i] < 0) return [];
            route.Add(Map.Provinces[i]);
        }
        route.Reverse();
        return route;
    }

    /// <summary>Why the army cannot go there, or null if it can.</summary>
    public string? CannotMarch(Army army, Province to) => CannotMarch(army, to, byComputer: false);

    private string? CannotMarch(Army army, Province to, bool byComputer)
    {
        if (army.IsTribal && !byComputer && IsHuman(army.Faction)) return "An allied band: its chief decides where it goes";
        if (army.IsRetreating) return "It is retreating";
        if (army.IsFighting) return "It is in battle: call a retreat instead";
        if (!MayEnter(army.Faction, to)) return $"{OwnerOf(to)!.Name} is at peace with you: declare war or ally first";
        var start = army.IsMarching && army.Progress > 0 ? army.Path[0] : army.Province;
        return start != to && FindRoute(start, to, army.Faction).Count == 0 ? "No open way there" : null;
    }

    /// <summary>Send an army somewhere. One already on the road first reaches the province it is heading into.</summary>
    /// <returns>False if it cannot go.</returns>
    public bool March(Army army, Province to) => March(army, to, byComputer: !IsHuman(army.Faction));

    /// <summary>The computer may move any army, a tribal band included; a person may not move a band.</summary>
    internal bool March(Army army, Province to, bool byComputer)
    {
        if (CannotMarch(army, to, byComputer) is not null) return false;
        var committed = army.IsMarching && army.Progress > 0 ? army.Path[0] : null;
        var route = FindRoute(committed ?? army.Province, to, army.Faction);
        army.Path.Clear();
        if (committed is not null) army.Path.Add(committed);
        army.Path.AddRange(route);
        return true;
    }

    /// <summary>Days until the army gets where it is going.</summary>
    public float DaysLeft(Army army)
    {
        var days = 0f;
        var from = army.Province;
        foreach (var next in army.Path)
        {
            days += LegDays(army, from, next) * (from == army.Province ? 1f - army.Progress : 1f);
            from = next;
        }
        return days;
    }

    /// <summary>Let time pass.</summary>
    public void Advance(double days)
    {
        _owed += days * StepsPerDay;
        while (_owed >= 1 - 1e-4)
        {
            if (Planning is not null || (Player is not null && _pending.Any(h => h.Faction == Player && !StateOf(Player).IsOut)))
            {
                _owed = 0; // the world waits while the player sets up
                return;
            }
            _owed -= 1;
            Step(1f / StepsPerDay);
        }
    }

    private void Step(float days)
    {
        _steps++;
        MoveArmies(days);
        Fight();
        Capture(days);
        Work(days);
        Walk(days);
        if (_steps % StepsPerDay != 0) return;
        Supply();
        RefillManpower();
        Reinforce(1);
        KeepZones();
        RunEconomy();
        CountStores();
        FeelDay();
        Collect();
        SignUp();
        SpreadInfluence();
        DriftOpinions();
        HappenDay();
        KeepCommanders();
        NewOfficers();
        if (ComputerPlays)
            foreach (var f in Factions)
                if ((f != Player || Autopilot) && !StateOf(f).IsOut)
                {
                    Think(f);
                    Appoint(f);
                }
        LeadBands();
    }

    /// <param name="plain">Every faction with the same troops and rules.</param>
    /// <param name="classic">Each faction starts in its capital alone, with the rest free and nobody at war: the
    /// small start the rules were first made for, kept for tests that need free land and a quiet first day.</param>
    /// <summary>A copy of a doctrine with every garrison taken out, for the classic start (everyone in their capital).</summary>
    private static Doctrine WithoutGarrisons(Doctrine d)
    {
        if (d.Garrisons.Count == 0) return d; // nothing to take out: keep the doctrine itself (Doctrine.Plain stays Plain)
        var copy = d.Copy<Doctrine>();
        copy.Garrisons.Clear();
        return copy;
    }

    public static Campaign StartTennessee(bool plain = false, bool classic = false)
    {
        var map = ProvinceMap.LoadTennessee();
        var works = Infrastructure.Parse(map, ProvinceMap.Resource("tennessee.lines"), ProvinceMap.Resource("tennessee.sites"));
        var factions = ParseFactions(map, ProvinceMap.Resource("tennessee.factions"))
            .Select(f => plain ? f : f with { Doctrine = Doctrine.Of(f.Id) })
            .Select(f => classic ? f with { Start = [f.Capital], Doctrine = WithoutGarrisons(f.Doctrine) } : f).ToArray();
        var campaign = new Campaign(map, factions, works, Culture.Parse(map, ProvinceMap.Resource("tennessee.cultures")));
        if (!classic)
        {
            campaign.OpenWith(ProvinceMap.Resource("tennessee.diplomacy"));
            campaign.SplitWith(ProvinceMap.Resource("tennessee.fronts"));
        }
        return campaign;
    }

    /// <summary>
    /// How the factions stand on the first day, from lines like "nashville | war | memphis, knoxville | -60": the
    /// stance between the first faction and each of the others, and what each thinks of the other.
    /// </summary>
    public void OpenWith(string text)
    {
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 4) throw new InvalidDataException($"Bad diplomacy line '{line}': write faction | war, peace or alliance | others | opinion");
            Faction Named(string id) => _factions.FirstOrDefault(x => x.Id == id) ?? throw new InvalidDataException($"No faction '{id}' in diplomacy line '{line}'");
            var stance = f[1] switch
            {
                "war" => Stance.War,
                "peace" => Stance.Peace,
                "alliance" => Stance.Alliance,
                _ => throw new InvalidDataException($"'{f[1]}' in '{line}' is not war, peace or alliance"),
            };
            if (!float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var opinion) || opinion is < -100 or > 100)
                throw new InvalidDataException($"Opinion '{f[3]}' in '{line}' should be a number from -100 to 100");
            var a = Named(f[0]);
            foreach (var id in f[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var b = Named(id);
                if (b == a) throw new InvalidDataException($"{a.Name} is listed against itself in '{line}'");
                var r = Between(a, b);
                (r.Stance, r.TruceUntil, r.Since) = (stance, 0, 0);
                (_opinions[a.Index, b.Index], _opinions[b.Index, a.Index]) = (opinion, opinion);
            }
        }
    }

    /// <summary>
    /// Cities that start divided, from lines like "murfreesboro | Davidson | Madison, Antioch": the faction holds those
    /// zones of a county someone else owns, each with a watch of its own.
    /// </summary>
    public void SplitWith(string text)
    {
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length != 3) throw new InvalidDataException($"Bad front line '{line}': write faction | county | zones");
            var faction = _factions.FirstOrDefault(x => x.Id == f[0]) ?? throw new InvalidDataException($"No faction '{f[0]}' in front line '{line}'");
            var c = CountyOf(Map.Find(f[1]) ?? throw new InvalidDataException($"No county '{f[1]}' in front line '{line}'"));
            if (c.Owner is not { } owner || owner == faction) throw new InvalidDataException($"{f[1]} has to belong to another faction for '{line}'");
            foreach (var name in f[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var z = c.Zones.FirstOrDefault(x => x.Name == name) ?? throw new InvalidDataException($"No zone '{name}' in {f[1]} for '{line}'");
                if (z.Index == 0) throw new InvalidDataException($"The middle of {f[1]} goes with the county, so '{name}' cannot be split off");
                (z.Owner, z.Watch) = (faction, GuestWatch(z, faction));
            }
            c.Influence[faction.Index] = Math.Max(c.Influence[faction.Index], 50);
        }
    }

    public static IReadOnlyList<Faction> ParseFactions(ProvinceMap map, string text)
    {
        var factions = new List<Faction>();
        var rest = -1;
        foreach (var line in ProvinceMap.Lines(text))
        {
            var f = line.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length is < 5 or > 7 || f.Any(x => x.Length == 0)) throw new InvalidDataException($"Bad faction line '{line}'");
            if (factions.Any(x => x.Id == f[0])) throw new InvalidDataException($"Faction '{f[0]}' is listed twice");
            if (f[3].Length != 6 || !uint.TryParse(f[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color))
                throw new InvalidDataException($"{f[1]} has a bad colour '{f[3]}'; write it as RRGGBB");
            var counties = f[4];
            if (counties.EndsWith('*'))
            {
                if (rest >= 0) throw new InvalidDataException($"Only one faction can take the rest of the map ('*'), but {factions[rest].Name} and {f[1]} both do");
                rest = factions.Count;
                counties = counties[..^1].TrimEnd().TrimEnd(',');
            }
            factions.Add(new Faction(factions.Count, f[0], f[1], f[2], color, map.FindAll(counties, f[1] + " starts in").ToArray(), f.Length > 5 ? f[5] : "", f.Length > 6 ? f[6] : f[1]));
        }
        if (rest >= 0)
        {
            var taken = factions.SelectMany(x => x.Start).ToHashSet();
            factions[rest] = factions[rest] with { Start = [.. factions[rest].Start, .. map.Provinces.Where(p => !taken.Contains(p))] };
        }
        return factions;
    }
}
