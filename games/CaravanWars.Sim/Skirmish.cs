using System.Numerics;

namespace CaravanWars.Sim;

public enum PatchKind { Woods, Ruins, Fort }

/// <summary>A round piece of ground that changes how a fight goes.</summary>
public readonly record struct Patch(PatchKind Kind, Vector2 Center, float Radius)
{
    public bool Holds(Vector2 p) => Vector2.DistanceSquared(p, Center) < Radius * Radius;
}

/// <summary>Twenty or so soldiers of one kind, or a few vehicles, who go for the same thing.</summary>
public sealed class Squad
{
    internal Squad(int id, int side, Army army, UnitKind kind, float men) => (Id, Side, Army, Kind, Men, StartMen) = (id, side, army, kind, men, men);

    public int Id { get; }
    /// <summary>0 holds the ground, 1 came to take it.</summary>
    public int Side { get; }
    public Army Army { get; }
    public UnitKind Kind { get; }
    public bool IsVehicle => Rules.Of(Kind).IsVehicle;
    public bool Flies => Rules.Of(Kind).Flies;
    /// <summary>Which way round the enemy an aircraft goes.</summary>
    internal int Hand => Id % 2 == 0 ? 1 : -1;
    public float Men { get; internal set; }
    public float StartMen { get; internal set; }
    /// <summary>0 to 100. They run when it gets low.</summary>
    public float Morale { get; internal set; } = 100;
    /// <summary>1 normally; less while its side's heart is not in the fight. Its morale never climbs above this share.</summary>
    public float Spirit { get; internal set; } = 1;
    public Vector2 Position { get; internal set; }
    /// <summary>Radians clockwise from +y.</summary>
    public float Facing { get; internal set; }
    public Vector2 Goal { get; internal set; }
    /// <summary>The squad it is shooting at.</summary>
    public Squad? Target { get; internal set; }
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
    internal float Still, SinceHit = 99, SinceFired = 99, AmbushUntil = -1;
    /// <summary>Waiting in the woods, unseen.</summary>
    public bool IsHidden { get; internal set; }
    /// <summary>Has just opened fire from hiding.</summary>
    public bool IsAmbushing { get; internal set; }
    /// <summary>Which of the town's blocks it holds, or -1, and where in it.</summary>
    public int Block { get; internal set; } = -1;
    public int Spot { get; internal set; }
    internal readonly Route Route = new();
    internal readonly List<Soldier> People = new();
    /// <summary>Everyone who is or was in it, the dead where they fell.</summary>
    public IReadOnlyList<Soldier> Soldiers => People;
    public IEnumerable<Soldier> Living => People.Where(m => !m.IsDead);
    /// <summary>The share that has someone in its sights.</summary>
    public float Firing { get; internal set; }
    /// <summary>How far people are from their places on average, and how long nobody could see whom the squad is after.</summary>
    internal float Lag, Blind, PostAge;
    internal Vector2 PostsFor;
}

/// <summary>
/// A fight between squads on a field of 1200 by 800 metres, or twice that in a capital, laid over the county it happens in. Rivers and
/// roads are the ones on the map. No randomness: the same plans always give the same result.
/// </summary>
public sealed partial class Skirmish
{
    public FieldSize Field { get; private set; } = FieldSize.Normal;
    private Vector2 Half => Field.Half;
    public const float RiverWidth = 50, RoadWidth = 40;
    public float MostTime => 300 * Field.Pace;
    /// <summary>After this long without a shot the attack has failed: neither side means to move.</summary>
    public float MostQuiet => 60 * Field.Pace;

    private readonly List<Squad> _squads = new();
    private readonly float _homeCover;
    private int _nextId;
    private float _lastShot;
    private int _steps, _free;

    /// <param name="homeCover">How much the lie of the land helps whoever defends it, 1 being not at all.</param>
    public Skirmish(IEnumerable<Patch>? patches = null, IEnumerable<Vector2[]>? rivers = null, IEnumerable<Vector2[]>? roads = null, float homeCover = 1)
    {
        Patches = (patches ?? []).ToArray();
        Rivers = (rivers ?? []).ToArray();
        Roads = (roads ?? []).ToArray();
        _homeCover = homeCover;
    }

    public IReadOnlyList<Squad> Squads => _squads;
    public IReadOnlyList<Patch> Patches { get; }
    /// <summary>In field metres.</summary>
    public IReadOnlyList<Vector2[]> Rivers { get; private set; }
    public IReadOnlyList<Vector2[]> Roads { get; private set; }
    public float Time { get; private set; }
    /// <summary>The side that holds the field, once the other has nobody left who will fight.</summary>
    public int? Winner { get; private set; }

    public static float RangeOf(UnitKind kind) => Rules.Of(kind).Range;
    public static float SpeedOf(UnitKind kind) => Rules.Of(kind).Pace;
    private static bool Near(IReadOnlyList<Vector2[]> lines, Vector2 p, float distance)
    {
        foreach (var line in lines)
            for (var i = 1; i < line.Length; i++)
            {
                var along = line[i] - line[i - 1];
                var t = Math.Clamp(Vector2.Dot(p - line[i - 1], along) / Math.Max(0.01f, along.LengthSquared()), 0, 1);
                if (Vector2.DistanceSquared(p, line[i - 1] + along * t) < distance * distance) return true;
            }
        return false;
    }

    public bool OnRoad(Vector2 p, float margin = 0) => Near(Roads, p, RoadWidth / 2 + margin);
    /// <summary>Wading: slow, and nowhere to hide. Roads cross rivers on bridges.</summary>
    public bool InRiver(Vector2 p) => Near(Rivers, p, RiverWidth / 2) && !OnRoad(p) && !Near(Lanes, p, LaneWidth);

    private bool In(PatchKind kind, Vector2 p)
    {
        foreach (var patch in Patches) if (patch.Kind == kind && patch.Holds(p)) return true;
        return false;
    }

    /// <summary>How many times harder to hit someone here is.</summary>
    public float CoverAt(Vector2 p) => In(PatchKind.Ruins, p) ? 1.7f : InCity(p) ? 1.25f : In(PatchKind.Woods, p) ? 1.35f : InRiver(p) ? 0.75f : 1f;

    public float PowerOf(int side) => _squads.Where(s => s.Side == side && s.IsActive).Sum(s => s.Men * Rules.Of(s.Kind).Power);

    /// <summary>Everyone who can still fight, the reserves included.</summary>
    private float PowerLeft(int side) => _squads.Where(s => s.Side == side && (s.IsActive || s.IsReserve)).Sum(s => s.Men * Rules.Of(s.Kind).Power);

    // --- Setting up.

    /// <summary>Put an army on the field in reserve, split into squads.</summary>
    internal void Deploy(int side, Army army)
    {
        foreach (var kind in Enum.GetValues<UnitKind>()) if (army.Men[(int)kind] >= 1) Add(side, army, kind, army.Men[(int)kind]);
    }

    private void Add(int side, Army army, UnitKind kind, float men)
    {
        var count = Math.Clamp((int)MathF.Round(men / Rules.Of(kind).Men), 1, Rules.Of(kind).MostSquads);
        for (var i = 0; i < count; i++)
        {
            var s = new Squad(_nextId++, side, army, kind, men / count);
            _squads.Add(s);
            Count(s);
            Stand(s, null); // they wait until someone puts them in the line
        }
        if (HasBegun) _startPower[side] += men * Rules.Of(kind).Power; // a bigger army can take more before it has had enough
    }

    /// <summary>The army gained or lost people in some other way: recruits arriving, or deserters.</summary>
    internal void Match(int side, Army army, float[] known)
    {
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var change = army.Men[(int)kind] - known[(int)kind];
            if (MathF.Abs(change) < 0.01f) continue;
            var mine = _squads.Where(s => s.Army == army && s.Kind == kind).ToArray();
            if (change > 0) Add(side, army, kind, change);
            else foreach (var s in mine)
            {
                s.Men *= army.Men[(int)kind] / Math.Max(0.01f, known[(int)kind]);
                Count(s);
            }
        }
    }

    internal void Remove(Army army)
    {
        if (HasBegun) foreach (var s in _squads) if (s.Army == army) _startPower[s.Side] -= s.Men * Rules.Of(s.Kind).Power;
        _squads.RemoveAll(s => s.Army == army);
    }

    internal float MenIn(Army army, UnitKind kind) => _squads.Where(s => s.Army == army && s.Kind == kind).Sum(s => s.Men);

    private Vector2 Inside(Vector2 p) => Vector2.Clamp(p, -Half + new Vector2(25), Half - new Vector2(25));

    // --- Time.

    /// <param name="strength">How well each army fights, 1 being normal. Hungry or cut off armies fight worse.</param>
    public void Step(float seconds, Func<Army, float>? strength = null)
    {
        if (Winner is not null || !HasBegun) return;
        var thought = (int)Time;
        _steps++;
        Time += seconds;
        _free = -1_000; // squads never wait for a way
        if (_squads.Count > 0 && (int)Time != thought)
        {
            Hide();
            foreach (var s in _squads) if (s.IsActive && (s.Id + (int)Time) % 2 == 0) { CarryOut(s, Plans[s.Side]); TakeCover(s); }
            Command();
            if (Winner is not null) return;
        }
        foreach (var s in _squads) if (s.IsOnField) Move(s, seconds);
        Separate();
        MoveSoldiers(seconds);
        Shoot(seconds, strength);
        foreach (var s in _squads) if (s.IsOnField) Steady(s, seconds);

        var ready = new[] { _squads.Any(s => s.Side == 0 && (s.IsActive || s.IsReserve)), _squads.Any(s => s.Side == 1 && (s.IsActive || s.IsReserve)) };
        if (!ready[0] || !ready[1]) Winner = ready[0] ? 0 : ready[1] ? 1 : 0;
        else if (Time > MostTime * (PowerLeft(1) > PowerLeft(0) * Rules.ClearlyStronger ? 2 : 1)) Winner = 0; // the attack has run out of steam
        else if (Time - _lastShot > MostQuiet) (Winner, FellBack) = (0, 1);
    }

    private void Move(Squad s, float seconds)
    {
        if (s.IsRouting)
        {
            s.Goal = s.Position with { Y = s.Side == 0 ? -Half.Y - 60 : Half.Y + 60 };
            if (MathF.Abs(s.Position.Y) >= Half.Y) { s.IsGone = true; return; }
        }
        var goal = s.Goal;
        if (s.Block >= 0)
        {
            if (Vector2.Distance(s.Goal, s.Position) < 12 && !s.IsRouting) goal = s.Position;
            else LeaveBlock(s);
        }
        if (s.Block < 0 && !s.Flies) goal = IsCity ? Follow(s.Route, s.Position, goal, ref _free) ?? s.Position : IsInfantry(s) ? goal : ByRoad(s.Position, goal);
        s.Route.Age += seconds;
        var way = goal - s.Position;
        var distance = way.Length();
        s.IsMoving = distance > 4f;
        if (!s.IsMoving && Rules.Of(s.Kind).Circles)
        {
            // It has nowhere to go, but it cannot stop: round the field until there is.
            s.Goal = Inside(Spin(s.Position.LengthSquared() < 2500 ? new Vector2(0, 160) : s.Position, 0.8f * s.Hand));
            s.IsMoving = true;
            return;
        }
        if (!s.IsMoving)
        {
            s.Still += seconds;
            s.DugIn = s.IsVehicle ? 0 : Math.Clamp((s.Still - 4f) / 10f, 0, 1);
            return;
        }
        (s.Still, s.DugIn) = (0, 0);
        // Nobody is left behind.
        var speed = SpeedHere(s, s.Position) * HasteOf(s) * Math.Clamp(1.5f - s.Lag / 30f, 0.15f, 1);
        s.Position += way / distance * Math.Min(distance, speed * seconds);
        if (IsCity && !s.Flies) s.Position = OutOfWalls(s.Position, 3);
        Turn(s, MathF.Atan2(way.X, way.Y), seconds);
    }

    private float HasteOf(Squad s) => s.IsRouting || Plans[s.Side] == BattlePlan.Assault ? 1.5f : 1f;

    private static void Turn(Squad s, float to, float seconds)
    {
        var off = MathF.IEEERemainder(to - s.Facing, MathF.Tau);
        var most = (s.IsVehicle ? 2.2f : 1.4f) * seconds;
        s.Facing = MathF.IEEERemainder(s.Facing + Math.Clamp(off, -most, most), MathF.Tau);
    }

    private void Separate()
    {
        for (var i = 0; i < _squads.Count; i++)
            for (var j = i + 1; j < _squads.Count; j++)
            {
                var (a, b) = (_squads[i], _squads[j]);
                if (!a.IsActive || !b.IsActive || a.Block >= 0 || b.Block >= 0 || a.Flies != b.Flies) continue;
                var room = a.Side == b.Side ? 62f : 72f;
                var apart = a.Position - b.Position;
                var d = apart.Length();
                if (d >= room) continue;
                var push = (d < 0.01f ? new Vector2(1, 0) : apart / d) * (room - d) * 0.08f;
                a.Position = a.Flies ? Inside(a.Position + push) : OutOfWalls(Inside(a.Position + push));
                b.Position = b.Flies ? Inside(b.Position - push) : OutOfWalls(Inside(b.Position - push));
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
            s.SinceFired += seconds;
            s.IsAmbushing = s.AmbushUntil > Time;
            s.Firing = 0;
            foreach (var m in s.People) m.AimedAt = 0;
        }
        var hits = new float[_squads.Count];
        var shock = new float[_squads.Count];
        var spent = new float[_squads.Count];
        foreach (var s in _squads)
        {
            s.Target = null;
            if (!s.IsActive || Rules.Of(s.Kind).Spots) { LowerGuns(s); continue; } // scouts carry nothing to shoot with
            var hidden = s.IsHidden;
            var range = RangeFor(s) * (hidden ? 0.75f : 1f); // let them come close first
            Squad? best = null;
            var bestScore = float.MaxValue;
            foreach (var e in _squads)
            {
                if (e.Side == s.Side || !e.IsOnField || e.IsHidden) continue;
                var d = IsCity ? Gap(s, e) : Vector2.Distance(e.Position, s.Position);
                if (d > range || !Sees(s, e)) continue;
                var score = d + (e.IsRouting ? 400 : 0);
                if (score < bestScore) (best, bestScore) = (e, score);
            }
            if (best is null) { LowerGuns(s); s.Blind = 0; continue; }
            // On foot they stop to shoot; trucks shoot on the move.
            if (s.IsMoving && !s.IsVehicle)
            {
                var passing = Plans[s.Side] == BattlePlan.Assault || (Swings(s, Plans[s.Side]) is not null && !s.HasSwung);
                // Unless nobody could see anything from where they stopped.
                if (s.Morale >= 38 && (!passing || bestScore < 75) && s.Blind <= 0) s.Goal = s.Position;
                s.Blind = Math.Max(0, s.Blind - seconds);
                LowerGuns(s);
                continue;
            }
            var to = best.Position - s.Position;
            var bearing = MathF.Atan2(to.X, to.Y);
            if (!s.IsMoving) Turn(s, bearing, seconds);
            if (!s.IsVehicle && s.Block < 0 && MathF.Abs(MathF.IEEERemainder(bearing - s.Facing, MathF.Tau)) > 0.7f) continue;
            s.Target = best;
            s.Firing = TakeAim(s, best, range);
            if (s.Firing == 0)
            {
                s.Blind = Math.Min(4, s.Blind + seconds);
                continue;
            }
            s.Blind = 0;
            s.SinceFired = 0;
            _lastShot = Time;
            if (hidden) (s.AmbushUntil, s.IsAmbushing) = (Time + 6, true);

            var from = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(-to.X, -to.Y) - best.Facing, MathF.Tau));
            var flank = best.Flies ? 1f : best.IsRouting ? 1.2f : best.Block >= 0 ? 1f : from > 2.2f ? 2f : from > 1.15f ? 1.5f : 1f;
            // Walls stop most of it, until someone is at the door.
            var plunges = Rules.Of(s.Kind).Plunges;
            var walls = plunges ? 1f : best.Flies ? s.IsVehicle ? 1f : Rules.AirCover : best.Block < 0 ? CoverAt(best.Position) * RunningCover(best) : Gap(s, best) < (Plans[s.Side] == BattlePlan.Assault ? StormDistance * 1.5f : StormDistance) ? 1.1f : 1.1f + 0.8f * best.Living.Count(m => m.IsIndoors) / Math.Max(1, best.Living.Count());
            var cover = plunges ? PlanCover(best) : walls * (flank == 1f ? 1f + (Plans[best.Side] == BattlePlan.Hold ? 1.1f : 0.5f) * best.DugIn * Rules.Of(best.Kind).Digs : 1f) * PlanCover(best) * (best.Side == 0 ? _homeCover : 1f);
            var power = s.Men * Math.Min(1, s.Firing * 1.15f) * Rules.Of(s.Kind).Power * 0.0105f * (strength?.Invoke(s.Army) ?? 1f) * (s.IsMoving ? 0.6f : 1f) * (0.55f + 0.45f * s.Morale / 100f) * PlanPower(s) * (s.IsAmbushing ? Rules.Of(s.Kind).Woodsman ? 2.4f : 1.9f : 1f);
            var i = _squads.IndexOf(best);
            var lost = power * flank / cover / Rules.Of(best.Kind).Toughness * seconds;
            // A suicide drone strikes once.
            if (Rules.Of(s.Kind).Expends) spent[_squads.IndexOf(s)] += s.Men * Math.Min(1, s.Firing) * Rules.DroneDives * seconds;
            hits[i] += lost;
            shock[i] += lost / best.StartMen * 100f * (flank == 1f ? 1.25f : flank * 1.5f) * (Plans[best.Side] == BattlePlan.Assault ? 1.15f : 1f) * (s.IsAmbushing ? 1.4f : 1f) * (best.Block >= 0 ? 0.8f : 1f) * Rules.Of(best.Kind).Nerve;
            if (flank > 1.3f) best.IsFlanked = true;
        }
        for (var i = 0; i < _squads.Count; i++)
        {
            var s = _squads[i];
            if (spent[i] > 0)
            {
                s.Men -= Math.Min(s.Men, spent[i]);
                Count(s);
            }
            if (hits[i] <= 0) continue;
            s.SinceHit = 0;
            s.Men -= Math.Min(s.Men, hits[i]);
            Count(s);
            s.Morale -= shock[i];
        }
    }

    private static void LowerGuns(Squad s)
    {
        foreach (var m in s.People) m.Aim = null;
    }

    private void Steady(Squad s, float seconds)
    {
        if (s.Men < Rules.Of(s.Kind).Crew * 0.9f)
        {
            s.IsGone = true;
            return;
        }
        if (s.SinceHit > 4) s.Morale = Math.Min((40 + 60 * s.Men / s.StartMen) * s.Spirit, s.Morale + 2f * seconds);
        if (!s.IsRouting && s.Morale < 15)
        {
            s.IsRouting = true;
            // Seeing friends run is frightening.
            foreach (var f in _squads) if (f != s && f.Side == s.Side && f.IsActive && Vector2.Distance(f.Position, s.Position) < 170) f.Morale -= 9;
        }
        else if (s.IsRouting && s.SinceHit > 6 && s.Morale > 35) (s.IsRouting, s.Goal) = (false, s.Position);
    }
}
