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
            army.IsFighting = false;
            army.Progress += days / MarchDays(army.Province, army.Path[0], army.Speed);
            if (army.Progress < 1) continue;
            army.CameFrom = army.Province;
            army.ArrivedAt = _steps;
            army.Province = army.Path[0];
            army.Path.RemoveAt(0);
            army.Progress = 0;
            if (army.Path.Count == 0) army.IsRetreating = false;
            // Nobody walks past an enemy army.
            if (!army.IsRetreating && EnemiesAt(army.Province, army.Faction).Any()) army.Path.Clear();
            if (!army.IsMarching) Merge(army);
        }
    }

    /// <summary>Join the friendly army already standing here.</summary>
    private void Merge(Army army)
    {
        var other = _armies.FirstOrDefault(a => a != army && a.Faction == army.Faction && a.Province == army.Province && a.IsPresent && !a.IsMarching);
        if (other is null) return;
        // A battle goes on around the army that is in it.
        var (into, from) = !other.IsFighting && army.Id < other.Id ? (army, other) : (other, army);
        for (var k = 0; k < into.Men.Length; k++) into.Men[k] += from.Men[k];
        into.SignsUp |= from.SignsUp;
        into.PowerAtStart += from.PowerAtStart > 0 ? from.PowerAtStart : from.Power;
        _armies.Remove(from);
    }

    /// <summary>How much the ground and any fort help this army where it stands.</summary>
    public float DefenceOf(Army army)
    {
        var c = CountyOf(army.Province);
        if (c.Owner is not { } owner || (owner != army.Faction && Between(owner, army.Faction).Stance != Stance.Alliance)) return 1f;
        return Rules.Cover(army.Province.Terrain) * (c.Has(BuildingKind.Fort) ? 1.5f : 1f);
    }

    private void QuickFight(float days, Func<Army, bool> who)
    {
        var losses = new Dictionary<Army, float>();
        foreach (var army in _armies)
        {
            if (!army.IsPresent || !who(army)) continue;
            var enemies = EnemiesAt(army.Province, army.Faction).ToArray();
            if (enemies.Length == 0)
            {
                army.IsFighting = false;
                continue;
            }
            if (!army.IsFighting)
            {
                army.IsFighting = true;
                army.PowerAtStart = army.Power;
                if (!enemies.Any(e => e.IsFighting)) Say($"Battle in {army.Province.Name}: {army.Faction.Name} against {enemies[0].Faction.Name}", army.Faction, enemies[0].Faction);
            }
            // Everyone strikes at once: a fifth of their power a day, spread over the enemies by size.
            var facing = enemies.Sum(e => e.Power);
            foreach (var e in enemies) losses[e] = losses.GetValueOrDefault(e) + army.Power * 0.2f * days * (e.Power / Math.Max(1f, facing)) / DefenceOf(e);
        }
        // In army order, not dictionary order, so every machine agrees.
        foreach (var army in _armies.Where(losses.ContainsKey).ToArray())
        {
            var left = 1f - Math.Min(1f, losses[army] / Math.Max(1f, army.Power));
            for (var k = 0; k < army.Men.Length; k++) army.Men[k] *= left;
            if (army.Troops < 20) Destroy(army);
            else if (army.Power < army.PowerAtStart * 0.4f) Retreat(army);
        }
    }

    private void Destroy(Army army)
    {
        _armies.Remove(army);
        Say($"{army.Name} is destroyed in {army.Province.Name}", army.Faction);
    }

    private void Retreat(Army army)
    {
        var to = army.Province.Neighbors.Select(n => Map.Provinces[n])
            .Where(p => MayEnter(army.Faction, p) && !EnemiesAt(p, army.Faction).Any() && !(OwnerOf(p) is { } o && AtWar(o, army.Faction)))
            .OrderBy(p => OwnerOf(p) == army.Faction ? 0 : 1).ThenBy(p => MarchDays(army.Province, p)).FirstOrDefault();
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
        return days * (1f - 0.6f * c.Influence[f.Index] / 100f);
    }

    private void Capture(float days)
    {
        foreach (var c in _counties)
        {
            var here = _armies.Where(a => a.Province == c.Province && a.IsPresent && !a.IsMarching).ToArray();
            var taker = here.FirstOrDefault(a => a.Faction != c.Owner && (c.Owner is null || AtWar(a.Faction, c.Owner)))?.Faction;
            if (taker is null)
            {
                if (c.CaptureProgress > 0 && (c.CaptureProgress -= days / 3f) <= 0) (c.Capturer, c.CaptureProgress) = (null, 0);
                continue;
            }
            if (EnemiesAt(c.Province, taker).Any()) continue; // the battle comes first
            if (c.Capturer != taker) (c.Capturer, c.CaptureProgress) = (taker, 0);
            c.CaptureProgress += days / CaptureDays(taker, c.Province);
            if (c.CaptureProgress < 1) continue;
            var loser = c.Owner;
            Take(c, taker);
            Say(loser is null ? $"{taker.Name} takes {c.Province.Name} County by force" : $"{taker.Name} captures {c.Province.Name} from {loser.Name}", loser is null ? [taker] : [taker, loser]);
            // Grabbing free land by force makes the others nervous.
            if (loser is null) foreach (var f in Factions) Feel(f, taker, -2);
        }
    }

    /// <summary>Change who holds a province: for scenarios and tests. Play goes through annexing and capturing.</summary>
    public void SetOwner(Province p, Faction? owner) => Take(CountyOf(p), owner);

    private void Take(County c, Faction? to)
    {
        var from = c.Owner;
        (c.Owner, c.Capturer, c.CaptureProgress, c.Project, c.Recruiting) = (to, null, 0, null, null);
        if (to is not null) AddInfluence(c, to, Math.Max(0, 40 - c.Influence[to.Index]));
        if (from is null || from == to) return;
        c.BuildingList.Remove(BuildingKind.Fort); // it did not hold
        if (StateOf(from).Capital != c.Province) return;

        // A fallen capital moves to the county with the most built, if there is one left.
        var next = _counties.Where(x => x.Owner == from).OrderByDescending(x => x.BuildingList.Count).ThenBy(x => x.Province.Index).FirstOrDefault();
        StateOf(from).Capital = next?.Province;
        if (next is not null)
        {
            Announce($"{from.Name} moves its capital to {next.Province.Name}", from);
            return;
        }
        _armies.RemoveAll(a => a.Faction == from);
        _offers.RemoveAll(o => o.From == from);
        Announce($"{from.Name} has fallen", from);
    }
}
