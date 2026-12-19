using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>How battles are fought. Quick is a plain sum, for simulations that do not care how.</summary>
public enum BattleStyle
{
    Quick,
    /// <summary>Squads fight on the map. The world waits while the player plans, and armies need supply lines.</summary>
    Map,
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
    public required Skirmish Skirmish { get; init; }
    /// <summary>The way side 1 came from, as a direction on the map.</summary>
    public Vector2 From { get; init; }
    public int? Winner => Skirmish.Winner;
    /// <summary>How it ended, in a sentence.</summary>
    public string? Outcome { get; internal set; }

    /// <summary>Kilometres on the map for each metre of the field: battles are drawn large enough to see.</summary>
    public const float Scale = 0.047f;

    public Vector2 ToMap(Vector2 field) => Province.Center + (new Vector2(From.Y, -From.X) * field.X + From * field.Y) * Scale;
    public static Vector2 ToField(Vector2 map, Vector2 center, Vector2 from)
    {
        var d = (map - center) / Scale;
        return new Vector2(d.X * from.Y - d.Y * from.X, Vector2.Dot(d, from));
    }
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
    /// <summary>A battle waiting for the player to set up. The world stands still until it begins.</summary>
    public Battle? Planning => _battles.Find(b => !b.Skirmish.HasBegun);

    private void Fight(float days)
    {
        if (Style == BattleStyle.Quick)
        {
            QuickFight(days);
            return;
        }
        foreach (var army in _armies.Where(a => a.IsPresent).ToArray())
        {
            if (!EnemiesAt(army.Province, army.Faction).Any()) army.IsFighting = false;
            else if (!army.IsFighting) Join(army);
        }
        if (Planning is not null) return;
        foreach (var b in _battles.ToArray())
        {
            Muster(b);
            b.Skirmish.Step(days * FightSeconds, StrengthOf);
            Report(b);
            if (b.Winner is { } winner) End(b, winner);
        }
    }

    /// <summary>An army meets an enemy: join the battle there, or start one.</summary>
    private void Join(Army army)
    {
        var b = _battles.Find(x => x.Province == army.Province);
        var isNew = b is null;
        if (b is null)
        {
            var enemies = EnemiesAt(army.Province, army.Faction).ToArray();
            // Whoever owns the land defends it. On free land it is whoever was there first.
            var county = CountyOf(army.Province);
            var all = enemies.Append(army).OrderBy(a => a.Faction == county.Owner ? 0 : county.Owner is { } o && AtWar(a.Faction, o) ? 2 : 1).ThenBy(a => a.ArrivedAt).ThenBy(a => a.Id).ToArray();
            var home = all[0];
            var guest = all.First(a => AtWar(a.Faction, home.Faction));
            var from = guest.CameFrom is { } p ? Vector2.Normalize(p.Center - army.Province.Center) : new Vector2(0, 1);
            b = new Battle { Province = army.Province, StartDay = (float)Days, From = from, Skirmish = MakeField(army.Province, from) };
            (b.Sides[0], b.Sides[1]) = (home.Faction, guest.Faction);
            _battles.Add(b);
            Say($"Battle in {army.Province.Name}: {home.Faction.Name} against {guest.Faction.Name}", home.Faction, guest.Faction);
        }
        Muster(b);
        var mine = Player is { } me ? b.SideOf(me) : -1;
        if (mine >= 0) b.Skirmish.AutoReserves[mine] = false;
        if (!isNew) return; // newcomers wait in reserve
        for (var side = 0; side < 2; side++) b.Skirmish.ChoosePlan(side, army.Province.Fips + (int)Days);
        if (mine < 0) b.Skirmish.Begin();
    }

    /// <summary>Bring the battle in line with which armies are here and how many they are.</summary>
    private void Muster(Battle b)
    {
        foreach (var side in b.SideArmies)
            foreach (var gone in side.Where(a => !_armies.Contains(a) || a.Province != b.Province || !a.IsPresent).ToArray())
            {
                side.Remove(gone);
                b.Known.Remove(gone);
                b.Skirmish.Remove(gone);
                gone.IsFighting = false;
            }
        foreach (var a in _armies)
        {
            if (a.Province != b.Province || !a.IsPresent) continue;
            if (b.Known.TryGetValue(a, out var known))
            {
                var at = b.SideArmies[0].Contains(a) ? 0 : 1;
                b.Skirmish.Match(at, a, known);
            }
            else
            {
                var side = AtWar(a.Faction, b.Sides[0]) ? 1 : AtWar(a.Faction, b.Sides[1]) ? 0 : -1;
                if (side < 0) continue;
                b.SideArmies[side].Add(a);
                b.StartMen[side] += a.Troops;
                b.Skirmish.Deploy(side, a);
                (a.IsFighting, a.PowerAtStart) = (true, a.Power);
            }
            b.Known[a] = (float[])a.Men.Clone();
        }
    }

    private void Report(Battle b)
    {
        foreach (var side in b.SideArmies)
            foreach (var a in side)
            {
                foreach (var kind in Enum.GetValues<UnitKind>()) a.Men[(int)kind] = b.Skirmish.MenIn(a, kind);
                b.Known[a] = (float[])a.Men.Clone();
            }
    }

    private void End(Battle b, int winner)
    {
        _battles.Remove(b);
        var how = b.Skirmish.FellBack is { } gave ? $"{b.Sides[gave].Name} falls back from {b.Province.Name}" : $"{b.Sides[winner].Name} wins the battle in {b.Province.Name}";
        b.Outcome = $"{how}. Lost: {b.Sides[0].Name} {Math.Max(0, b.StartMen[0] - b.MenOf(0)):0}, {b.Sides[1].Name} {Math.Max(0, b.StartMen[1] - b.MenOf(1)):0}";
        Say(b.Outcome, b.Sides[0], b.Sides[1]);
        foreach (var a in b.SideArmies.SelectMany(s => s)) a.IsFighting = false;
        foreach (var a in b.SideArmies[1 - winner].ToArray())
            if (!_armies.Contains(a)) continue;
            else if (a.Troops < 20) Destroy(a);
            else Retreat(a);
    }

    // --- What the player decides.

    /// <summary>The plan is set: let time run again.</summary>
    public void Begin(Battle b) => b.Skirmish.Begin();

    /// <summary>Skip to the end, with officers sending the reserves.</summary>
    public void Settle(Battle b)
    {
        var s = b.Skirmish;
        s.Begin();
        s.AutoReserves[0] = s.AutoReserves[1] = true;
        while (s.Winner is null) s.Step(0.1f, StrengthOf);
        Report(b);
        End(b, s.Winner.Value);
    }

    /// <summary>Call the army back. Before the fight it is free; after that it costs some of those under fire.</summary>
    public void FallBack(Battle b, int side)
    {
        if (b.Skirmish.HasBegun) b.Skirmish.Concede(side);
        Report(b);
        End(b, 1 - side);
    }

    /// <summary>The land as a battlefield: the rivers and roads that are there, and woods and ruins that are always the same for a county.</summary>
    private Skirmish MakeField(Province p, Vector2 from)
    {
        IEnumerable<Vector2[]> Across(LineKind kind)
        {
            foreach (var line in Infrastructure.Lines)
            {
                if (line.Kind != kind) continue;
                var piece = new List<Vector2>();
                foreach (var q in Infrastructure.Walk(line.Points, 2f))
                {
                    var at = Battle.ToField(q, p.Center, from);
                    if (MathF.Abs(at.X) < Skirmish.Half.X + 80 && MathF.Abs(at.Y) < Skirmish.Half.Y + 80) piece.Add(at);
                    else if (piece.Count > 1) { yield return piece.ToArray(); piece = new(); }
                    else piece.Clear();
                }
                if (piece.Count > 1) yield return piece.ToArray();
            }
        }
        var noise = new Random(p.Fips * 7 + 1); // seeded, so every game and machine gets the same field
        var patches = new List<Patch>();
        var city = Factions.Any(f => StateOf(f).Capital == p);
        if (CountyOf(p).Has(BuildingKind.Fort)) patches.Add(new Patch(PatchKind.Fort, new Vector2(0, -Skirmish.StartGap - 20), 75));
        void Scatter(PatchKind kind, int count, float least, float most)
        {
            for (var tries = 0; count > 0 && tries < 80; tries++)
            {
                var radius = least + noise.NextSingle() * (most - least);
                var at = new Vector2((noise.NextSingle() * 2 - 1) * 480, (noise.NextSingle() * 2 - 1) * 260);
                var (min, max) = Skirmish.CityBounds;
                if (city && at.X > min.X - radius - 25 && at.X < max.X + radius + 25 && at.Y > min.Y - radius && at.Y < max.Y + radius) continue;
                if (patches.Any(q => Vector2.Distance(q.Center, at) < q.Radius + radius + 15)) continue;
                patches.Add(new Patch(kind, at, radius));
                count--;
            }
        }
        Scatter(PatchKind.Ruins, 1, 45, 60);
        Scatter(PatchKind.Woods, p.Terrain switch { Terrain.Mountain or Terrain.Plateau => 6, Terrain.Plain or Terrain.Basin => 3, _ => 4 }, 45, 80);
        var field = new Skirmish(patches, Across(LineKind.River), Across(LineKind.Interstate), 1 + (Rules.Cover(p.Terrain) - 1) * 0.4f);
        return city ? field.WithCity() : field;
    }

    // --- Supply lines, for battles on the map.

    /// <summary>Armies cut off from their capital weaken.</summary>
    public bool UsesSupply => Style == BattleStyle.Map;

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

    /// <summary>Set up a battle at once, for trying the styles out: this faction attacks its nearest rival in the county between them, or in its city.</summary>
    public void StageBattle(Faction attacker, bool inCity = false)
    {
        var rival = Factions.Where(f => f != attacker && !StateOf(f).IsOut).OrderBy(f => Vector2.Distance(f.Capital.Center, attacker.Capital.Center)).First();
        var place = inCity ? rival.Capital : attacker.Capital.Neighbors.Select(n => Map.Provinces[n]).Where(p => OwnerOf(p) is null)
            .OrderBy(p => p.Neighbors.Contains(rival.Capital.Index) ? 0 : 1).ThenBy(p => Vector2.Distance(p.Center, rival.Capital.Center)).First();
        if (!inCity) Take(CountyOf(place), rival);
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
