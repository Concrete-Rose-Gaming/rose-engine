namespace CaravanWars.Sim;

/// <summary>Zones of control: big counties are taken piece by piece, and their towns defend themselves.</summary>
public sealed partial class Campaign
{
    /// <summary>Days both sides take to regroup between two fights in the same county.</summary>
    public const float RegroupDays = 2;

    private static Zone[] MakeZones(Province p, bool capital)
    {
        var count = p.ZoneSites.Count;
        return p.ZoneSites.Select((z, i) => new Zone
        {
            Index = i, Name = z.Name, Center = z.Center,
            Size = i == 0 ? capital || count >= 4 ? TownSize.City : count == 3 ? TownSize.Town : count == 2 ? TownSize.Village : TownSize.Open : count >= 4 ? TownSize.Town : TownSize.Village,
        }).ToArray();
    }

    /// <summary>The zone a faction has to go for next: from the side it came from, and the middle last. Null if nothing is left that it may take.</summary>
    public Zone? NextZone(County c, Faction f)
    {
        var from = _armies.FirstOrDefault(a => a.Faction == f && a.Province == c.Province)?.CameFrom?.Center ?? c.Province.Center;
        return c.Zones.Where(z => z.Owner is null ? c.Owner is null : AtWar(f, z.Owner)).OrderBy(z => z.Index == 0 ? 1 : 0).ThenBy(z => System.Numerics.Vector2.Distance(z.Center, from)).ThenBy(z => z.Index).FirstOrDefault();
    }

    /// <summary>Days to walk into every zone of a county that nobody defends. Where there is a fight, that decides instead.</summary>
    public float DaysToTake(Faction f, Province p) => CaptureDays(f, p) * (1 + (CountyOf(p).Zones.Count - 1) * 0.3f);

    /// <summary>Share of a county its owner really controls.</summary>
    private static float HeldShare(County c) => c.Owner is null ? 1 : c.Zones.Count(z => z.Owner == c.Owner) / (float)c.Zones.Count;

    public float RegroupLeft(Army a) => Math.Max(0, (a.RestUntil - _steps) / (float)StepsPerDay);
    private bool IsResting(Army a) => a.RestUntil > _steps;

    /// <summary>
    /// The local watch that stands in the way of this faction here, if there is one: the owner's, or that of someone
    /// holding part of a divided city, whom even the owner has to fight to get it back.
    /// </summary>
    private Zone? WatchAgainst(County c, Faction f) =>
        NextZone(c, f) is { Watch: >= 4, Owner: { } o } z && o != f && AtWar(o, f) ? z : null;

    /// <summary>The enemy-held part of a city this faction owns, if there is any left to take back.</summary>
    public Zone? HeldAgainst(County c, Faction f) => c.Owner == f && WatchAgainst(c, f) is { } z && z.Owner != f ? z : null;

    /// <summary>
    /// A divided city is a standoff: its owner's armies keep to their own streets until told to storm the rest. The
    /// computer gives that order only after the opening months, and only with the odds well on its side.
    /// </summary>
    private bool StandsOff(Army a)
    {
        var c = CountyOf(a.Province);
        if (HeldAgainst(c, a.Faction) is not { } z) return false;
        if (!ComputerPlays || a.Faction == Player) return !a.Storms;
        if (Days < Rules.OpeningPeace) return true;
        var ours = _armies.Where(x => x.Province == c.Province && x.Faction == a.Faction && x.IsPresent).Sum(x => x.Power * StrengthOf(x));
        return ours < StrengthNeeded(a.Faction, c, z) * Rules.GoodOdds;
    }

    public void SetStorm(Army army, bool on) => army.Storms = on;

    /// <summary>
    /// How strong a watch holds a zone of a city split with an enemy: everyone there has picked a side and dug in, so it
    /// takes a real army to clear it, not the garrison next door.
    /// </summary>
    private static float GuestWatch(Zone z, Faction f) => 2 * Zone.WatchWanted(TownSize.City) * f.Doctrine.Watch;

    private void TakeZone(County c, Zone z, Faction f)
    {
        Settle(c, z.Watch, 0); // what is left of the watch melts into the town
        (z.Owner, z.Watch, z.DaysAlone) = (f, 0, 0);
        if (c.Zones.Any(x => x.Owner == c.Owner))
        {
            Say($"{f.Name} takes {z.Name} in {c.Province.Name} County", c.Owner is { } o ? [f, o] : [f]);
            return;
        }
        // The owner has nothing left. If two invaders shared it, the county goes to who holds the middle, and the
        // other keeps its part for as long as they are at war.
        var (loser, winner) = (c.Owner, c.Zones[0].Owner!);
        var rest = c.Zones.Where(x => x.Owner != winner).Select(x => (Zone: x, x.Owner)).ToArray();
        Take(c, winner);
        c.Grudge = loser is null ? 0.6f : 1;
        foreach (var (part, holder) in rest) part.Owner = holder;
        Say(loser is null ? $"{winner.Name} takes {c.Province.Name} County by force" : $"{winner.Name} captures {c.Province.Name} from {loser.Name}", loser is null ? [winner] : [winner, loser]);
        // Grabbing free land by force makes the others nervous.
        if (loser is null) foreach (var x in Factions) Feel(x, winner, -2);
    }

    /// <summary>Once a day: towns raise their watch, and zones nobody stays to hold go back.</summary>
    private void KeepZones()
    {
        foreach (var c in _counties)
        {
            var fought = _battles.Any(b => b.Province == c.Province);
            foreach (var z in c.Zones)
            {
                if (z.Owner == c.Owner)
                {
                    z.DaysAlone = 0;
                    var wanted = Zone.WatchWanted(z.Size) * (c.Owner?.Doctrine.Watch ?? 1);
                    if (fought || c.Owner is not { } o || c.Zones.Any(x => x.Owner != o) || z.Watch >= wanted || c.Influence[o.Index] < 40 || IsRestless(c) || c.People < 1500) continue;
                    var join = Math.Min(wanted * 0.05f, wanted - z.Watch);
                    Leave(c, join);
                    z.Watch += join;
                    continue;
                }
                if (z.Owner is { } guest && c.Owner is { } host && !AtWar(guest, host))
                {
                    (z.Owner, z.DaysAlone) = (host, 0); // they made peace: no part of it stays behind
                    continue;
                }
                if (fought || z.Owner is not { } holder || _armies.Any(a => a.Faction == holder && a.Province == c.Province && a.IsPresent)) { z.DaysAlone = 0; continue; }
                if (z.Watch >= 4)
                {
                    // Its own watch holds it, and slowly makes good its losses.
                    z.DaysAlone = 0;
                    var wanted = GuestWatch(z, holder);
                    if (z.Watch < wanted && c.People >= 1500 && !IsRestless(c))
                    {
                        var join = Math.Min(wanted * 0.03f, wanted - z.Watch);
                        Leave(c, join);
                        z.Watch += join;
                    }
                    continue;
                }
                // Nobody left behind to keep it.
                var hurry = c.Owner is { } own && _armies.Any(a => a.Faction == own && a.Province == c.Province && a.IsPresent);
                if (hurry || ++z.DaysAlone >= 4) (z.Owner, z.DaysAlone) = (c.Owner, 0);
            }
        }
    }
}
