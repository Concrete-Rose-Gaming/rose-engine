namespace CaravanWars.Sim;

/// <summary>
/// Rebellions. Restless counties organize, which takes weeks and can be seen coming. Then they rise: a real faction with
/// a real army, at war with its old rulers. It ends up beaten, recognized by a peace, or part of a neighbour.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>The factions the game began with. Whoever comes after them rose against somebody.</summary>
    private readonly int _founders;
    private int _risings;

    private static readonly uint[] RebelColors = [0x8C5A2B, 0xE58FB0, 0x5E6B78, 0xA9D05A, 0x8E62C0, 0x4FA3C4];

    /// <summary>How many would take up arms here if it came to it.</summary>
    public int RebelsIn(County c) => (int)Math.Clamp(c.People * (0.012f + 0.0015f * Math.Max(0, Rules.RestlessHappiness - c.Happiness)), 30, 160);

    /// <summary>Soldiers of the government who stand here and keep people off the streets, counted as militia.</summary>
    private float Garrison(County c) => _armies.Where(a => a.Faction == c.Owner && a.IsPresent && a.Province == c.Province).Sum(a => Enum.GetValues<UnitKind>().Sum(k => a.Men[(int)k] * Rules.Of(k).Power * Rules.Of(k).Order)) / Rules.Of(UnitKind.Militia).Power;

    /// <summary>Are there enough soldiers here to keep people from rising?</summary>
    public bool IsKeptDown(County c) => Garrison(c) >= RebelsIn(c) * 0.8f;

    private void Unrest()
    {
        foreach (var c in _counties)
        {
            if (c.Owner is not { } o || IsCapital(c) || !IsRestless(c) || c.QuietUntil > Days || IsBattlefield(c))
            {
                c.Anger = Math.Max(0, c.Anger - Calming(c));
                continue;
            }
            var before = c.Anger;
            var soldiers = IsKeptDown(c);
            c.Anger = Math.Min(soldiers ? 99 : 100, c.Anger + (1 + (Rules.RestlessHappiness - c.Happiness) * 0.35f) * (soldiers ? 0.5f : 1));
            if (before < Rules.WarnAnger && c.Anger >= Rules.WarnAnger) Say($"{c.Province.Name} County is organizing against {o.Name}", o);
            if (c.Anger >= 100) Rise(c, o);
        }
        foreach (var f in Factions.Where(f => f.IsRebel && !StateOf(f).IsOut).ToArray()) KeepUp(f);
    }

    /// <summary>
    /// How fast anger fades once people are content. Under hated rulers it lingers, until they get used to them: one
    /// bad month tips them over.
    /// </summary>
    private static float Calming(County c) => c.Owner is { Doctrine.Resented: > 0 } && !c.SelfRule
        ? 0.3f + 2.7f * Math.Min(1, c.Ruled / Rules.CustomDays) : 3;

    /// <summary>How far out a county lies from a capital: 0 next door, 1 at the far edge of the state.</summary>
    internal static float Outskirts(Province capital, Province p) => Math.Clamp((System.Numerics.Vector2.Distance(capital.Center, p.Center) - 60f) / 260f, 0, 1);

    private void Rise(County c, Faction against)
    {
        BandsFrom(c, against);
        // Those next door who are nearly ready come along.
        var all = new List<County> { c };
        for (var i = 0; i < all.Count && all.Count < 5; i++)
            foreach (var n in all[i].Province.Neighbors)
                if (_counties[n] is var x && x.Owner == against && x.Anger >= Rules.JoinAnger && !IsCapital(x) && !IsKeptDown(x) && !IsBattlefield(x) && !all.Contains(x)) all.Add(x);

        // A rising that is already under way next door is the one to join.
        var rebels = all.SelectMany(x => x.Province.Neighbors).Select(n => _counties[n].Owner).FirstOrDefault(f => f is { IsRebel: true } && AtWar(f, against));
        if (rebels is not null) Announce($"{NamesOf(all)} {(all.Count == 1 ? "joins" : "join")} the rising of {rebels.Name}", rebels, against);
        else if (Found(c) is { } born)
        {
            rebels = born;
            GoToWar(rebels, against);
            foreach (var f in Factions) if (f != rebels && AtWar(f, against)) (_opinions[f.Index, rebels.Index], _opinions[rebels.Index, f.Index]) = (30, 30);
            (_opinions[against.Index, rebels.Index], _opinions[rebels.Index, against.Index]) = (-60, -60);
            var aim = StateOf(rebels).Aim = NeighbourToJoin(c, against);
            Announce($"{NamesOf(all)} {(all.Count == 1 ? "rises" : "rise")} against {against.Name}{(aim is null ? "" : $", to join {aim.Name}")}", aim is null ? [rebels, against] : [rebels, against, aim]);
        }
        foreach (var x in all)
        {
            x.Anger = 0;
            x.Risings++;
            if (rebels is null)
            {
                Take(x, null);
                Say($"{x.Province.Name} County throws out {against.Name}", against);
                continue;
            }
            var men = RebelsIn(x);
            Leave(x, men);
            var defended = Garrison(x) > 0;
            if (!defended) Take(x, rebels); // nobody there to stop them
            Raise(rebels, x.Province, UnitKind.Militia, men);
            AddInfluence(x, rebels, 60);
            x.Grudge = 0;
        }
    }

    private static string NamesOf(List<County> all) => all.Count == 1 ? $"{all[0].Province.Name} County" : string.Join(", ", all.SkipLast(1).Select(x => x.Province.Name)) + " and " + all[^1].Province.Name;

    /// <summary>A neighbour of their own kind, or one they have come to like, is worth joining.</summary>
    private Faction? NeighbourToJoin(County c, Faction against) => c.Province.Neighbors.Select(n => _counties[n].Owner).OfType<Faction>().Distinct()
        .Where(f => f != against && !f.IsRebel && c.Influence[f.Index] >= (KinIn(c, f) > 0.5f ? 8 : 30)).OrderByDescending(f => c.Influence[f.Index]).ThenBy(f => f.Index).FirstOrDefault();

    /// <summary>A new faction, in the place of a rising that is over if there is one. Null if there are too many already.</summary>
    private Faction? Found(County home)
    {
        var at = _founders;
        while (at < _factions.Count && !StateOf(_factions[at]).IsOut) at++;
        if (at >= _founders + Rules.MostRisings) return null;
        var name = home.Province.Name;
        var f = new Faction(at, $"free{++_risings}", $"Free {name}", name, RebelColors[at - _founders], [home.Province], "", $"Free {name} County") { IsRebel = true, Doctrine = Doctrine.Rebels };
        var state = new Treasury { Stock = Rules.RebelGoods, Capital = home.Province, Culture = MainCultureOf(home), Levy = Levy.Low };
        if (at == _factions.Count)
        {
            _factions.Add(f);
            _treasuries.Add(state);
            (_relations, _opinions) = (Wider(_relations), Wider(_opinions));
            foreach (var c in _counties) c.AddFaction();
        }
        else (_factions[at], _treasuries[at]) = (f, state);
        for (var i = 0; i < _factions.Count; i++)
        {
            if (i == at) continue;
            _relations[Math.Min(i, at), Math.Max(i, at)] = new Relation { Since = (float)Days };
            (_opinions[i, at], _opinions[at, i]) = (0, 0);
        }
        foreach (var c in _counties) (c.Influence[at], c.EnvoyDay[at]) = (0, float.MinValue);
        return f;

        static T[,] Wider<T>(T[,] old)
        {
            var size = old.GetLength(0);
            var wide = new T[size + 1, size + 1];
            for (var i = 0; i < size; i++) for (var j = 0; j < size; j++) wide[i, j] = old[i, j];
            return wide;
        }
    }

    /// <summary>Once a day for each faction that rose: is it still there, and is it time to join the neighbour it rose for?</summary>
    private void KeepUp(Faction f)
    {
        var land = _counties.Where(c => c.Owner == f).ToArray();
        if (land.Length == 0)
        {
            if (_battles.Any(b => b.SideOf(f) >= 0) || _counties.Any(c => c.Zones.Any(z => z.Owner == f))) return;
            var home = StateOf(f).Capital!;
            Dissolve(f);
            CalmDown(CountyOf(home));
            Announce($"The rising in {home.Name} is over", f);
            return;
        }
        var state = StateOf(f);
        if (OwnerOf(state.Capital!) != f) state.Capital = land[0].Province; // it rose in a place it could not hold
        if (state.Aim is not { } friend || ++state.Held < Rules.HeldDays) return;
        if (StateOf(friend).IsOut || AtWar(f, friend) || !land.Any(c => c.Province.Neighbors.Any(n => _counties[n].Owner == friend))) state.Aim = null;
        else if (!land.Any(IsBattlefield))
        {
            state.Aim = null; // it asks once
            Propose(f, friend, OfferKind.Join);
        }
    }

    /// <summary>Nobody has the strength for another one soon, and less so each time.</summary>
    private void CalmDown(County c) => c.QuietUntil = (float)Days + Rules.QuietDays * (1 << Math.Clamp(c.Risings - 1, 0, 4));

    /// <summary>Its people go home and it is no more.</summary>
    private void Dissolve(Faction f)
    {
        StateOf(f).Capital = null;
        foreach (var a in _armies.Where(a => a.Faction == f)) Settle(CountyOf(a.Province), a.Men.Sum(), 0);
        _armies.RemoveAll(a => a.Faction == f);
        _offers.RemoveAll(o => o.From == f);
        CallOffBattles();
    }

    /// <summary>A faction that rose becomes part of another, land, troops and all.</summary>
    private void Unite(Faction small, Faction big)
    {
        StateOf(small).Capital = null; // first, so that nobody mourns its capital
        foreach (var c in _counties.Where(c => c.Owner == small))
        {
            var loyal = c.Influence[small.Index];
            Take(c, big);
            c.Influence[small.Index] = 0;
            AddInfluence(c, big, loyal);
            c.Grudge = 0;
        }
        foreach (var a in _armies.Where(a => a.Faction == small && a.IsPresent).ToArray())
            foreach (var kind in Enum.GetValues<UnitKind>()) if (a.Men[(int)kind] >= 1) { Raise(big, a.Province, kind, a.Men[(int)kind]); a.Men[(int)kind] = 0; }
        Dissolve(small);
        foreach (var f in Factions) if (Between2(f, small)) { Feel(f, big, -25); Feel(big, f, -10); }
        Announce($"{small.Name} joins {big.Name}", small, big);

        bool Between2(Faction f, Faction s) => f != s && f != big && !StateOf(f).IsOut && Between(f, s).Stance == Stance.War;
    }

    // --- Self-rule: the other way to keep a county that does not want you.

    public string? CannotGrantSelfRule(Faction f, Province p)
    {
        var c = CountyOf(p);
        return c.Owner != f ? "Not your county" : IsCapital(c) ? "This is your capital" : c.SelfRule ? "They rule themselves" : IsBattlefield(c) ? "There is a battle here" : null;
    }

    /// <summary>The county runs its own affairs and pays half. What angers people about distant strangers no longer does.</summary>
    public bool GrantSelfRule(Faction f, Province p)
    {
        if (CannotGrantSelfRule(f, p) is not null) return false;
        var c = CountyOf(p);
        (c.SelfRule, c.Anger) = (true, c.Anger * 0.5f);
        return true;
    }

    /// <summary>Take it back. They will not forget it soon.</summary>
    public bool EndSelfRule(Faction f, Province p)
    {
        var c = CountyOf(p);
        if (c.Owner != f || !c.SelfRule) return false;
        (c.SelfRule, c.Grudge) = (false, Math.Max(c.Grudge, 0.7f));
        return true;
    }
}
