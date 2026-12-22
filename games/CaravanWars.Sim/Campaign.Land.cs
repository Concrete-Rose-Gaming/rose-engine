namespace CaravanWars.Sim;

/// <summary>The economy: income, building, repairs, recruiting and influence.</summary>
public sealed partial class Campaign
{
    public int SlotsIn(Province p) => Factions.Any(f => StateOf(f).Capital == p) ? Rules.CapitalSlots : Rules.BuildingSlots;

    /// <summary>
    /// How much of what a county could have is working: building places filled, sites restored, and its
    /// stretch of interstate repaired. Work in progress does not count until it is finished.
    /// </summary>
    public (int Working, int Possible) ConditionOf(Province p)
    {
        var c = CountyOf(p);
        var road = Infrastructure.InterstatesIn(p).Count > 0 ? 1 : 0;
        // A fallen capital can hold more buildings than an ordinary county has places for.
        var places = Math.Max(SlotsIn(p), c.BuildingList.Count);
        return (c.BuildingList.Count + c.RestoredSites.Count + (c.RoadRepaired ? road : 0), places + Infrastructure.SitesIn(p).Count() + road);
    }

    private bool HasResearch(Faction f) => _counties.Any(c => c.Owner == f && c.RestoredSites.Any(s => s.Kind == SiteKind.Research));

    /// <summary>What a county makes in a day for its government at the normal levy, with the people it has.</summary>
    private Goods OutputOf(County c)
    {
        var farmers = c.Staffing(Livelihood.Farmer);
        var workers = c.Staffing(Livelihood.Worker);
        var total = Rules.Yield(c.Province.Terrain) * farmers;
        if (IsCapital(c)) total += Rules.CapitalYield * workers;
        foreach (var b in c.Buildings) total += Rules.Of(b).Yield * (b == BuildingKind.Farm ? farmers : workers);
        foreach (var s in c.RestoredSites) total += Rules.Of(s.Kind).Yield * workers;
        return total * Effort(c);
    }

    private bool IsCapital(County c) => c.Owner is { } o && StateOf(o).Capital == c.Province;

    /// <summary>What the government gets from a county each day: its levy on what is made there, and road tolls.</summary>
    public Goods YieldOf(Province p)
    {
        var c = CountyOf(p);
        var levy = c.Owner is { } o ? Rules.ShareOf(StateOf(o).Levy) / Rules.ShareOf(Levy.Normal) * o.Doctrine.Tax : 1f;
        return OutputOf(c) * (levy * HeldShare(c) * (c.SelfRule ? Rules.SelfRuleShare : 1)) + (c.RoadRepaired ? Rules.RoadYield : default);
    }

    public Goods UpkeepOf(Army army)
    {
        var total = default(Goods);
        if (army.IsTribal) return default; // a band lives off the land
        foreach (var k in Enum.GetValues<UnitKind>()) total += Rules.Of(k).Upkeep * (army.Men[(int)k] / Rules.Of(k).Men);
        return total * (army.Upkeep / SupplyEdge(army));
    }

    /// <summary>What a faction gains or loses each day.</summary>
    public Goods IncomeOf(Faction f)
    {
        var total = default(Goods);
        if (StateOf(f).IsOut) return total;
        foreach (var c in _counties) if (c.Owner == f) total += YieldOf(c.Province);
        foreach (var o in Factions) if (o != f && !StateOf(o).IsOut && Between(f, o).Trade) total += Rules.TradeYield;
        foreach (var a in _armies) if (a.Faction == f) total -= UpkeepOf(a);
        return total;
    }

    private void Collect()
    {
        foreach (var f in Factions)
        {
            var t = StateOf(f);
            if (t.IsOut) continue;
            var next = t.Stock + IncomeOf(f);
            var short_ = next.Food < 0 || next.Fuel < 0;
            if (short_)
            {
                if (!t.Starving) Say($"{f.Name} is out of {(next.Food < 0 ? "food" : "fuel")}: troops are deserting", f);
                // Those furthest from home, who cost the most, go first.
                foreach (var a in _armies.Where(a => a.Faction == f))
                    for (var k = 0; k < a.Men.Length; k++)
                        if (next.Food < 0 || Rules.Of((UnitKind)k).Upkeep.Fuel > 0)
                        {
                            // Deserters blend in with the people around them.
                            var going = Math.Min(0.5f, Rules.ShortDesertion * a.Upkeep);
                            Settle(CountyOf(a.Province), a.Men[k] * going, 0);
                            a.Men[k] *= 1 - going;
                        }
            }
            t.Starving = short_;
            var most = Rules.Storage(CountProvinces(f));
            t.Stock = new Goods(Math.Clamp(next.Food, 0, most), Math.Clamp(next.Fuel, 0, most), Math.Clamp(next.Scrap, 0, most));
        }
        foreach (var gone in _armies.Where(a => a.Troops < 2).ToArray()) Fallen(gone);
        _armies.RemoveAll(a => a.Troops < 2);
    }

    /// <summary>Nobody builds while there is fighting around them.</summary>
    private bool IsBattlefield(County c) => _battles.Any(b => b.Province == c.Province);

    private string? CannotWork(Faction f, Province p, Goods cost)
    {
        var c = CountyOf(p);
        if (c.Owner != f) return "Not your county";
        if (HeldShare(c) == 0) return "Enemies hold all of it";
        if (IsBattlefield(c)) return "There is a battle here";
        if (c.Project is { } busy) return $"Busy: {busy.Name}";
        return StateOf(f).Stock.Covers(cost) ? null : "Cannot afford it";
    }

    public string? CannotBuild(Faction f, Province p, BuildingKind kind)
    {
        var c = CountyOf(p);
        if (c.Has(kind)) return "Already built";
        if (c.BuildingList.Count >= SlotsIn(p)) return "No room left";
        return CannotWork(f, p, Rules.Of(kind).Cost);
    }

    public bool Build(Faction f, Province p, BuildingKind kind)
    {
        var rule = Rules.Of(kind);
        return CannotBuild(f, p, kind) is null && Begin(f, p, rule.Cost, new Project { Kind = ProjectKind.Building, Building = kind, Name = rule.Name, TotalDays = WorkDays(f, rule.Days) });
    }

    public string? CannotRestore(Faction f, Site site) =>
        CountyOf(site.Province).IsRestored(site) ? "Already working" : CannotWork(f, site.Province, Rules.Of(site.Kind).Cost);

    public bool Restore(Faction f, Site site)
    {
        var rule = Rules.Of(site.Kind);
        return CannotRestore(f, site) is null && Begin(f, site.Province, rule.Cost, new Project { Kind = ProjectKind.Site, Site = site, Name = site.Name, TotalDays = WorkDays(f, rule.Days) });
    }

    public string? CannotRepairRoad(Faction f, Province p) =>
        Infrastructure.InterstatesIn(p).Count == 0 ? "No interstate here" : CountyOf(p).RoadRepaired ? "Already repaired" : CannotWork(f, p, Rules.RoadCost);

    public bool RepairRoad(Faction f, Province p) =>
        CannotRepairRoad(f, p) is null && Begin(f, p, Rules.RoadCost, new Project { Kind = ProjectKind.Road, Name = "Interstate", TotalDays = WorkDays(f, Rules.RoadDays) });

    private float WorkDays(Faction f, float days) => HasResearch(f) ? days * Rules.ResearchWork : days;

    private bool Begin(Faction f, Province p, Goods cost, Project project)
    {
        if (!Pay(f, cost)) return false;
        project.DaysLeft = project.TotalDays;
        CountyOf(p).Project = project;
        return true;
    }

    public string? CannotRecruit(Faction f, Province p, UnitKind kind) => CannotRecruit(f, p, kind, BatchOf(f));

    public string? CannotRecruit(Faction f, Province p, UnitKind kind, int squads)
    {
        var c = CountyOf(p);
        if (c.Owner != f) return "Not your county";
        if (HeldShare(c) == 0) return "Enemies hold all of it";
        if (!f.Doctrine.CanRaise(kind)) return "Not one of your units";
        if (!c.Has(Rules.Of(kind).Workshop)) return Rules.Of(kind).Workshop switch { BuildingKind.Airfield => "Needs an airfield", BuildingKind.DroneWorks => "Needs drone works", _ => "Needs a barracks" };
        if (c.Recruiting is { } busy) return $"Training {Rules.Of(busy).Name.ToLowerInvariant()}";
        if (ManpowerOf(f) < Rules.Of(kind).Men * Rules.Of(kind).Operators * squads) return "Not enough manpower";
        return StateOf(f).Stock.Covers(Rules.Of(kind).Cost * squads) ? null : "Cannot afford it";
    }

    public bool Recruit(Faction f, Province p, UnitKind kind) => Recruit(f, p, kind, BatchOf(f));

    /// <summary>Train a batch of squads of one kind here, paid at once; the men come out of the faction's manpower.</summary>
    public bool Recruit(Faction f, Province p, UnitKind kind, int squads)
    {
        if (CannotRecruit(f, p, kind, squads) is not null || !Pay(f, Rules.Of(kind).Cost * squads)) return false;
        var c = CountyOf(p);
        (c.Recruiting, c.RecruitDaysLeft, c.RecruitSquads) = (kind, BatchDays(kind, squads, f.Doctrine), squads);
        DrawMen(f, Rules.Of(kind).Men * Rules.Of(kind).Operators * squads);
        return true;
    }

    /// <summary>New troops join the army standing here, or form one.</summary>
    private void Raise(Faction f, Province p, UnitKind kind, float men, float? training = null)
    {
        var army = _armies.FirstOrDefault(a => a.Faction == f && a.Province == p && a.IsPresent && !a.IsMarching && !a.IsTribal);
        if (army is null)
        {
            _armies.Add(army = new Army(_nextArmy++, f, NewName(f), p) { SignsUp = f.Doctrine.SignUps });
        }
        army.Add(kind, men, training ?? f.Doctrine.RecruitTraining);
    }

    private string NewName(Faction f)
    {
        var count = _armies.Count(a => a.Faction == f) + 1;
        while (_armies.Any(a => a.Faction == f && a.Name == NameOf(count))) count++;
        return NameOf(count);

        string NameOf(int n) => n == 1 ? $"{f.City} Guard" : $"{Ordinal(n)} {f.City}";
    }

    private static string Ordinal(int n) => n + (n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private void Work(float days)
    {
        foreach (var c in _counties)
        {
            if (c.Owner is not { } f) continue;
            if (c.Recruiting is { } unit && (c.RecruitDaysLeft -= days) <= 0)
            {
                c.Recruiting = null;
                var men = Rules.Of(unit).Men * Math.Max(1, c.RecruitSquads);
                Raise(f, c.Province, unit, men);
                if (f == Player) Say($"{men} {Rules.Of(unit).Name.ToLowerInvariant()} ready in {c.Province.Name}", f);
            }
            if (c.Project is not { } job || IsBattlefield(c) || (job.DaysLeft -= days) > 0) continue;
            c.Project = null;
            if (job.Kind == ProjectKind.Building) c.BuildingList.Add(job.Building);
            else if (job.Kind == ProjectKind.Site) c.RestoredSites.Add(job.Site!);
            else c.RoadRepaired = true;
            if (f == Player || job.Kind == ProjectKind.Site) Say(job.Kind switch
            {
                ProjectKind.Building => $"{job.Name} finished in {c.Province.Name}",
                ProjectKind.Site => $"{f.Name} restores {job.Name}",
                _ => $"Interstate repaired in {c.Province.Name}",
            }, f);
        }
    }

    /// <summary>Influence seeps into a county from its neighbours: along roads, and further with a radio tower.</summary>
    public float InfluenceGain(Faction f, Province p)
    {
        var c = CountyOf(p);
        // People who are unhappy under you drift away from you.
        if (c.Owner == f) return IsRestless(c) ? (c.Happiness - Rules.RestlessHappiness) / 4f : 4f;
        var gain = 0f;
        foreach (var n in p.Neighbors)
        {
            var from = _counties[n];
            if (from.Owner != f) continue;
            // Good lives next door are the best argument.
            gain += (0.7f + (Infrastructure.RoadBetween(from.Province, p) ? 0.5f : 0f) + (from.Has(BuildingKind.RadioTower) ? 1.6f : 0f)) * (0.45f + from.Happiness / 100f);
        }
        if (gain == 0) return -0.5f;
        gain *= f.Doctrine.Influence * (0.75f + 0.5f * KinIn(c, f)); // they listen to their own kind first
        if (HasResearch(f)) gain *= Rules.ResearchInfluence;
        return c.Owner is null ? gain : gain * 0.4f;
    }

    private void SpreadInfluence()
    {
        foreach (var c in _counties)
            foreach (var f in Factions)
                AddInfluence(c, f, StateOf(f).IsOut ? -5f : InfluenceGain(f, c.Province));
    }

    /// <summary>A county's loyalty adds up to 100 at most: past that, one side's gain is the others' loss.</summary>
    private static void AddInfluence(County c, Faction f, float change)
    {
        c.Influence[f.Index] = Math.Clamp(c.Influence[f.Index] + change, 0, 100);
        var over = c.Influence.Sum() - 100f;
        if (over <= 0) return;
        var others = c.Influence.Sum() - c.Influence[f.Index];
        for (var i = 0; i < c.Influence.Length; i++)
            if (i != f.Index) c.Influence[i] *= 1f - Math.Min(1f, over / others);
    }

    public Goods EnvoyCostFor(Faction f) => Rules.EnvoyCost(CountProvinces(f)) * f.Doctrine.EnvoyCost;

    public string? CannotSendEnvoy(Faction f, Province p)
    {
        var c = CountyOf(p);
        if (c.Owner is not null) return "Already held";
        if (!p.Neighbors.Any(n => _counties[n].Owner == f)) return "Not next to your land";
        var wait = c.EnvoyDay[f.Index] + Rules.EnvoyWait - (float)Days;
        if (wait > 0) return $"Envoys return in {MathF.Ceiling(wait):0} days";
        return StateOf(f).Stock.Covers(EnvoyCostFor(f)) ? null : "Cannot afford it";
    }

    public bool SendEnvoy(Faction f, Province p)
    {
        if (CannotSendEnvoy(f, p) is not null || !Pay(f, EnvoyCostFor(f))) return false;
        CountyOf(p).EnvoyDay[f.Index] = (float)Days;
        AddInfluence(CountyOf(p), f, Rules.EnvoyInfluence);
        return true;
    }

    public string? CannotAnnex(Faction f, Province p)
    {
        var c = CountyOf(p);
        if (c.Owner is not null) return "Already held";
        if (!p.Neighbors.Any(n => _counties[n].Owner == f)) return "Not next to your land";
        var mine = c.Influence[f.Index];
        if (mine < Rules.AnnexInfluence) return $"Needs {Rules.AnnexInfluence:0} influence";
        var rival = Factions.Where(o => o != f).Select(o => c.Influence[o.Index]).DefaultIfEmpty(0).Max();
        if (mine < rival + Rules.AnnexLead) return "A rival has too much influence";
        return _armies.Any(a => a.Faction != f && a.IsPresent && a.Province == p) ? "Foreign troops stand here" : null;
    }

    /// <summary>The county joins of its own will. Nobody minds, unlike taking it by force.</summary>
    public bool Annex(Faction f, Province p)
    {
        if (CannotAnnex(f, p) is not null) return false;
        Take(CountyOf(p), f);
        Say($"{p.Name} County joins {f.Name}", f);
        return true;
    }
}
