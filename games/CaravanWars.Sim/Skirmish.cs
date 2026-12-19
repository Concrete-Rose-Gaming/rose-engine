using System.Numerics;

namespace CaravanWars.Sim;

public enum PatchKind { Woods, Ruins, Hill, Fort }

/// <summary>A round piece of ground that changes how a fight goes.</summary>
public readonly record struct Patch(PatchKind Kind, Vector2 Center, float Radius)
{
    public bool Holds(Vector2 p) => Vector2.DistanceSquared(p, Center) < Radius * Radius;
}

/// <summary>Up to a hundred or so soldiers of one kind who move and fight as one.</summary>
public sealed class Squad
{
    internal Squad(int id, int side, Army army, UnitKind kind, float men) => (Id, Side, Army, Kind, Men, StartMen) = (id, side, army, kind, men, men);

    public int Id { get; }
    /// <summary>0 holds the ground, 1 came to take it.</summary>
    public int Side { get; }
    public Army Army { get; }
    public UnitKind Kind { get; }
    public float Men { get; internal set; }
    public float StartMen { get; internal set; }
    /// <summary>0 to 100. They run when it gets low.</summary>
    public float Morale { get; internal set; } = 100;
    public Vector2 Position { get; internal set; }
    /// <summary>Radians clockwise from +y.</summary>
    public float Facing { get; internal set; }
    public Vector2 Goal { get; internal set; }
    /// <summary>The squad it was told to go after.</summary>
    public Squad? Prey { get; internal set; }
    /// <summary>The squad it is shooting at.</summary>
    public Squad? Target { get; internal set; }
    /// <summary>Its officers decide. Any order from the player ends that.</summary>
    public bool Auto { get; internal set; } = true;
    public bool IsMoving { get; internal set; }
    public bool IsRouting { get; internal set; }
    /// <summary>Left the field.</summary>
    public bool IsGone { get; internal set; }
    /// <summary>Waiting behind the field.</summary>
    public bool IsReserve { get; internal set; }
    public bool IsOnField => !IsGone && !IsReserve;
    public bool IsActive => IsOnField && !IsRouting;
    /// <summary>Its place in a planned battle's formation.</summary>
    public (int Column, int Row)? Slot { get; internal set; }
    public Bond Bonds { get; internal set; }
    /// <summary>Has come round the enemy's side.</summary>
    internal bool HasSwung;
    /// <summary>0 to 1: cover built up by staying put.</summary>
    public float DugIn { get; internal set; }
    /// <summary>Being shot at from the side or behind.</summary>
    public bool IsFlanked { get; internal set; }
    internal float Still, SinceHit = 99;
}

/// <summary>
/// A fight between squads on a field 1200 by 800 metres. Used on the campaign map at a small scale and
/// on the separate battlefield. No randomness: the same orders always give the same result.
/// </summary>
public sealed partial class Skirmish
{
    public static readonly Vector2 Half = new(600, 400);
    public const float RiverWidth = 34, MostTime = 300;
    public static readonly float[] Bridges = [-230, 190];

    private readonly List<Squad> _squads = new();
    private int _nextId;

    public Skirmish(IEnumerable<Patch>? patches = null, bool river = false, float startGap = 240)
    {
        Patches = (patches ?? []).ToArray();
        HasRiver = river;
        StartGap = startGap;
    }

    public IReadOnlyList<Squad> Squads => _squads;
    public IReadOnlyList<Patch> Patches { get; }
    public bool HasRiver { get; }
    public float StartGap { get; }
    public float Time { get; private set; }
    /// <summary>The side that holds the field, once the other has nobody left who will fight.</summary>
    public int? Winner { get; private set; }

    public static float RangeOf(UnitKind kind) => kind switch { UnitKind.Militia => 130, UnitKind.Rangers => 185, _ => 155 };
    public static float SpeedOf(UnitKind kind) => kind switch { UnitKind.Militia => 13, UnitKind.Rangers => 17, _ => 30 };
    public static float RiverAt(float x) => 36f * MathF.Sin(x / 190f);

    public float HeightAt(Vector2 p)
    {
        var h = 0f;
        foreach (var patch in Patches)
        {
            if (patch.Kind != PatchKind.Hill) continue;
            var t = Math.Clamp(1 - Vector2.Distance(p, patch.Center) / (patch.Radius * 1.5f), 0, 1);
            h += 26f * t * t * (3 - 2 * t);
        }
        // The river has cut its banks down to flat ground.
        return HasRiver ? h * Math.Clamp((MathF.Abs(p.Y - RiverAt(p.X)) - 30) / 50f, 0, 1) : h;
    }

    private bool InRiver(Vector2 p) => HasRiver && MathF.Abs(p.Y - RiverAt(p.X)) < RiverWidth / 2 && !Bridges.Any(b => MathF.Abs(p.X - b) < 20);
    private bool In(PatchKind kind, Vector2 p)
    {
        foreach (var patch in Patches) if (patch.Kind == kind && patch.Holds(p)) return true;
        return false;
    }

    /// <summary>How many times harder to hit someone here is.</summary>
    public float CoverAt(Vector2 p) => In(PatchKind.Fort, p) ? 2f : In(PatchKind.Ruins, p) ? 1.7f : In(PatchKind.Woods, p) ? 1.35f : InRiver(p) ? 0.75f : 1f;

    public float PowerOf(int side) => _squads.Where(s => s.Side == side && s.IsActive).Sum(s => s.Men * Rules.Of(s.Kind).Power);

    // --- Setting up.

    /// <summary>Put an army on the field in two lines: militia in the middle, rangers beside them, trucks on the wings.</summary>
    internal void Deploy(int side, Army army)
    {
        var made = new List<Squad>();
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var men = army.Men[(int)kind];
            if (men < 1) continue;
            var count = Math.Clamp((int)MathF.Round(men / Rules.Of(kind).Men), 1, kind == UnitKind.Militia ? 8 : 4);
            for (var i = 0; i < count; i++) made.Add(new Squad(_nextId++, side, army, kind, men / count));
        }
        // From the middle outwards.
        var sign = side == 0 ? -1 : 1;
        var before = _squads.Count(s => s.Side == side);
        var perRow = Math.Min(8, (made.Count + 1) / 2 + 1);
        for (var i = 0; i < made.Count; i++)
        {
            var slot = i + before;
            var column = slot % perRow;
            var x = ((column + 1) / 2) * (column % 2 == 0 ? 1 : -1) * 105f + (slot / perRow % 2 == 1 ? 52f : 0);
            var s = made[i];
            s.Position = s.Goal = Inside(new Vector2(x, sign * (StartGap + slot / perRow * 85f)));
            s.Facing = side == 0 ? 0 : MathF.PI;
            s.Morale = 100;
        }
        _squads.AddRange(made);
        if (Plans is not null) foreach (var s in made) Stand(s, null);
    }

    /// <summary>The army gained or lost people in some other way: recruits arriving, or deserters.</summary>
    internal void Match(int side, Army army, float[] known)
    {
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var change = army.Men[(int)kind] - known[(int)kind];
            if (MathF.Abs(change) < 0.01f) continue;
            var mine = _squads.Where(s => s.Army == army && s.Kind == kind).ToArray();
            if (change > 0)
            {
                var fresh = new Squad(_nextId++, side, army, kind, change) { Facing = side == 0 ? 0 : MathF.PI };
                fresh.Position = fresh.Goal = new Vector2((_nextId * 137 % 400) - 200, (side == 0 ? -1 : 1) * (Half.Y - 40));
                _squads.Add(fresh);
            }
            else foreach (var s in mine) s.Men *= army.Men[(int)kind] / Math.Max(0.01f, known[(int)kind]);
        }
    }

    internal void Remove(Army army) => _squads.RemoveAll(s => s.Army == army);

    internal float MenIn(Army army, UnitKind kind) => _squads.Where(s => s.Army == army && s.Kind == kind).Sum(s => s.Men);

    // --- Orders.

    /// <summary>Go there and hold. A group keeps a line across the way it is going.</summary>
    public void Order(IReadOnlyList<Squad> squads, Vector2 to)
    {
        var active = squads.Where(s => s.IsActive).ToArray();
        if (active.Length == 0) return;
        var middle = active.Aggregate(Vector2.Zero, (a, s) => a + s.Position) / active.Length;
        var ahead = to - middle;
        ahead = ahead.Length() < 1 ? new Vector2(0, active[0].Side == 0 ? 1 : -1) : Vector2.Normalize(ahead);
        var across = new Vector2(ahead.Y, -ahead.X);
        // Keep left squads on the left.
        active = active.OrderBy(s => Vector2.Dot(s.Position, across)).ThenBy(s => s.Id).ToArray();
        for (var i = 0; i < active.Length; i++)
        {
            var s = active[i];
            (s.Auto, s.Prey) = (false, null);
            s.Goal = Inside(to + across * (i - (active.Length - 1) / 2f) * 95f);
        }
    }

    public void Attack(IReadOnlyList<Squad> squads, Squad enemy)
    {
        foreach (var s in squads) if (s.IsActive && enemy.Side != s.Side) (s.Auto, s.Prey) = (false, enemy);
    }

    public void SetAuto(IEnumerable<Squad> squads, bool auto)
    {
        foreach (var s in squads) if (s.IsActive) (s.Auto, s.Prey, s.Goal) = (auto, null, s.Position);
    }

    /// <summary>Before the first shot: put a squad somewhere on its own half.</summary>
    public void Place(IReadOnlyList<Squad> squads, Vector2 to)
    {
        if (Time > 0) return;
        var auto = squads.ToDictionary(s => s, s => s.Auto);
        Order(squads, to);
        foreach (var s in squads)
        {
            var limit = StartGap * 0.6f;
            s.Goal = s.Position = s.Side == 0 ? s.Goal with { Y = Math.Min(s.Goal.Y, -limit) } : s.Goal with { Y = Math.Max(s.Goal.Y, limit) };
            s.Auto = auto[s];
        }
    }

    private static Vector2 Inside(Vector2 p) => Vector2.Clamp(p, -Half + new Vector2(25), Half - new Vector2(25));

    // --- Time.

    /// <param name="strength">How well each army fights, 1 being normal. Hungry or cut off armies fight worse.</param>
    public void Step(float seconds, Func<Army, float>? strength = null)
    {
        if (Winner is not null) return;
        if (Plans is not null) Begin();
        var thought = (int)Time;
        Time += seconds;
        if (_squads.Count > 0 && (int)Time != thought)
        {
            foreach (var s in _squads) if (s.IsActive && (s.Id + (int)Time) % 2 == 0) Decide(s);
            if (Plans is not null) Command();
            if (Winner is not null) return;
        }
        foreach (var s in _squads) if (s.IsOnField) Move(s, seconds);
        Separate();
        Shoot(seconds, strength);
        foreach (var s in _squads) if (s.IsOnField) Steady(s, seconds);

        var ready = new[] { _squads.Any(s => s.Side == 0 && (s.IsActive || s.IsReserve)), _squads.Any(s => s.Side == 1 && (s.IsActive || s.IsReserve)) };
        if (!ready[0] || !ready[1]) Winner = ready[0] ? 0 : ready[1] ? 1 : 0;
        else if (Time > MostTime) Winner = 0; // the attack has run out of steam
    }

    /// <summary>What officers do without orders.</summary>
    private void Decide(Squad s)
    {
        if (s.Prey is { IsActive: false }) (s.Prey, s.Goal) = (null, s.Position);
        if (s.Prey is { } chosen)
        {
            Approach(s, chosen);
            return;
        }
        if (!s.Auto) return;
        if (Plans is not null)
        {
            Follow(s, Plans[s.Side]);
            return;
        }
        var enemies = _squads.Where(e => e.Side != s.Side && e.IsActive).ToArray();
        if (enemies.Length == 0) return;
        if (s.Morale < 38 && s.SinceHit < 3)
        {
            // Pull back out of the fire before they break.
            s.Goal = Inside(s.Position + new Vector2(0, s.Side == 0 ? -110 : 110));
            return;
        }
        var near = enemies.Min(e => Vector2.Distance(e.Position, s.Position));
        var bold = s.Side == 1 || PowerOf(s.Side) > PowerOf(1 - s.Side) * 1.35f;
        if (!bold && s.Kind != UnitKind.Trucks) return; // hold the line
        if (!bold && near > 300) return;
        var prey = enemies.OrderBy(e => Vector2.Distance(e.Position, s.Position) + _squads.Count(f => f != s && f.Side == s.Side && f.Target == e) * 45f).ThenBy(e => e.Id).First();
        if (s.Kind == UnitKind.Trucks)
        {
            // Drive round the side and shoot from there.
            var side = s.Position.X >= prey.Position.X ? 1 : -1;
            var forward = Direction(prey.Facing);
            s.Goal = Inside(prey.Position + new Vector2(side * RangeOf(s.Kind) * 0.75f, 0) - forward * 50f);
        }
        else Approach(s, prey);
    }

    private static void Approach(Squad s, Squad prey)
    {
        var away = s.Position - prey.Position;
        var range = RangeOf(s.Kind);
        if (away.Length() <= range * 0.85f) s.Goal = s.Position;
        else s.Goal = Inside(prey.Position + Vector2.Normalize(away) * range * 0.75f);
    }

    private static Vector2 Direction(float facing) => new(MathF.Sin(facing), MathF.Cos(facing));

    private void Move(Squad s, float seconds)
    {
        if (s.IsRouting)
        {
            s.Goal = s.Position with { Y = s.Side == 0 ? -Half.Y - 60 : Half.Y + 60 };
            if (MathF.Abs(s.Position.Y) >= Half.Y) { s.IsGone = true; return; }
        }
        var goal = s.Goal;
        if (HasRiver && s.Position.Y - RiverAt(s.Position.X) is var here && goal.Y - RiverAt(goal.X) is var there && here * there < 0)
        {
            // Make for the nearest bridge.
            var bridge = Bridges.MinBy(b => MathF.Abs(b - s.Position.X) + MathF.Abs(b - goal.X));
            var bank = new Vector2(bridge, RiverAt(bridge) + MathF.Sign(here) * 30f);
            if (MathF.Abs(here) > 34f || MathF.Abs(s.Position.X - bridge) > 14f) goal = Vector2.Distance(s.Position, bank) > 10 ? bank : new Vector2(bridge, RiverAt(bridge) - MathF.Sign(here) * 40f);
            else goal = new Vector2(bridge, RiverAt(bridge) - MathF.Sign(here) * 40f);
        }
        var way = goal - s.Position;
        var distance = way.Length();
        s.IsMoving = distance > 4f;
        if (!s.IsMoving)
        {
            s.Still += seconds;
            s.DugIn = s.Kind == UnitKind.Trucks ? 0 : Math.Clamp((s.Still - 4f) / 10f, 0, 1);
            return;
        }
        (s.Still, s.DugIn) = (0, 0);
        var speed = SpeedOf(s.Kind) * (s.IsRouting ? 1.5f : 1f);
        if (!s.IsRouting && Plans?[s.Side] == BattlePlan.Assault) speed *= 1.5f;
        if (InRiver(s.Position)) speed *= 0.35f;
        else if (In(PatchKind.Woods, s.Position)) speed *= s.Kind == UnitKind.Trucks ? 0.45f : 0.75f;
        s.Position += way / distance * Math.Min(distance, speed * seconds);
        Turn(s, MathF.Atan2(way.X, way.Y), seconds);
    }

    private static void Turn(Squad s, float to, float seconds)
    {
        var off = MathF.IEEERemainder(to - s.Facing, MathF.Tau);
        var most = (s.Kind == UnitKind.Trucks ? 2.2f : 1.4f) * seconds;
        s.Facing = MathF.IEEERemainder(s.Facing + Math.Clamp(off, -most, most), MathF.Tau);
    }

    private void Separate()
    {
        for (var i = 0; i < _squads.Count; i++)
            for (var j = i + 1; j < _squads.Count; j++)
            {
                var (a, b) = (_squads[i], _squads[j]);
                if (!a.IsActive || !b.IsActive) continue;
                var room = a.Side == b.Side ? 62f : 72f;
                var apart = a.Position - b.Position;
                var d = apart.Length();
                if (d >= room) continue;
                var push = (d < 0.01f ? new Vector2(1, 0) : apart / d) * (room - d) * 0.08f;
                a.Position = Inside(a.Position + push);
                b.Position = Inside(b.Position - push);
                // Squads that stand still settle where they were pushed instead of shoving back.
                if (!a.IsMoving) a.Goal = a.Position;
                if (!b.IsMoving) b.Goal = b.Position;
            }
    }

    private void Shoot(float seconds, Func<Army, float>? strength)
    {
        foreach (var s in _squads)
        {
            s.IsFlanked = false;
            s.SinceHit += seconds;
        }
        var hits = new float[_squads.Count];
        var shock = new float[_squads.Count];
        foreach (var s in _squads)
        {
            s.Target = null;
            if (!s.IsActive) continue;
            var range = RangeFor(s);
            Squad? best = null;
            var bestScore = float.MaxValue;
            foreach (var e in _squads)
            {
                if (e.Side == s.Side || !e.IsOnField) continue;
                var d = Vector2.Distance(e.Position, s.Position);
                if (d > range) continue;
                var score = d + (e == s.Prey ? -1000 : 0) + (e.IsRouting ? 400 : 0);
                if (score < bestScore) (best, bestScore) = (e, score);
            }
            if (best is null) continue;
            // On foot they stop to shoot; trucks shoot on the move.
            if (s.IsMoving && s.Kind != UnitKind.Trucks)
            {
                var passing = Plans is not null && (Plans[s.Side] == BattlePlan.Assault || (Swings(s, Plans[s.Side]) is not null && !s.HasSwung));
                if (s.Auto && s.Morale >= 38 && (!passing || bestScore < 75)) s.Goal = s.Position;
                continue;
            }
            var to = best.Position - s.Position;
            var bearing = MathF.Atan2(to.X, to.Y);
            if (!s.IsMoving) Turn(s, bearing, seconds);
            if (s.Kind != UnitKind.Trucks && MathF.Abs(MathF.IEEERemainder(bearing - s.Facing, MathF.Tau)) > 0.7f) continue;
            s.Target = best;

            var from = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(-to.X, -to.Y) - best.Facing, MathF.Tau));
            var flank = best.IsRouting ? 1.2f : from > 2.2f ? 2f : from > 1.15f ? 1.5f : 1f;
            var cover = CoverAt(best.Position) * (flank == 1f ? 1f + (Plans?[best.Side] == BattlePlan.Hold ? 1.1f : 0.5f) * best.DugIn : 1f) * PlanCover(best);
            var power = s.Men * Rules.Of(s.Kind).Power * 0.0105f * (strength?.Invoke(s.Army) ?? 1f) * (s.IsMoving ? 0.6f : 1f) * (0.55f + 0.45f * s.Morale / 100f) * PlanPower(s);
            var i = _squads.IndexOf(best);
            var lost = power * flank / cover / Rules.Of(best.Kind).Power * seconds;
            hits[i] += lost;
            shock[i] += lost / best.StartMen * 100f * (flank == 1f ? 1.25f : flank * 1.5f) * (Plans?[best.Side] == BattlePlan.Assault ? 1.15f : 1f);
            if (flank > 1.3f) best.IsFlanked = true;
        }
        for (var i = 0; i < _squads.Count; i++)
        {
            var s = _squads[i];
            if (hits[i] <= 0) continue;
            s.SinceHit = 0;
            s.Men -= Math.Min(s.Men, hits[i]);
            s.Morale -= shock[i];
        }
    }

    private void Steady(Squad s, float seconds)
    {
        if (s.Men < 5)
        {
            s.IsGone = true;
            return;
        }
        if (s.SinceHit > 4) s.Morale = Math.Min(40 + 60 * s.Men / s.StartMen, s.Morale + 2f * seconds);
        if (!s.IsRouting && s.Morale < 15)
        {
            (s.IsRouting, s.Prey) = (true, null);
            // Seeing friends run is frightening.
            foreach (var f in _squads) if (f != s && f.Side == s.Side && f.IsActive && Vector2.Distance(f.Position, s.Position) < 170) f.Morale -= 9;
        }
        else if (s.IsRouting && s.SinceHit > 6 && s.Morale > 35) (s.IsRouting, s.Goal) = (false, s.Position);
    }
}
