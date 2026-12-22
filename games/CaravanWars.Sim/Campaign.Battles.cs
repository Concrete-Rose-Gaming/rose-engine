using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>One battle under way in a county.</summary>
public sealed class Battle
{
    internal readonly Dictionary<Army, float[]> Known = new();
    /// <summary>How well each army fights, from the supplies it had when it joined. What happens on the roads meanwhile counts next time.</summary>
    internal readonly Dictionary<Army, float> Strength = new();
    internal readonly List<Army>[] SideArmies = [new(), new()];

    public required Province Province { get; init; }
    /// <summary>The part of the county it is about.</summary>
    public required Zone Zone { get; init; }
    internal Army? Watch { get; init; }
    public required float StartDay { get; init; }
    /// <summary>Side 0 was there first or owns the land; side 1 came to take it.</summary>
    public IReadOnlyList<Army> Armies(int side) => SideArmies[side];
    public Faction[] Sides { get; } = new Faction[2];
    public float[] StartMen { get; } = new float[2];
    public required Skirmish Skirmish { get; init; }
    /// <summary>The way side 1 came from, as a direction on the map.</summary>
    public Vector2 From { get; init; }
    public int? Winner => Skirmish.Winner;
    /// <summary>How it ended, in a sentence.</summary>
    public string? Outcome { get; internal set; }
    /// <summary>Who won, or null while it goes on and if it was called off.</summary>
    public Faction? Victor { get; internal set; }

    /// <summary>Kilometres on the map for each metre of the field.</summary>
    public float Scale => Skirmish.Field.Draw;

    public Vector2 ToMap(Vector2 field) => Zone.Center + (new Vector2(From.Y, -From.X) * field.X + From * field.Y) * Scale;
    public Vector2 ToField(Vector2 map) => ToField(map, Zone.Center, From, Scale);
    internal static Vector2 ToField(Vector2 map, Vector2 center, Vector2 from, float scale)
    {
        var d = (map - center) / scale;
        return new Vector2(d.X * from.Y - d.Y * from.X, Vector2.Dot(d, from));
    }
    public int MenOf(int side) => SideArmies[side].Sum(a => a.Troops);
    public int SideOf(Faction f) => Sides[0] == f || SideArmies[0].Any(a => a.Faction == f) ? 0 : Sides[1] == f || SideArmies[1].Any(a => a.Faction == f) ? 1 : -1;
}

public sealed partial class Campaign
{
    /// <summary>Seconds of squad fighting in a day on the map.</summary>
    public const float FightSeconds = 0.24f * StepsPerDay;
    /// <summary>Every fight moves in steps this long, watched or not: other steps would give another winner.</summary>
    public const float FightStep = FightSeconds / StepsPerDay;

    private readonly List<Battle> _battles = new();
    public IReadOnlyList<Battle> Battles => _battles;
    /// <summary>A battle waiting for the player to set up. The world stands still until it begins.</summary>
    public Battle? Planning => _battles.Find(b => !b.Skirmish.HasBegun);

    private void Fight()
    {
        foreach (var army in _armies.Where(a => a.IsPresent).ToArray())
        {
            if (IsResting(army) || !army.IsPresent) continue;
            if (!army.IsFighting && (IsBattlefield(CountyOf(army.Province)) || EnemiesAt(army.Province, army.Faction).Any() || WatchAgainst(CountyOf(army.Province), army.Faction) is not null && !StandsOff(army))) Join(army);
        }
        if (Planning is not null) return;
        foreach (var b in _battles.ToArray())
        {
            if (!_battles.Contains(b)) continue; // the last one ended a faction, and this with it
            Muster(b);
            b.Skirmish.Step(FightStep, a => b.Strength[a]);
            Report(b);
            if (b.Winner is { } winner) End(b, winner, b.Skirmish.IsQuiet);
        }
    }

    /// <summary>An army meets an enemy: join the battle there, or start one.</summary>
    private void Join(Army army)
    {
        var b = _battles.Find(x => x.Province == army.Province);
        var isNew = b is null;
        if (b is null)
        {
            var county = CountyOf(army.Province);
            var all = EnemiesAt(army.Province, army.Faction).Append(army).OrderBy(a => a.Faction == county.Owner ? 0 : county.Owner is { } o && AtWar(a.Faction, o) ? 2 : 1).ThenBy(a => a.ArrivedAt).ThenBy(a => a.Id).ToArray();
            var first = all[0].Faction;
            // No army against it, so it is a town's watch: the owner's, or that of whoever holds part of the city.
            var guard = WatchAgainst(county, first);
            var other = all.FirstOrDefault(a => AtWar(a.Faction, first))?.Faction ?? guard?.Owner ?? county.Owner!;
            var watchOnly = !all.Any(a => a.Faction == other);
            // Whoever does not own the land attacks, or came last. After that whoever won the last fight here
            // presses on, but an owner only to win back ground: it never comes out to meet an attack. A watch never
            // comes out at all.
            var presses = watchOnly ? first : other == county.Owner ? first : other;
            if (county.Pressing == first && (first != county.Owner || county.Zones.Any(z => z.Owner == other))) presses = first;
            var holds = presses == first ? other : first;
            // The computer does not attack without hope: an owner waits for them to come, anyone else goes home.
            for (var turn = 0; turn < 2 && IsHopeless(county, ZoneToFightFor(county, holds, presses), presses, holds); turn++)
                if (watchOnly && presses == county.Owner) return; // it waits for a better day
                else if (presses == county.Owner) (holds, presses) = (presses, holds);
                else if (Withdraw(county, presses)) return;
                else break;
            var zone = ZoneToFightFor(county, holds, presses);
            var came = _armies.FirstOrDefault(a => a.Province == army.Province && a.Faction == presses)?.CameFrom;
            var from = came is null || came == army.Province ? new Vector2(0, 1) : Vector2.Normalize(came.Center - army.Province.Center);
            Army? watch = null;
            if (zone.Owner == holds && zone.Watch >= 4)
            {
                watch = new Army(1_000_000 + army.Province.Index * 100 + zone.Index, holds, $"{zone.Name} Watch", army.Province) { IsWatch = true };
                watch.Men[(int)UnitKind.Militia] = zone.Watch;
            }
            b = new Battle { Province = army.Province, Zone = zone, Watch = watch, StartDay = (float)Days, From = from, Skirmish = MakeField(army.Province, zone, from, HasFort(county, holds)) };
            (b.Sides[0], b.Sides[1]) = (holds, presses);
            _battles.Add(b);
            Say($"Battle for {zone.Name}: {presses.Name} against {holds.Name}", holds, presses);
        }
        Muster(b);
        var mine = Player is { } me ? b.SideOf(me) : -1;
        if (mine >= 0) b.Skirmish.AutoReserves[mine] = false;
        if (!isNew) return; // newcomers wait in reserve
        for (var side = 0; side < 2; side++) b.Skirmish.ChoosePlan(side, army.Province.Fips + (int)Days);
        if (mine < 0) b.Skirmish.Begin();
    }

    private Zone ZoneToFightFor(County c, Faction holds, Faction presses)
    {
        var next = NextZone(c, presses);
        return c.Zones.Where(z => z.Owner == holds).OrderBy(z => z == next ? 0 : 1).ThenBy(z => z.Index == 0 ? 1 : 0).ThenBy(z => z.Index).FirstOrDefault() ?? next ?? c.Zones[0];
    }

    /// <summary>Bring the battle in line with which armies are here and how many they are.</summary>
    private void Muster(Battle b)
    {
        for (var side = 0; side < 2; side++)
            foreach (var gone in b.SideArmies[side].Where(a => !a.IsWatch && (!_armies.Contains(a) || a.Province != b.Province || !a.IsPresent || !MayJoin(a, side))).ToArray())
            {
                b.SideArmies[side].Remove(gone);
                if (_armies.Contains(gone)) b.StartMen[side] -= gone.Men.Sum(); // it left, it did not die
                b.Known.Remove(gone);
                b.Skirmish.Remove(gone);
                gone.IsFighting = false;
            }
        foreach (var a in b.Watch is { } w ? _armies.Append(w) : _armies)
        {
            if (a.Province != b.Province || !a.IsPresent) continue;
            if (b.Known.TryGetValue(a, out var known))
            {
                var at = b.SideArmies[0].Contains(a) ? 0 : 1;
                b.StartMen[at] += a.Men.Sum() - known.Sum(); // recruits and deserters are no casualties
                b.Skirmish.Match(at, a, known);
            }
            else
            {
                // At war with both sides, or with somebody on the side it would join: wait until this is over.
                var side = MayJoin(a, 1) ? 1 : 0;
                if (!MayJoin(a, side) || b.SideArmies[side].Any(x => AtWar(x.Faction, a.Faction))) continue;
                if (IsResting(a) && b.SideArmies[side].Count > 0) continue; // others do the fighting while it regroups
                b.SideArmies[side].Add(a);
                b.StartMen[side] += a.Men.Sum();
                b.Skirmish.Deploy(side, a);
                var spirit = SpiritOf(a.Faction) * HeartOf(a);
                if (spirit != 1) foreach (var s in b.Skirmish.Squads) if (s.Army == a) (s.Spirit, s.Morale) = (spirit, 100 * Math.Min(1, spirit));
                b.Strength[a] = StrengthOf(a) * CommandOf(a, b, attacking: side == 1);
                a.IsFighting = true;
            }
            b.Known[a] = (float[])a.Men.Clone();
        }

        bool MayJoin(Army a, int side) => AtWar(a.Faction, b.Sides[1 - side]) && !AtWar(a.Faction, b.Sides[side]);
    }

    private void Report(Battle b)
    {
        foreach (var side in b.SideArmies)
            foreach (var a in side)
            {
                foreach (var kind in Enum.GetValues<UnitKind>()) a.Men[(int)kind] = b.Skirmish.MenIn(a, kind);
                b.Known[a] = (float[])a.Men.Clone();
            }
        if (b.Watch is { } watch) b.Zone.Watch = watch.Men.Sum();
    }

    /// <summary>Peace, a faction's fall or a county that changes hands in some other way leaves nothing to fight for. Everyone stands down where they are.</summary>
    private void CallOffBattles()
    {
        foreach (var b in _battles.Where(b => !AtWar(b.Sides[0], b.Sides[1]) || (b.Watch is { } w && b.Zone.Owner != w.Faction)).ToArray())
        {
            _battles.Remove(b);
            foreach (var a in b.SideArmies.SelectMany(s => s)) a.IsFighting = false;
            b.Outcome = $"The battle for {b.Zone.Name} is called off";
            Say(b.Outcome, b.Sides[0], b.Sides[1]);
        for (var side = 0; side < 2; side++) Mourn(b.Sides[side], b.StartMen[side] - b.MenOf(side));
        }
    }

    /// <param name="calledOff">The attack was given up, not beaten off.</param>
    private void End(Battle b, int winner, bool calledOff)
    {
        _battles.Remove(b);
        Remember(b, winner);
        var (won, lost) = (b.Sides[winner], b.Sides[1 - winner]);
        b.Victor = won;
        var how = calledOff ? $"{lost.Name} calls off the attack on {b.Zone.Name}" : b.Skirmish.FellBack is { } gave ? $"{b.Sides[gave].Name} falls back from {b.Zone.Name}" : $"{won.Name} wins the battle for {b.Zone.Name}";
        b.Outcome = $"{how}. Lost: {b.Sides[0].Name} {Math.Max(0, b.StartMen[0] - b.MenOf(0)):0}, {b.Sides[1].Name} {Math.Max(0, b.StartMen[1] - b.MenOf(1)):0}";
        Say(b.Outcome, b.Sides[0], b.Sides[1]);
        for (var side = 0; side < 2; side++) Mourn(b.Sides[side], b.StartMen[side] - b.MenOf(side));
        foreach (var a in b.SideArmies.SelectMany(s => s)) a.IsFighting = false;
        var county = CountyOf(b.Province);
        county.Pressing = won;
        var winners = b.SideArmies[winner].Where(a => !a.IsWatch).ToArray();
        // Only from the loser: two guests may fight on land that belongs to neither.
        // And only with somebody on the ground to hold it.
        if (winner == 1 && winners.Any(a => a.HasGroundTroops) && (b.Zone.Owner is null || b.Zone.Owner == lost)) TakeZone(county, b.Zone, won);
        var strength = b.SideArmies[winner].Sum(a => a.Power);
        if (b.Skirmish.HasBegun) foreach (var a in winners) a.RestUntil = _steps + (int)(RegroupDays * StepsPerDay);
        // Those who come through a real fight have learned something, winners more.
        if (b.Skirmish.HasBegun)
            for (var side = 0; side < 2; side++)
                foreach (var a in b.SideArmies[side].Where(a => !a.IsWatch))
                    a.Training = Math.Min(1, a.Training + (side == winner ? Rules.WonTraining : Rules.LostTraining));
        foreach (var a in b.SideArmies[1 - winner].Where(a => !a.IsWatch).ToArray())
        {
            if (!_armies.Contains(a)) continue;
            if (a.Troops < 4) Destroy(a);
            // Who gives up an attack leaves the county: staying to defend its part of it instead would cost nothing.
            else if ((!calledOff || a.Faction == county.Owner || WayBack(a) is null) && county.Zones.Any(z => z.Owner == a.Faction) && (IsHuman(a.Faction) || a.Power > strength * 0.4f))
            {
                // There is more of the county to fight for.
                a.RestUntil = _steps + (int)(RegroupDays * StepsPerDay);
                Say($"{a.Name} regroups in {county.Zones.First(z => z.Owner == a.Faction).Name}", a.Faction);
            }
            else Retreat(a, calledOff ? WayBack(a) : WayOut(a));
        }
    }

    // --- What the player decides.

    /// <summary>The plan is set: let time run again.</summary>
    public void Begin(Battle b) => b.Skirmish.Begin();

    /// <summary>Skip to the end of a battle, officers sending the reserves. Only for tests: players watch every fight.</summary>
    internal void Settle(Battle b)
    {
        if (!_battles.Contains(b)) return;
        Muster(b); // someone may have joined since the last step
        var s = b.Skirmish;
        s.Begin();
        s.AutoReserves[0] = s.AutoReserves[1] = true;
        while (s.Winner is null) s.Step(FightStep, a => b.Strength[a]);
        Report(b);
        End(b, s.Winner.Value, s.IsQuiet);
    }

    /// <summary>Call the army back. Before the fight that costs nobody, but the other side need not rest; after that it costs some of those under fire.</summary>
    public void FallBack(Battle b, int side)
    {
        if (!_battles.Contains(b)) return;
        Muster(b);
        if (b.Skirmish.HasBegun) b.Skirmish.Concede(side);
        Report(b);
        End(b, 1 - side, side == 1);
    }

    /// <summary>The land as a battlefield: the rivers and roads that are there, and woods and ruins that are always the same for a county.</summary>
    private Skirmish MakeField(Province p, Zone zone, Vector2 from, bool fort)
    {
        var size = FieldSize.Of(zone.Size);
        IEnumerable<Vector2[]> Across(LineKind kind)
        {
            foreach (var line in Infrastructure.Lines)
            {
                if (line.Kind != kind) continue;
                var piece = new List<Vector2>();
                foreach (var q in Infrastructure.Walk(line.Points, 2f))
                {
                    var at = Battle.ToField(q, zone.Center, from, size.Draw);
                    if (MathF.Abs(at.X) < size.Half.X + 80 && MathF.Abs(at.Y) < size.Half.Y + 80) piece.Add(at);
                    else if (piece.Count > 1) { yield return piece.ToArray(); piece = new(); }
                    else piece.Clear();
                }
                if (piece.Count > 1) yield return piece.ToArray();
            }
        }
        var noise = new Random(p.Fips * 7 + zone.Index * 101 + 1); // seeded, so every game and machine gets the same field
        var patches = new List<Patch>();
        var city = zone.Size != TownSize.Open && p.TownPlans.Count > 0;
        var (min, max) = Skirmish.BoundsOf(zone.Size);
        if (fort) patches.Add(new Patch(PatchKind.Fort, new Vector2(0, -size.StartGap - 20), 75));
        void Scatter(PatchKind kind, int count, float least, float most)
        {
            for (var tries = 0; count > 0 && tries < 80; tries++)
            {
                var radius = least + noise.NextSingle() * (most - least);
                var at = new Vector2((noise.NextSingle() * 2 - 1) * (size.Half.X - 100), (noise.NextSingle() * 2 - 1) * (size.Half.Y - 100));
                if (city && at.X > min.X - radius - 25 && at.X < max.X + radius + 25 && at.Y > min.Y - radius && at.Y < max.Y + radius) continue;
                if (patches.Any(q => Vector2.Distance(q.Center, at) < q.Radius + radius + 15)) continue;
                patches.Add(new Patch(kind, at, radius));
                count--;
            }
        }
        Scatter(PatchKind.Ruins, 1, 45, 60);
        Scatter(PatchKind.Woods, p.Terrain switch { Terrain.Mountain or Terrain.Plateau => 8, Terrain.Plain or Terrain.Basin => 4, _ => 6 }, 55, 110);
        var field = new Skirmish(patches, Across(LineKind.River), Across(LineKind.Interstate), Rules.HomeCover(p.Terrain) * (fort ? Rules.FortDefence : 1));
        if (city) field.WithTown(p.TownPlans[zone.Index], zone.Size, from);
        return field.WithLanes(p.Fips * 3 + zone.Index);
    }

    // --- Supply lines: armies cut off from their capital weaken.

    /// <summary>How well an army fights for what it carries.</summary>
    private float StrengthOf(Army a) => TrainingEdge(a) * (OwnerOf(a.Province) == a.Faction ? a.Faction.Doctrine.AtHome : 1) * (Rules.IsHigh(a.Province.Terrain) ? a.Faction.Doctrine.InHills : 1) * EffectivenessOf(a);

    /// <summary>The way supplies travel from the capital to an army, or null if it is cut off.</summary>
    public List<Province>? SupplyLine(Army army)
    {
        if (StateOf(army.Faction).Capital is not { } seat) return null;
        var f = army.Faction;
        var before = new int[_counties.Length];
        Array.Fill(before, -1);
        var beyond = new int[_counties.Length]; // counties in a row outside our own land
        var queue = new Queue<int>();
        before[seat.Index] = seat.Index;
        queue.Enqueue(seat.Index);
        while (queue.TryDequeue(out var i))
        {
            if (i == army.Province.Index)
            {
                var line = new List<Province>();
                for (; i != before[i]; i = before[i]) line.Add(Map.Provinces[i]);
                line.Add(seat);
                line.Reverse();
                return line;
            }
            foreach (var n in Map.Provinces[i].Neighbors)
            {
                if (before[n] >= 0) continue;
                var c = _counties[n];
                var ours = c.Owner == f || (c.Owner is { } o && Between(o, f).Stance == Stance.Alliance);
                var reach = ours ? 0 : beyond[i] + 1;
                if (reach > 2) continue;
                if (n != army.Province.Index && EnemiesAt(c.Province, f).Any()) continue; // enemy troops sit on the road
                (before[n], beyond[n]) = (i, reach);
                queue.Enqueue(n);
            }
        }
        return null;
    }

    private void Supply()
    {
        foreach (var a in _armies)
        {
            var was = a.IsCutOff;
            var line = SupplyLine(a);
            a.IsCutOff = line is null;
            a.Upkeep = a.IsWatch ? 1 : UpkeepFactor(a, line, p => _counties[p.Index].Owner is { } o && (o == a.Faction || Between(o, a.Faction).Stance == Stance.Alliance));
            a.Supply = Math.Clamp(a.Supply + (a.IsCutOff ? -14 : 25), 0, 100);
            if (a.IsCutOff && !was) Say($"{a.Name} is cut off from its supplies in {a.Province.Name}", a.Faction);
            if (a.Supply <= 0) for (var k = 0; k < a.Men.Length; k++) a.Men[k] *= 0.96f;
        }
    }

    /// <summary>Set up a battle at once, for trying it out: this faction attacks its nearest rival in the county between them, or in its city.</summary>
    /// <param name="drones">Give the attacker a squad of every kind of drone too, to see them fight.</param>
    public void StageBattle(Faction attacker, bool inCity = false, bool drones = false)
    {
        var rival = Factions.Where(f => f != attacker && !StateOf(f).IsOut).OrderBy(f => Vector2.Distance(f.Capital.Center, attacker.Capital.Center)).First();
        // Free land beside the capital if there is any, as in the classic start; otherwise any county beside it.
        var place = inCity ? rival.Capital : attacker.Capital.Neighbors.Select(n => Map.Provinces[n]).OrderBy(p => OwnerOf(p) is null ? 0 : 1)
            .ThenBy(p => p.Neighbors.Contains(rival.Capital.Index) ? 0 : 1).ThenBy(p => Vector2.Distance(p.Center, rival.Capital.Center)).First();
        if (!inCity) Take(CountyOf(place), rival);
        else foreach (var z in CountyOf(place).Zones.Skip(1)) (z.Owner, z.Watch) = (attacker, 0); // straight to the middle of it
        var r = Between(attacker, rival);
        (r.Stance, r.Since, r.TruceUntil) = (Stance.War, (float)Days, 0);
        // As strong as so many militia, rangers, trucks and helicopters, in what each has of its own (and tanks, for who has them).
        foreach (var (f, parts) in new[] { (attacker, new float[] { 100, 60, 24, 8, 16 }), (rival, new float[] { 120, 40, 12, 4, 8 }) })
        {
            var army = _armies.First(a => a.Faction == f);
            Array.Clear(army.Men);
            for (var i = 0; i < Math.Min(parts.Length, f.Doctrine.Roster.Length); i++)
            {
                if (f.Doctrine == Doctrine.Plain && i == 3) continue;
                var rule = Rules.Of(f.Doctrine.Roster[i]);
                var like = Rules.Of(Doctrine.Plain.Roster[i < 4 ? i : 2]); // a fifth unit is measured against trucks
                army.Men[(int)f.Doctrine.Roster[i]] = MathF.Max(rule.Crew, MathF.Round(parts[i] * like.Power / rule.Power / rule.Crew) * rule.Crew);
            }
            army.SignsUp = false;
            if (drones && f == attacker)
                foreach (var kind in Enum.GetValues<UnitKind>().Where(k => Rules.Of(k).IsDrone)) army.Men[(int)kind] = Rules.Of(kind).Men;
            army.Path.Clear();
            (army.Progress, army.CameFrom, army.Province) = (0, f.Capital, f == rival ? place : army.Province);
        }
        var mine = _armies.First(a => a.Faction == attacker);
        (mine.CameFrom, mine.Province, mine.ArrivedAt) = (attacker.Capital, place, _steps + 1);
    }
}
