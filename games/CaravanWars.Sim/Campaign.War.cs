namespace CaravanWars.Sim;

/// <summary>Armies: marching, battles and taking land.</summary>
public sealed partial class Campaign
{
    private IEnumerable<Army> EnemiesAt(Province p, Faction f) => _armies.Where(a => a.Province == p && a.IsPresent && AtWar(f, a.Faction));

    private void MoveArmies(float days)
    {
        foreach (var army in _armies.ToArray())
        {
            if (!army.IsMarching) continue;
            if (army.Progress == 0 && !army.IsRetreating && !MayEnter(army.Faction, army.Path[0]) && MayEnter(army.Faction, army.Province))
            {
                // The border closed ahead of it: peace was signed, or someone else took the land.
                army.Path.Clear();
                continue;
            }
            army.Progress += days / LegDays(army, army.Province, army.Path[0]);
            if (army.Progress < 1) continue;
            army.CameFrom = army.Province;
            army.ArrivedAt = _steps;
            army.Province = army.Path[0];
            army.Path.RemoveAt(0);
            army.Progress = 0;
            if (army.Path.Count == 0) army.IsRetreating = false;
            // Nobody walks past an enemy army, or a town that defends itself.
            if (!army.IsRetreating && (EnemiesAt(army.Province, army.Faction).Any() || WatchAgainst(CountyOf(army.Province), army.Faction) is not null && !StandsOff(army))) army.Path.Clear();
            if (!army.IsMarching) Merge(army);
        }
    }

    /// <summary>Join the friendly army already standing here.</summary>
    private void Merge(Army army)
    {
        if (army.IsTribal) return; // a band keeps to itself
        var other = _armies.FirstOrDefault(a => a != army && a.Faction == army.Faction && a.Province == army.Province && a.IsPresent && !a.IsMarching && !a.IsTribal);
        if (other is null) return;
        // A battle goes on around the army that is in it.
        var (into, from) = !other.IsFighting && army.Id < other.Id ? (army, other) : (other, army);
        var (had, joining) = (into.Men.Sum(), from.Men.Sum());
        if (had + joining > 0) into.Training = (into.Training * had + from.Training * joining) / (had + joining);
        for (var k = 0; k < into.Men.Length; k++) into.Men[k] += from.Men[k];
        into.SignsUp |= from.SignsUp;
        // Two commanders: the one already in charge keeps it, the other is free for another command.
        if (from.Commander is { } spare)
        {
            if (into.Commander is null) (into.Commander, spare.Leads) = (spare, into);
            else spare.Leads = null;
            from.Commander = null;
        }
        _armies.Remove(from);
    }

    /// <summary>Does a fort here work for this faction? Only for the owner and its allies.</summary>
    private bool HasFort(County c, Faction f) => c.Has(BuildingKind.Fort) && c.Owner is { } o && (o == f || Between(o, f).Stance == Stance.Alliance);

    private void Destroy(Army army)
    {
        Fallen(army);
        _armies.Remove(army);
        Say($"{army.Name} is destroyed in {army.Province.Name}", army.Faction);
    }

    /// <summary>The county a beaten army would fall back to, or null if it is surrounded.</summary>
    private Province? WayOut(Army army) => army.Province.Neighbors.Select(n => Map.Provinces[n])
        .Where(p => MayEnter(army.Faction, p) && !EnemiesAt(p, army.Faction).Any() && !(OwnerOf(p) is { } o && AtWar(o, army.Faction)))
        .OrderBy(p => OwnerOf(p) == army.Faction ? 0 : 1).ThenBy(p => MarchDays(army.Province, p)).FirstOrDefault();

    /// <summary>The way out, or back where it came from: an army that has not been beaten can risk enemy land.</summary>
    private Province? WayBack(Army army) =>
        WayOut(army) ?? (army.CameFrom is { } p && p.Neighbors.Contains(army.Province.Index) && MayEnter(army.Faction, p) && !EnemiesAt(p, army.Faction).Any() ? p : null);

    private void Retreat(Army army) => Retreat(army, WayOut(army));

    private void Retreat(Army army, Province? to)
    {
        if (to is null)
        {
            Destroy(army);
            return;
        }
        army.Path.Clear();
        army.Path.Add(to);
        (army.IsRetreating, army.IsFighting) = (true, false);
        Say($"{army.Name} retreats from {army.Province.Name}", army.Faction);
    }

    /// <summary>Days for one faction to take a county with nobody in the way. People who like you do not resist for long.</summary>
    public float CaptureDays(Faction f, Province p)
    {
        var c = CountyOf(p);
        var days = c.Owner is null ? Rules.CaptureUnclaimedDays : Rules.CaptureEnemyDays;
        if (c.Has(BuildingKind.Fort)) days *= 2;
        // People loyal to whoever holds it now hold out longer.
        if (c.Owner is { } holder && holder != f) days *= 1f + Rules.LoyalHoldOut * c.Influence[holder.Index] / 100f;
        return days * (1f - 0.6f * c.Influence[f.Index] / 100f);
    }

    private void Capture(float days)
    {
        foreach (var c in _counties)
        {
            var here = _armies.Where(a => a.Province == c.Province && a.IsPresent && !a.IsMarching && a.HasGroundTroops).ToArray();
            var taker = here.FirstOrDefault(a => a.Faction != c.Owner && (c.Owner is null || AtWar(a.Faction, c.Owner)) && NextZone(c, a.Faction) is not null)?.Faction;
            if (taker is null)
            {
                if (c.CaptureProgress > 0 && (c.CaptureProgress -= days / 3f) <= 0) (c.Capturer, c.CaptureProgress) = (null, 0);
                continue;
            }
            if (IsBattlefield(c) || EnemiesAt(c.Province, taker).Any() || WatchAgainst(c, taker) is not null) continue; // the battle comes first
            if (c.Capturer != taker) (c.Capturer, c.CaptureProgress) = (taker, 0);
            // A big county takes longer, but not as much longer as it has zones.
            c.CaptureProgress += days / DaysToTake(taker, c.Province) * c.Zones.Count;
            if (c.CaptureProgress < 1) continue;
            c.CaptureProgress = 0;
            TakeZone(c, NextZone(c, taker)!, taker);
        }
    }

    /// <summary>Change who holds a province: for scenarios and tests. Play goes through annexing and capturing.</summary>
    public void SetOwner(Province p, Faction? owner) => Take(CountyOf(p), owner);

    /// <summary>
    /// Land handed over in a peace deal: these counties go whole, forts and all, along with any part of the other
    /// side's cities this faction still holds. Its armies there march home under the truce.
    /// </summary>
    internal void Cede(Faction from, Faction to, IEnumerable<Province> land)
    {
        foreach (var c in _counties.Where(c => c.Owner == to))
            foreach (var z in c.Zones.Where(z => z.Owner == from))
                (z.Owner, z.Watch, z.DaysAlone) = (to, 0, 0);
        var given = land.Select(CountyOf).Where(c => c.Owner == from && StateOf(from).Capital != c.Province).ToArray();
        foreach (var c in given)
        {
            var fort = c.Has(BuildingKind.Fort);
            Take(c, to);
            if (fort && !c.Has(BuildingKind.Fort)) c.BuildingList.Add(BuildingKind.Fort);
            c.Influence[to.Index] = Math.Max(c.Influence[to.Index], 60);
        }
        foreach (var a in _armies.Where(a => a.Faction == from && given.Any(c => c.Province == a.Province)).ToArray())
        {
            var home = _counties.Where(c => c.Owner == from).OrderBy(c => System.Numerics.Vector2.Distance(c.Province.Center, a.Province.Center)).FirstOrDefault();
            if (home is null) continue;
            (a.Province, a.CameFrom, a.IsRetreating, a.IsFighting) = (home.Province, null, false, false);
            a.Path.Clear();
            Say($"{a.Name} marches home to {home.Province.Name} under the truce", from);
        }
        if (given.Length > 0) Announce($"{from.Name} hands {string.Join(", ", given.Select(c => c.Province.Name))} to {to.Name}", from, to);
    }

    private void Take(County c, Faction? to)
    {
        var from = c.Owner;
        if (c.Recruiting is { } unit) Settle(c, Rules.Of(unit).Men, 0); // they go home untrained
        (c.Owner, c.Capturer, c.CaptureProgress, c.Project, c.Recruiting) = (to, null, 0, null, null);
        (c.Pressing, c.SelfRule, c.Anger) = (null, false, 0);
        if (from != to) c.Ruled = 0;
        if (from is { IsRebel: true } && to is not null) CalmDown(c);
        foreach (var z in c.Zones)
        {
            Settle(c, z.Watch, 0); // the watch melts into the town
            (z.Owner, z.Watch) = (to, 0);
        }
        CallOffBattles();
        if (to is not null) AddInfluence(c, to, Math.Max(0, 40 - c.Influence[to.Index]));
        if (from is null || from == to) return;
        c.BuildingList.Remove(BuildingKind.Fort); // it did not hold
        if (StateOf(from).Capital != c.Province) return;

        // A fallen capital moves to the county with the most built, if there is one left.
        var next = _counties.Where(x => x.Owner == from).OrderByDescending(x => x.BuildingList.Count).ThenBy(x => x.Province.Index).FirstOrDefault();
        StateOf(from).Capital = next?.Province;
        if (next is not null)
        {
            if (!from.IsRebel) Announce($"{from.Name} moves its capital to {next.Province.Name}", from);
            return;
        }
        Dissolve(from); // the war is over for them
        Announce(from.IsRebel ? $"The rising of {from.Name} is over" : $"{from.Name} has fallen", from);
    }
}
