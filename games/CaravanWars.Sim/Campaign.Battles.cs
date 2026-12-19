using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>How battles are fought. Quick is the plain sum from the first version.</summary>
public enum BattleStyle
{
    Quick,
    /// <summary>Squads fight on the campaign map while time goes on, and need supply lines.</summary>
    Map,
    /// <summary>The player's battles happen on a field of their own while the map waits.</summary>
    Field,
    /// <summary>A front, reserves, bonuses and dice.</summary>
    Front,
}

/// <summary>One battle under way in a county.</summary>
public sealed class Battle
{
    internal readonly Dictionary<Army, float[]> Known = new();
    internal readonly List<Army>[] SideArmies = [new(), new()];

    public required Province Province { get; init; }
    public required float StartDay { get; init; }
    /// <summary>Side 0 was there first or owns the land; side 1 came to take it.</summary>
    public IReadOnlyList<Army> Armies(int side) => SideArmies[side];
    public Faction[] Sides { get; } = new Faction[2];
    public float[] StartMen { get; } = new float[2];
    public Skirmish? Skirmish { get; init; }
    public FrontBattle? Front { get; init; }
    /// <summary>The way side 1 came from, as a direction on the map.</summary>
    public Vector2 From { get; init; }
    public int? Winner => Skirmish?.Winner ?? Front?.Winner;
    public int MenOf(int side) => SideArmies[side].Sum(a => a.Troops);
    public int SideOf(Faction f) => Sides[0] == f || SideArmies[0].Any(a => a.Faction == f) ? 0 : Sides[1] == f || SideArmies[1].Any(a => a.Faction == f) ? 1 : -1;
}

public sealed partial class Campaign
{
    /// <summary>Seconds of squad fighting in a day on the map.</summary>
    public const float FightSeconds = 24;

    private readonly List<Battle> _battles = new();
    public IReadOnlyList<Battle> Battles => _battles;
    public BattleStyle Style { get; set; }
    /// <summary>The player's battle on its own field. The campaign stands still until <see cref="EndField"/>.</summary>
    public Battle? Field { get; private set; }

    private void Fight(float days)
    {
        if (Style == BattleStyle.Quick)
        {
            QuickFight(days, _ => true);
            return;
        }
        foreach (var army in _armies.Where(a => a.IsPresent).ToArray())
        {
            if (!EnemiesAt(army.Province, army.Faction).Any()) { army.IsFighting = false; continue; }
            if (army.IsFighting) continue;
            Join(army);
            if (Field is not null) return;
        }
        if (Style == BattleStyle.Field) QuickFight(days, a => Player is null || !_armies.Any(x => x.Faction == Player && x.Province == a.Province));
        foreach (var b in _battles.ToArray())
        {
            Muster(b);
            b.Skirmish?.Step(days * FightSeconds, StrengthOf);
            b.Front?.Step(days);
            Report(b);
            if (b.Winner is { } winner) End(b, winner);
        }
    }

    /// <summary>An army meets an enemy: join the battle there, or start one.</summary>
    private void Join(Army army)
    {
        if (Style == BattleStyle.Field && !(army.Faction == Player || EnemiesAt(army.Province, army.Faction).Any(e => e.Faction == Player))) return;
        var b = _battles.Find(x => x.Province == army.Province);
        if (b is null)
        {
            var enemies = EnemiesAt(army.Province, army.Faction).ToArray();
            // Whoever owns the land defends it. On free land it is whoever was there first.
            var county = CountyOf(army.Province);
            var all = enemies.Append(army).OrderBy(a => a.Faction == county.Owner ? 0 : county.Owner is { } o && AtWar(a.Faction, o) ? 2 : 1).ThenBy(a => a.ArrivedAt).ThenBy(a => a.Id).ToArray();
            var home = all[0];
            var guest = all.First(a => AtWar(a.Faction, home.Faction));
            var from = guest.CameFrom is { } p ? Vector2.Normalize(p.Center - army.Province.Center) : new Vector2(0, 1);
            b = new Battle
            {
                Province = army.Province, StartDay = (float)Days, From = from,
                Skirmish = Style == BattleStyle.Front ? null : MakeField(army.Province, Style == BattleStyle.Map),
                Front = Style == BattleStyle.Front ? new FrontBattle(WidthOf(army.Province), army.Province.Fips * 31 + _steps) : null,
            };
            (b.Sides[0], b.Sides[1]) = (home.Faction, guest.Faction);
            _battles.Add(b);
            Say($"Battle in {army.Province.Name}: {home.Faction.Name} against {guest.Faction.Name}", home.Faction, guest.Faction);
        }
        Muster(b);
        if (Style != BattleStyle.Field) return;
        var fight = b.Skirmish!;
        for (var side = 0; side < 2; side++)
        {
            fight.ChoosePlan(side, army.Province.Fips + (int)Days);
            // Rangers out ahead, or friends among the locals, tell where the enemy stands.
            fight.Scouted[side] = b.SideArmies[side].Sum(a => a.Men[(int)UnitKind.Rangers]) >= 50 || CountyOf(army.Province).Influence[b.Sides[side].Index] >= 30;
        }
        if (Player is { } me && b.SideOf(me) is >= 0 and var mine) fight.AutoReserves[mine] = false;
        Field = b;
    }

    /// <summary>Bring the battle in line with which armies are here and how many they are.</summary>
    private void Muster(Battle b)
    {
        foreach (var side in b.SideArmies)
            foreach (var gone in side.Where(a => !_armies.Contains(a) || a.Province != b.Province || !a.IsPresent).ToArray())
            {
                side.Remove(gone);
                b.Known.Remove(gone);
                b.Skirmish?.Remove(gone);
                b.Front?.Remove(gone);
                gone.IsFighting = false;
            }
        foreach (var a in _armies)
        {
            if (a.Province != b.Province || !a.IsPresent) continue;
            if (b.Known.TryGetValue(a, out var known))
            {
                var at = b.SideArmies[0].Contains(a) ? 0 : 1;
                b.Skirmish?.Match(at, a, known);
                b.Front?.Match(at, a, known);
            }
            else
            {
                var side = AtWar(a.Faction, b.Sides[0]) ? 1 : AtWar(a.Faction, b.Sides[1]) ? 0 : -1;
                if (side < 0) continue;
                b.SideArmies[side].Add(a);
                b.StartMen[side] += a.Troops;
                b.Skirmish?.Deploy(side, a);
                b.Front?.Add(side, a);
                (a.IsFighting, a.PowerAtStart) = (true, a.Power);
            }
            b.Known[a] = (float[])a.Men.Clone();
        }
        if (b.Front is { } front) for (var side = 0; side < 2; side++) SetBonuses(b, front, side);
    }

    private void Report(Battle b)
    {
        foreach (var side in b.SideArmies)
            foreach (var a in side)
            {
                foreach (var kind in Enum.GetValues<UnitKind>()) a.Men[(int)kind] = b.Skirmish?.MenIn(a, kind) ?? b.Front!.MenIn(a, kind);
                b.Known[a] = (float[])a.Men.Clone();
            }
    }

    private void End(Battle b, int winner)
    {
        _battles.Remove(b);
        if (Field == b) Field = null;
        Say($"{b.Sides[winner].Name} wins the battle in {b.Province.Name}: {b.Sides[0].Name} lost {Math.Max(0, b.StartMen[0] - b.MenOf(0)):0}, {b.Sides[1].Name} {Math.Max(0, b.StartMen[1] - b.MenOf(1)):0}", b.Sides[0], b.Sides[1]);
        foreach (var a in b.SideArmies.SelectMany(s => s)) a.IsFighting = false;
        foreach (var a in b.SideArmies[1 - winner].ToArray())
            if (!_armies.Contains(a)) continue;
            else if (a.Troops < 20) Destroy(a);
            else Retreat(a);
    }

    // --- The field the player fights on.

    public void StepField(float seconds)
    {
        if (Field is not { Skirmish: { } s } b) return;
        s.Step(seconds, StrengthOf);
        Report(b);
    }

    /// <summary>Let the officers fight it out to the end.</summary>
    public void SettleField()
    {
        if (Field is not { Skirmish: { } s } b) return;
        s.SetAuto(s.Squads, true);
        s.AutoReserves[0] = s.AutoReserves[1] = true;
        while (s.Winner is null) s.Step(0.1f, StrengthOf);
        Report(b);
    }

    /// <summary>Leave the field: it was won or lost, or the player gives it up.</summary>
    public void EndField()
    {
        if (Field is { } b) End(b, b.Winner ?? (Player is { } me && b.SideOf(me) == 0 ? 1 : 0));
    }

    /// <summary>The player calls the army back from the field. It costs some of those under fire.</summary>
    public void RetreatFromField()
    {
        if (Field is not { Skirmish: { } s } b || Player is not { } me) return;
        s.Concede(b.SideOf(me));
        Report(b);
    }

    /// <summary>The player breaks off a battle: the army falls back at once.</summary>
    public void Withdraw(Battle b, int side) => End(b, 1 - side);

    /// <summary>The land as a battlefield. Always the same for the same county.</summary>
    private Skirmish MakeField(Province p, bool small)
    {
        var noise = new Random(p.Fips * 7 + 1); // seeded, so every game and machine gets the same field
        var patches = new List<Patch>();
        var river = !small && Infrastructure.Lines.Any(l => l.Kind == LineKind.River && Infrastructure.Walk(l.Points, 4f).Any(q => p.Contains(q)));
        var (woods, hills) = p.Terrain switch
        {
            Terrain.Mountain => (6, 4), Terrain.Plateau => (6, 3), Terrain.Ridge => (4, 3), Terrain.Rim => (4, 2), Terrain.Bottomland => (4, 0), Terrain.RiverValley => (4, 1), _ => (3, 1),
        };
        if (small) (woods, hills) = (Math.Min(woods, 4), 0);
        void Scatter(PatchKind kind, int count, float least, float most)
        {
            for (var tries = 0; count > 0 && tries < 80; tries++)
            {
                var r = least + noise.NextSingle() * (most - least);
                var at = new Vector2((noise.NextSingle() * 2 - 1) * 480, (noise.NextSingle() * 2 - 1) * 230);
                if (river && MathF.Abs(at.Y - Skirmish.RiverAt(at.X)) < r + 25) continue;
                if (patches.Any(q => Vector2.Distance(q.Center, at) < q.Radius + r + 15)) continue;
                patches.Add(new Patch(kind, at, r));
                count--;
            }
        }
        if (Factions.Any(f => StateOf(f).Capital == p)) patches.Add(new Patch(PatchKind.Ruins, new Vector2(0, -170), 105));
        else Scatter(PatchKind.Ruins, 1, 45, 60);
        if (CountyOf(p).Has(BuildingKind.Fort)) patches.Add(new Patch(PatchKind.Fort, new Vector2(150, -240), 70));
        Scatter(PatchKind.Hill, hills, 75, 115);
        Scatter(PatchKind.Woods, woods, 45, 85);
        return small ? new Skirmish(patches, river, 200) : Skirmish.Planned(patches, river);
    }

    private int WidthOf(Province p) => p.Terrain switch
    {
        Terrain.Mountain => 4, Terrain.Plateau => 5, Terrain.Ridge or Terrain.Rim => 6, Terrain.Bottomland or Terrain.RiverValley => 7, _ => 8,
    };

    private void SetBonuses(Battle b, FrontBattle front, int side)
    {
        var list = front.Bonuses[side];
        list.Clear();
        var c = CountyOf(b.Province);
        var f = b.Sides[side];
        if (side == 0)
        {
            if (Rules.Cover(b.Province.Terrain) - 1f is > 0 and var cover) list.Add(("Knows the ground", cover));
            if (c.Has(BuildingKind.Fort) && c.Owner == f) list.Add(("Fort", 0.5f));
            if (IsCapital(c)) list.Add(("Defends the capital", 0.15f));
        }
        else if (front.Width <= 5) list.Add(("Attacks uphill", -0.1f));
        if (c.Influence[f.Index] >= 50) list.Add(("Locals help", 0.1f));
        if (StateOf(f).Starving) list.Add(("Out of supplies", -0.3f));
        if (b.SideArmies[side].Sum(a => a.Power) > b.SideArmies[1 - side].Sum(a => a.Power) * 1.5f) list.Add(("Outflanks them", 0.15f));
    }

    // --- Supply lines, for battles on the map.

    /// <summary>Armies cut off from their capital weaken.</summary>
    public bool UsesSupply => Style is BattleStyle.Map or BattleStyle.Field;

    /// <summary>How well an army fights for what it carries.</summary>
    private float StrengthOf(Army a) => (UsesSupply ? 0.45f + 0.55f * a.Supply / 100f : 1f) * (StateOf(a.Faction).Starving ? 0.8f : 1f);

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
            if (!UsesSupply) { (a.Supply, a.IsCutOff) = (100, false); continue; }
            var was = a.IsCutOff;
            a.IsCutOff = SupplyLine(a) is null;
            a.Supply = Math.Clamp(a.Supply + (a.IsCutOff ? -14 : 25), 0, 100);
            if (a.IsCutOff && !was) Say($"{a.Name} is cut off from its supplies in {a.Province.Name}", a.Faction);
            if (a.Supply <= 0) for (var k = 0; k < a.Men.Length; k++) a.Men[k] *= 0.96f;
        }
    }

    /// <summary>Set up a battle at once, for trying the styles out: this faction attacks its nearest rival in the county between them.</summary>
    public void StageBattle(Faction attacker)
    {
        var rival = Factions.Where(f => f != attacker && !StateOf(f).IsOut).OrderBy(f => Vector2.Distance(f.Capital.Center, attacker.Capital.Center)).First();
        var place = attacker.Capital.Neighbors.Select(n => Map.Provinces[n]).Where(p => OwnerOf(p) is null)
            .OrderBy(p => p.Neighbors.Contains(rival.Capital.Index) ? 0 : 1).ThenBy(p => Vector2.Distance(p.Center, rival.Capital.Center)).First();
        Take(CountyOf(place), rival);
        var r = Between(attacker, rival);
        (r.Stance, r.Since, r.TruceUntil) = (Stance.War, (float)Days, 0);
        foreach (var (f, men) in new[] { (attacker, new float[] { 500, 300, 100 }), (rival, new float[] { 600, 200, 50 }) })
        {
            var army = _armies.First(a => a.Faction == f);
            men.CopyTo(army.Men, 0);
            army.SignsUp = false;
            army.Path.Clear();
            (army.Progress, army.CameFrom, army.Province) = (0, f.Capital, f == rival ? place : army.Province);
        }
        var mine = _armies.First(a => a.Faction == attacker);
        (mine.CameFrom, mine.Province, mine.ArrivedAt) = (attacker.Capital, place, _steps + 1);
    }
}
