namespace CaravanWars.Sim;

/// <summary>
/// A plain computer opponent. Once a day each faction looks at its land and gives the same orders a
/// player could, paying the same prices. It is meant to be readable and beatable, not clever.
/// </summary>
public sealed partial class Campaign
{
    private void Think(Faction f)
    {
        var mine = _counties.Where(c => c.Owner == f).ToArray();
        if (mine.Length == 0) return;
        Talk(f);
        var life = LifeIn(f);
        var mood = mine.Average(c => c.Happiness);
        // Hard times for the people only when a real enemy is at the gates and the stores are empty.
        var (stock, half) = (StateOf(f).Stock, Rules.Storage(mine.Length) * 0.4f);
        var angry = mine.Count(c => c.Anger >= Rules.WarnAnger);
        SetLevy(f, life < 36 || mood < 40 || (angry * 12 > mine.Length && stock.Food > half) ? Levy.Low
            : angry == 0 && Math.Min(stock.Food, stock.Scrap) < half && life > 45 && mood > 50 && Factions.Any(o => !o.IsRebel && AtWar(f, o)) ? Levy.High : Levy.Normal);
        // Their own come first only while there are few others to anger.
        SetCreed(f, mine.Average(c => KinIn(c, f)) > 0.6f ? Creed.OwnFirst : Creed.Equal);
        if (StateOf(f).Stock.Covers(Rules.ReliefCost * 3) && IncomeOf(f).Food > 1 && mine.MinBy(c => c.Happiness) is { Happiness: < Rules.RestlessHappiness + 3 } worst) SendRelief(f, worst.Province);
        // Half of the taxes is better than a rising while the soldiers are busy elsewhere. Proud rulers wait too long.
        if (Factions.Any(o => !o.IsRebel && AtWar(f, o))) foreach (var c in mine) if (c.Anger > 85 && !IsKeptDown(c) && c.Relief < 0.3f && KinIn(c, f) < 0.5f) GrantSelfRule(f, c.Province);
        // Too few soldiers for so much land: save up for them before anything else, or the expensive ones never come.
        if (IsThin(f, mine))
        {
            Arm(f, mine);
            if (mine.Any(c => c.Has(BuildingKind.Barracks) && c.Recruiting is null))
            {
                foreach (var c in _counties) if (c.Owner is null) Annex(f, c.Province);
                Command(f);
                return;
            }
        }
        Expand(f, mine);
        Develop(f, mine);
        Arm(f, mine);
        Command(f);
    }

    private bool IsThin(Faction f, County[] mine) => PowerOf(f) < 350 + mine.Length * 60 && IncomeOf(f).Food > 2;

    private void Talk(Faction f)
    {
        // Not everyone on the same day.
        if (((int)Days + f.Index * 2) % 5 != 0) return;
        // After the opening peace, the lead it takes to start a war shrinks to nothing over as long again.
        var calm = 0.6f * Math.Clamp(2 - (float)Days / Rules.OpeningPeace, 0, 1);
        foreach (var o in Factions)
        {
            if (o == f || StateOf(o).IsOut) continue;
            var r = Between(f, o);
            var opinion = Opinion(f, o);
            var strength = PowerOf(f) / Math.Max(1f, PowerOf(o));
            if (r.Stance == Stance.War)
            {
                if (WantsItAll(f, o)) continue;
                // Those it hates it fights on against for longer, unless it is losing.
                var weary = 60 + Math.Max(0, -opinion - 30) * 3;
                if ((strength < 0.8f && Days - r.Since > 12) || Days - r.Since > weary) Propose(f, o, OfferKind.Peace);
                continue;
            }
            if (WantsItAll(f, o))
            {
                if (SharedBorder(f, o) > 0 && !Factions.Any(x => !x.IsRebel && AtWar(f, x)) && DeclareWar(f, o)) return;
                continue;
            }
            if (Days < Rules.OpeningPeace && !o.IsRebel)
            {
                // The opening peace: everyone rebuilds, talks and trades before anybody starts a war.
                if (!r.Trade && opinion >= Rules.TradeOpinion) Propose(f, o, OfferKind.Trade);
                continue;
            }
            if (!r.Trade && opinion >= Rules.TradeOpinion) Propose(f, o, OfferKind.Trade);
            else if (r.Stance == Stance.Peace && opinion >= Rules.AllianceOpinion) Propose(f, o, OfferKind.Alliance);
            // War with a disliked, weaker neighbour, one war at a time. Just after the opening peace it takes a clear lead.
            else if (!WantsPeace(f) && (opinion < -12 && strength > 1.15f + calm || opinion < -30 && strength > 0.9f + calm) && SharedBorder(f, o) > 0 && !Factions.Any(x => AtWar(f, x)) && DeclareWar(f, o)) return;
            // A free state is land that got away: the stronger ones want it back.
            else if (o.IsRebel && !f.IsRebel && r.Stance == Stance.Peace && strength > 1.4f && SharedBorder(f, o) > 0 && !Factions.Any(x => AtWar(f, x)) && DeclareWar(f, o)) return;
            // Buy a little goodwill from a dangerous neighbour.
            else if (opinion > -40 && strength < 0.7f && SharedBorder(f, o) > 0 && StateOf(f).Stock.Covers(Rules.GiftCost * 3)) SendGift(f, o);
        }
    }

    /// <summary>
    /// Whoever holds a good part of the map and is much stronger goes for the rest, friends included. The longer things
    /// stand still, the smaller the lead has to be: otherwise the last few would live in peace for ever.
    /// </summary>
    private bool WantsItAll(Faction f, Faction o) =>
        !WantsPeace(f) && CountProvinces(f) * 5 > _counties.Length * 2 && PowerOf(f) > PowerOf(o) * Math.Max(1.02f, 1.5f - (float)(Days - Between(f, o).Since) / 250f);

    /// <summary>Those who rose want to be left alone and start no wars, until they have grown into a power like any other.</summary>
    private bool WantsPeace(Faction f) => f.IsRebel && CountProvinces(f) < Rules.GreatPower;

    private void Expand(Faction f, County[] mine)
    {
        var edge = mine.SelectMany(c => c.Province.Neighbors).Distinct().Select(n => _counties[n]).Where(c => c.Owner is null).OrderBy(c => c.Province.Index).ToArray();
        foreach (var c in edge) Annex(f, c.Province);
        // Envoys go where they are closest to paying off, counting a site as worth a detour.
        var best = edge.Where(c => c.Owner is null && CannotSendEnvoy(f, c.Province) is null)
            .OrderByDescending(c => c.Influence[f.Index] + (Infrastructure.SitesIn(c.Province).Any() ? 12 : 0) - Factions.Where(o => o != f).Max(o => c.Influence[o.Index])).ThenBy(c => c.Province.Index).FirstOrDefault();
        if (best is not null && StateOf(f).Stock.Covers(EnvoyCostFor(f) + new Goods(15, 0, 10))) SendEnvoy(f, best.Province);
    }

    private void Develop(Faction f, County[] mine)
    {
        var income = IncomeOf(f);
        var wanted = income.Food < 4 ? BuildingKind.Farm : income.Fuel < 2 ? BuildingKind.Still : income.Scrap < income.Food ? BuildingKind.Scrapyard : BuildingKind.Farm;
        foreach (var c in mine)
        {
            if (c.Project is not null) continue;
            var p = c.Province;
            var scrap = StateOf(f).Stock.Scrap;
            if (scrap < 45) return;
            if (income.Food >= 2 && Infrastructure.SitesIn(p).FirstOrDefault(s => !c.IsRestored(s)) is { } site)
            {
                if (Restore(f, site) || Rules.Of(site.Kind).Cost.Scrap > scrap) { if (c.Project is not null) continue; }
            }
            if (c.BuildingList.Count < SlotsIn(p))
            {
                var border = p.Neighbors.Any(n => _counties[n].Owner is { } o && o != f);
                var kind = c.BuildingList.Count == 0 || income.Food < 2 ? wanted
                    : border && Factions.Any(o => AtWar(f, o)) ? BuildingKind.Fort
                    : p.Neighbors.Count(n => _counties[n].Owner is null) >= 2 ? BuildingKind.RadioTower
                    : mine.Count(x => x.Has(BuildingKind.Barracks)) * f.Doctrine.Barracks < mine.Length ? BuildingKind.Barracks : wanted;
                if (mine.Length >= 5 && income.Fuel > 3 && c.BuildingList.Count >= 1 && f.Doctrine.Roster.Any(k => Rules.Of(k).Flies) && !mine.Any(x => x.Has(BuildingKind.Airfield) || x.Project is { Kind: ProjectKind.Building, Building: BuildingKind.Airfield })) kind = BuildingKind.Airfield;
                if (!mine.Any(x => x.Has(BuildingKind.Barracks))) kind = BuildingKind.Barracks; // nobody to defend us otherwise
                // People without work in a county with something built already: give them a workshop, then a market.
                if (c.BuildingList.Count >= 1 && kind != BuildingKind.Fort && income.Food >= 2)
                    if (c.PeopleIn(Livelihood.Jobless) > 1200 && !c.Has(BuildingKind.Workshop)) kind = BuildingKind.Workshop;
                    else if (c.BuildingList.Count >= 2 && !c.Has(BuildingKind.TradingPost) && Infrastructure.InterstatesIn(p).Count > 0) kind = BuildingKind.TradingPost;
                if (c.Has(kind)) kind = kind == BuildingKind.Farm ? BuildingKind.Scrapyard : BuildingKind.Farm;
                if (Build(f, p, kind)) continue;
            }
            RepairRoad(f, p);
        }
    }

    private void Arm(Faction f, County[] mine)
    {
        var income = IncomeOf(f);
        var war = Factions.Any(o => AtWar(f, o));
        // Full stores are soldiers not hired: the richer side has to be able to end a stalemate.
        var most = Rules.Storage(mine.Length) * 0.85f;
        var full = StateOf(f).Stock is var s && s.Food > most && s.Scrap > most;
        var enough = !full && PowerOf(f) >= 500 + mine.Length * (war ? 220 : 120);
        foreach (var a in _armies) if (a.Faction == f) a.SignsUp = !enough;
        if (income.Food < (war ? 0f : 6f) && !(war && StateOf(f).Stock.Food > 120)) return;
        if (enough) return;
        UnitKind? Of(Role role) => f.Doctrine.Roster.Where(k => Rules.Of(k).Role == role).Cast<UnitKind?>().FirstOrDefault();
        // A quarter of its strength in the air is plenty: somebody has to take the land.
        var flying = _armies.Where(a => a.Faction == f).Sum(a => a.Men.Select((m, k) => Rules.Of((UnitKind)k).Flies ? m * Rules.Of((UnitKind)k).Power : 0).Sum());
        if (Of(Role.Air) is { } air && income.Fuel > Rules.Of(air).Upkeep.Fuel && flying < PowerOf(f) * 0.25f)
            foreach (var c in mine.Where(c => c.Has(BuildingKind.Airfield))) if (Recruit(f, c.Province, air)) break;
        foreach (var c in mine.Where(c => c.Has(BuildingKind.Barracks)))
        {
            // Where there is a heavier vehicle (tanks), a rich state builds that.
            var wheels = f.Doctrine.Roster.Where(k => Rules.Of(k).Role == Role.Vehicles).ToArray();
            UnitKind? vehicle = wheels.Length == 0 ? null : wheels.Length > 1 && income.Fuel > 3 && income.Scrap > 6 ? wheels[^1] : wheels[0];
            if (income.Fuel > 1.5f && vehicle is { } trucks && Recruit(f, c.Province, trucks)) continue;
            if (income.Scrap > 8 && Of(Role.Rifles) is { } rifles && Recruit(f, c.Province, rifles)) continue;
            if (Of(Role.Line) is { } line) Recruit(f, c.Province, line);
        }
    }

    private void Command(Faction f)
    {
        var home = StateOf(f).Capital!;
        // An enemy next door to the capital: one army stays home, and if none is there the nearest comes back.
        var threatened = home.Neighbors.Any(n => _counties[n].Owner is { } o && AtWar(f, o)) || _armies.Any(x => AtWar(f, x.Faction) && (x.Province == home || home.Neighbors.Contains(x.Province.Index)));
        var guard = threatened ? _armies.Where(x => x.Faction == f && x.Province == home && x.IsPresent && !x.IsMarching).MaxBy(x => x.Power) : null;
        var called = threatened && guard is null && !_armies.Any(x => x.Faction == f && x.Path.Count > 0 && x.Path[^1] == home);
        foreach (var a in _armies.Where(a => a.Faction == f && !a.IsTribal).OrderBy(a => MarchDaysRough(a.Province, home)).ThenBy(a => a.Id).ToArray())
        {
            if (a.IsMarching || a.IsFighting || !_armies.Contains(a)) continue;
            if (a == guard)
            {
                // A guard far stronger than anything near the capital sends half of itself out.
                var danger = _armies.Where(x => AtWar(f, x.Faction) && (x.Province == home || home.Neighbors.Contains(x.Province.Index))).Sum(x => x.Power * StrengthOf(x));
                var away = _counties.Where(c => c.Owner == f && c.Province != home && (EnemyPower(f, c) > 0 || c.Capturer is { } x && AtWar(x, f))).OrderBy(c => MarchDaysRough(home, c.Province)).FirstOrDefault();
                if (away is not null && a.Troops >= Rules.SplitFrom && a.Power * StrengthOf(a) > Math.Max(danger * 2, 1)) Detach(a, away.Province);
                continue;
            }
            // One already next door defends the capital by fighting there.
            if (called && (a.Province == home || home.Neighbors.Contains(a.Province.Index))) called = false;
            if (called && March(a, home))
            {
                called = false;
                continue;
            }
            var here = CountyOf(a.Province);
            if (here.Capturer == f || (here.Owner != f && here.Zones.Any(z => z.Owner == f))) continue; // finish the job

            var strength = a.Power * StrengthOf(a);
            // All of the county has to be taken, so the hardest part of it counts.
            float Needed(County c) => c.Zones.Where(z => z.Owner is { } o && AtWar(f, o)).Select(z => StrengthNeeded(f, c, z)).DefaultIfEmpty(EnemyPower(f, c)).Max();
            var taking = _armies.Where(x => x != a && x.Faction == f && !x.IsRetreating && x.Path.Count > 0).Select(x => x.Path[^1]).ToHashSet();
            var threats = _counties.Where(c => c.Owner == f && !taking.Contains(c.Province) && (c.Capturer is { } x && AtWar(x, f) || EnemyPower(f, c) > 0))
                .Where(c => Needed(c) < strength * 1.1f).OrderBy(c => MarchDaysRough(a.Province, c.Province)).ThenBy(c => c.Province.Index).Take(2).ToArray();
            // Raiders in two places and strength enough for both: half goes for the second.
            if (threats.Length == 2 && a.Troops >= Rules.SplitFrom && threats.All(c => Needed(c) * Rules.GoodOdds < strength / 2)) Detach(a, threats[1].Province);
            if (threats.Length > 0 && March(a, threats[0].Province)) continue;

            // Enemy land within reach that this army can expect to win, and that no other is on its way to.
            var taken = _armies.Where(x => x != a && x.Faction == f && !x.IsRetreating).Select(x => x.Path.Count > 0 ? x.Path[^1] : x.Province).ToHashSet();
            // A faction that has to mobilize first goes after nobody but rebels until it has.
            var goals = _counties.Where(c => c.Owner is { } o && AtWar(f, o) && (o.IsRebel || Days >= f.Doctrine.Mobilizes) && !taken.Contains(c.Province) && c.Province.Neighbors.Any(n => _counties[n].Owner == f || _counties[n].Province == a.Province))
                .Where(c => Needed(c) * Rules.GoodOdds < strength).OrderBy(c => MarchDaysRough(a.Province, c.Province)).ThenBy(c => c.Province.Index).Take(2).ToArray();
            // Strong enough for two fights at once: part of it goes for the next one.
            if (goals.Length == 2 && a.Troops >= Rules.SplitFrom && goals.All(c => Needed(c) * Rules.GoodOdds < strength / 2)) Detach(a, goals[1].Province);
            if (goals.Length > 0 && March(a, goals[0].Province)) continue;

            // In peace the spare armies keep the angriest county quiet, or gather at the capital.
            if (here.Owner == f && here.Anger > 20) continue;
            var angry = _counties.Where(c => c.Owner == f && c.Anger >= Rules.WarnAnger && !taken.Contains(c.Province)).OrderByDescending(c => c.Anger).ThenBy(c => c.Province.Index).FirstOrDefault();
            if (angry is not null && March(a, angry.Province)) continue;
            if (a.Province != home) March(a, home);
        }
    }

    /// <summary>Half of an army sets out on its own.</summary>
    private void Detach(Army army, Province to)
    {
        var half = new Army(_nextArmy++, army.Faction, NewName(army.Faction), army.Province) { Supply = army.Supply, Training = army.Training, SignsUp = army.SignsUp, CameFrom = army.CameFrom, ArrivedAt = army.ArrivedAt, RestUntil = army.RestUntil };
        for (var k = 0; k < army.Men.Length; k++) army.Men[k] -= half.Men[k] = army.Men[k] / 2;
        _armies.Add(half);
        if (!March(half, to)) Merge(half);
    }

    private float EnemyPower(Faction f, County c) => _armies.Where(a => a.Province == c.Province && AtWar(f, a.Faction)).Sum(a => a.Power * StrengthOf(a));

    /// <summary>How strong an army has to be for an even fight against whoever holds this zone, watch, ground, town and fort included.</summary>
    private float StrengthNeeded(Faction f, County c, Zone z) =>
        (EnemyPower(f, c) + (z.Owner is { } h && h != f && AtWar(h, f) ? z.Watch * Rules.Of(UnitKind.Militia).Power : 0)) * Rules.HomeCover(c.Province.Terrain) * Rules.TownDefence(z.Size) * (z.Owner is { } o && HasFort(c, o) ? Rules.FortDefence : 1);

    /// <summary>Would a computer faction throw its troops away by attacking here? The player decides that alone.</summary>
    private bool IsHopeless(County c, Zone z, Faction by, Faction against)
    {
        if (!ComputerPlays || IsHuman(by)) return false;
        var ours = _armies.Where(a => a.Province == c.Province && a.IsPresent && !AtWar(by, a.Faction) && AtWar(a.Faction, against)).Sum(a => a.Power * StrengthOf(a));
        return ours < StrengthNeeded(by, c, z) * Rules.HopelessOdds;
    }

    /// <summary>Leave a county without a fight.</summary>
    /// <returns>False if somebody has nowhere to go.</returns>
    private bool Withdraw(County c, Faction f)
    {
        var here = _armies.Where(a => a.Province == c.Province && a.Faction == f && a.IsPresent).ToArray();
        if (here.Any(a => WayBack(a) is null)) return false;
        foreach (var a in here) Retreat(a, WayBack(a));
        return true;
    }

    private static float MarchDaysRough(Province a, Province b) => System.Numerics.Vector2.Distance(a.Center, b.Center);
}
