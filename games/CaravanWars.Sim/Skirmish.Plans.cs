using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>What an army sets out to do. Chosen before the battle; after that the officers carry it out.</summary>
public enum BattlePlan { Hold, Advance, Assault, FlankLeft, FlankRight }

/// <summary>How much an army will take before it falls back by itself.</summary>
public enum Resolve { Careful, Steady, LastMan }

/// <summary>What squads gain from who stands next to them at the start.</summary>
[Flags]
public enum Bond
{
    None = 0,
    /// <summary>Three squads of the line or more side by side.</summary>
    Line = 1,
    /// <summary>Rifles right behind the line.</summary>
    Overwatch = 2,
    /// <summary>Rifles next to vehicles.</summary>
    Spotters = 4,
    /// <summary>Vehicles next to the line.</summary>
    Escort = 8,
}

/// <summary>Where reserves come in, seen by the army that sends them.</summary>
public enum Lane { Left, Center, Right }

/// <summary>
/// Planned battles: each side sets squads on a grid, keeps the rest in reserve and picks a plan. Nobody
/// orders squads about once it starts. All that is left is sending in reserves and calling a retreat.
/// </summary>
public sealed partial class Skirmish
{
    public const int Columns = 9, Rows = 3;
    public int MostPlaced => Field.MostPlaced;

    public BattlePlan[] Plans { get; } = [BattlePlan.Hold, BattlePlan.Advance];
    public Resolve[] Resolves { get; } = [Resolve.Steady, Resolve.Steady];
    /// <summary>Officers send reserves in when they see fit.</summary>
    public bool[] AutoReserves { get; } = [true, true];
    public bool HasBegun { get; private set; }
    /// <summary>The side that was told to retreat or had taken enough.</summary>
    public int? FellBack { get; private set; }
    /// <summary>It ended because nobody was shooting any more.</summary>
    public bool IsQuiet => Winner is not null && Time - _lastShot > MostQuiet;
    private readonly float[] _startPower = new float[2], _nextReserve = new float[2];
    private readonly int[] _startCount = new int[2];

    public static string NameOf(BattlePlan plan) => plan switch
    {
        BattlePlan.Hold => "Hold the line", BattlePlan.Advance => "Steady advance", BattlePlan.Assault => "All-out assault", BattlePlan.FlankLeft => "Flank left", _ => "Flank right",
    };

    public static string About(BattlePlan plan) => plan switch
    {
        BattlePlan.Hold => "Dig in and let them come. Strong against an assault, weak when flanked",
        BattlePlan.Advance => "Move up together and shoot from good range. No great strength, no great weakness",
        BattlePlan.Assault => $"Run in close. Deals {Rules.Percent(Rules.AssaultPower - 1)} more and breaks enemies fast, but your own morale drops faster too",
        BattlePlan.FlankLeft => "The center waits while the three left columns and all vehicles swing round their side",
        _ => "The center waits while the three right columns and all vehicles swing round their side",
    };

    public static string NameOf(Bond bond) => bond switch { Bond.Line => "Battle line", Bond.Overwatch => "Overwatch", Bond.Spotters => "Spotters", _ => "Escort" };

    public static string About(Bond bond) => bond switch
    {
        Bond.Line => $"{Rules.LineLength} line squads side by side: take {Rules.Percent(1 - 1 / Rules.LineCover)} less", Bond.Overwatch => $"Specialists behind the line: deal {Rules.Percent(Rules.OverwatchPower - 1)} more", Bond.Spotters => $"Specialists beside vehicles: shoot {Rules.Percent(Rules.SpotterRange - 1)} farther", _ => $"Vehicles beside the line: take {Rules.Percent(1 - 1 / Rules.EscortCover)} less",
    };

    // --- Before the battle.

    /// <summary>Column 0 is on the army's own left; row 0 is the front.</summary>
    public Vector2 SlotAt(int side, int column, int row) => _places.TryGetValue((side, column, row), out var at) ? at : GridAt(side, column, row);
    private Vector2 GridAt(int side, int column, int row) => new((column - (Columns - 1) / 2) * Field.ColumnGap * (side == 0 ? 1 : -1), (side == 0 ? -1 : 1) * (Field.StartGap + row * 68f));

    public Squad? InSlot(int side, int column, int row) => _squads.Find(s => s.Side == side && s.Slot == (column, row));
    public int PlacedCount(int side) => _squads.Count(s => s.Side == side && s.Slot is not null);
    public IEnumerable<Squad> ReservesOf(int side) => _squads.Where(s => s.Side == side && s.IsReserve);

    /// <summary>Put a squad in a place. Whoever stood there takes its old place, or goes to the reserve.</summary>
    public bool Put(Squad squad, int column, int row)
    {
        if (HasBegun || column is < 0 or >= Columns || row is < 0 or >= Rows) return false;
        var other = InSlot(squad.Side, column, row);
        if (squad.Slot is null && other is null && PlacedCount(squad.Side) >= MostPlaced) return false;
        if (other is not null) Stand(other, squad.Slot);
        Stand(squad, (column, row));
        FindBonds(squad.Side);
        return true;
    }

    /// <summary>Keep a squad back.</summary>
    public bool ToReserve(Squad squad)
    {
        if (HasBegun || squad.Slot is null || PlacedCount(squad.Side) <= 1) return false;
        Stand(squad, null);
        FindBonds(squad.Side);
        return true;
    }

    private void Stand(Squad s, (int Column, int Row)? slot)
    {
        s.Slot = slot;
        s.IsReserve = slot is null;
        s.Position = s.Goal = slot is { } at ? SlotAt(s.Side, at.Column, at.Row) : new Vector2(0, s.Side == 0 ? -Half.Y : Half.Y);
        s.Facing = s.Side == 0 ? 0 : MathF.PI;
        FormUp(s);
    }

    /// <summary>A sound formation for a plan: the line in front, specialists behind it, vehicles where the plan needs them, aircraft at the back.</summary>
    public void Arrange(int side)
    {
        if (HasBegun) return;
        var mine = _squads.Where(s => s.Side == side).OrderByDescending(s => s.Men).ThenBy(s => s.Id).ToList();
        foreach (var s in mine) Stand(s, null);
        int[] line = [4, 3, 5, 2, 6, 1, 7, 0, 8];
        int[] wings = Plans[side] switch { BattlePlan.FlankLeft => [1, 0, 7, 8], BattlePlan.FlankRight => [7, 8, 1, 0], _ => [1, 7, 0, 8] };
        Role[] order = [Role.Line, Role.Line, Role.Rifles, Role.Line, Role.Vehicles, Role.Air, Role.Rifles, Role.Line, Role.Vehicles, Role.Rifles, Role.Line, Role.Air, Role.Rifles, Role.Line];
        // A large field has room for nearly everyone, but some always stay back to be sent where it matters.
        var most = Math.Min(MostPlaced, Math.Max(FieldSize.Normal.MostPlaced, mine.Count * 4 / 5));
        var placed = 0;
        for (var round = 0; round < 3 && placed < most; round++)
            foreach (var role in order)
            {
                if (placed >= most || mine.Find(s => Rules.Of(s.Kind).Role == role && s.Slot is null) is not { } s) continue;
                var (columns, row) = role switch { Role.Line => (line, 0), Role.Rifles => (line, 1), Role.Vehicles => (wings, 0), _ => (line, 2) };
                if (columns.Where(c => InSlot(side, c, row) is null).Cast<int?>().FirstOrDefault() is not { } column) continue;
                Stand(s, (column, row));
                placed++;
            }
        FindBonds(side);
    }

    private void FindBonds(int side)
    {
        foreach (var s in _squads)
        {
            if (s.Side != side) continue;
            s.Bonds = Bond.None;
            if (s.Slot is not { } at) continue;
            Role? Kind(int dc, int dr) => InSlot(side, at.Column + dc, at.Row + dr) is { } o ? Rules.Of(o.Kind).Role : null;
            bool Beside(Role kind) => Kind(-1, 0) == kind || Kind(1, 0) == kind || Kind(0, -1) == kind || Kind(0, 1) == kind;
            switch (Rules.Of(s.Kind).Role)
            {
                case Role.Line:
                    var run = 1;
                    for (var d = 1; Kind(d, 0) == Role.Line; d++) run++;
                    for (var d = -1; Kind(d, 0) == Role.Line; d--) run++;
                    if (run >= Rules.LineLength) s.Bonds |= Bond.Line;
                    break;
                case Role.Rifles:
                    if (Kind(0, -1) == Role.Line) s.Bonds |= Bond.Overwatch;
                    if (Beside(Role.Vehicles)) s.Bonds |= Bond.Spotters;
                    break;
                case Role.Vehicles:
                    if (Beside(Role.Line)) s.Bonds |= Bond.Escort;
                    break;
            }
        }
    }

    /// <summary>What a computer commander goes for, from what it has and what it faces.</summary>
    internal void ChoosePlan(int side, int seed)
    {
        var mine = _squads.Where(s => s.Side == side).Sum(s => s.Men * Rules.Of(s.Kind).Power);
        var theirs = _squads.Where(s => s.Side != side).Sum(s => s.Men * Rules.Of(s.Kind).Power);
        var trucks = _squads.Count(s => s.Side == side && s.IsVehicle && !s.Flies);
        var flank = seed % 2 == 0 ? BattlePlan.FlankLeft : BattlePlan.FlankRight;
        Plans[side] = side == 0 && mine < theirs * 1.35f ? BattlePlan.Hold : mine > theirs * 1.6f ? BattlePlan.Assault : trucks > 0 && seed % 3 != 0 ? flank : BattlePlan.Advance;
        Arrange(side);
    }

    /// <summary>The way a squad means to go, to draw on the ground. Empty if it stays.</summary>
    public List<Vector2> Intent(Squad s)
    {
        var path = new List<Vector2>();
        if (s.Slot is null) return path;
        var ahead = s.Side == 0 ? 1 : -1;
        var plan = Plans[s.Side];
        if (plan == BattlePlan.Hold) return path;
        path.Add(s.Position);
        if (Swings(s, plan) is { } edge) path.AddRange([new Vector2(edge, s.Position.Y + ahead * 60), new Vector2(edge, ahead * (Field.StartGap - 15)), new Vector2(edge * 0.6f, ahead * (Field.StartGap + 15))]);
        else path.Add(s.Position with { Y = ahead * (plan == BattlePlan.Assault ? 130 : plan == BattlePlan.Advance ? 60 : -70) });
        return path;
    }

    /// <summary>The edge of the field a squad goes round by, if its plan sends it there.</summary>
    private float? Swings(Squad s, BattlePlan plan)
    {
        if (plan is not (BattlePlan.FlankLeft or BattlePlan.FlankRight) || s.Flies || s.Slot is not { } slot) return null;
        var left = plan == BattlePlan.FlankLeft;
        if (!s.IsVehicle && (left ? slot.Column > 2 : slot.Column < Columns - 3)) return null;
        return (left ? 70 - Half.X : Half.X - 70) * (s.Side == 0 ? 1 : -1);
    }

    // --- The battle.

    public void Begin()
    {
        if (HasBegun) return;
        HasBegun = true;
        for (var side = 0; side < 2; side++)
        {
            if (PlacedCount(side) == 0) Arrange(side);
            FindBonds(side);
            _startPower[side] = _squads.Where(s => s.Side == side).Sum(s => s.Men * Rules.Of(s.Kind).Power);
            _startCount[side] = PlacedCount(side);
        }
        Hide();
        // Those who mean to hold have had time to dig, and to go indoors.
        foreach (var s in _squads) if (Plans[s.Side] == BattlePlan.Hold && s.IsActive) { s.Still = 11; if (InCity(s.Position)) TakeCover(s); if (s.Block >= 0) { TakePosts(s); FormUp(s, keep: true); } }
    }

    /// <summary>Why no squad can be sent in, or null if one can.</summary>
    public string? CannotReinforce(int side) =>
        !HasBegun || Winner is not null ? "Not in battle" : !ReservesOf(side).Any() ? "No reserves left" : Time < _nextReserve[side] ? "On their way" : null;

    /// <summary>Send in the next squad, or the given one.</summary>
    public bool Reinforce(int side, Lane lane, Squad? which = null)
    {
        if (CannotReinforce(side) is not null) return false;
        var s = which is { IsReserve: true } w && w.Side == side ? w : ReservesOf(side).OrderByDescending(r => r.Men * Rules.Of(r.Kind).Power).ThenBy(r => r.Id).First();
        var x = LaneX(side, lane);
        s.IsReserve = false;
        s.Position = new Vector2(x, (side == 0 ? -1 : 1) * (Half.Y - 30));
        s.Goal = new Vector2(x, (side == 0 ? -1 : 1) * Field.StartGap);
        s.Facing = side == 0 ? 0 : MathF.PI;
        FormUp(s);
        _nextReserve[side] = Time + 3;
        return true;
    }

    private float LaneX(int side, Lane lane) => lane switch { Lane.Left => -Half.X / 2, Lane.Right => Half.X / 2, _ => 0f } * (side == 0 ? 1 : -1);

    /// <summary>Break off. Squads under fire pay for turning their backs.</summary>
    public void Concede(int side)
    {
        if (Winner is not null) return;
        foreach (var s in _squads) if (s.Side == side && s.IsActive && s.SinceHit < 4) { s.Men *= 0.92f; Count(s); }
        (FellBack, Winner) = (side, 1 - side);
    }

    /// <summary>Reserves that officers send, and armies that have had enough. Once a second.</summary>
    private void Command()
    {
        for (var side = 0; side < 2 && Winner is null; side++)
        {
            var active = _squads.Where(s => s.Side == side && s.IsActive).ToArray();
            if (active.Length == 0 || (AutoReserves[side] && active.Length < _startCount[side] * 0.75f))
            {
                // To wherever the enemy presses hardest.
                var lane = Enum.GetValues<Lane>().MaxBy(l => _squads.Where(e => e.Side != side && e.IsActive && MathF.Abs(e.Position.X - LaneX(side, l)) < Half.X / 3).Sum(e => e.Men * Rules.Of(e.Kind).Power));
                if (active.Length == 0) _nextReserve[side] = 0;
                Reinforce(side, lane);
            }
            var left = PowerLeft(side);
            if (left < _startPower[side] * Rules.GivesUpAt(Resolves[side])) Concede(side);
        }
    }

    /// <summary>How a squad carries out the plan.</summary>
    private void CarryOut(Squad s, BattlePlan plan)
    {
        var ahead = s.Side == 0 ? 1 : -1;
        // They go for the enemies they can see. Nobody in sight: move up until someone is, and later comb the woods.
        var enemies = _squads.Where(e => e.Side != s.Side && e.IsActive && (!e.IsHidden || Time > 100 * Field.Pace || Time - _lastShot > MostQuiet / 2)).ToArray();
        if (enemies.Length == 0)
        {
            if (plan != BattlePlan.Hold && s.SinceHit > 3) s.Goal = Inside(new Vector2(s.Position.X, ahead * (Field.StartGap + 45)));
            return;
        }
        if (s.Morale < 38 && s.SinceHit < 3 && plan != BattlePlan.Assault)
        {
            s.Goal = Inside(s.Position + new Vector2(0, -ahead * 110));
            return;
        }
        var range = RangeFor(s);
        if (s.Flies)
        {
            Fly(s, plan, enemies, range);
            return;
        }
        if (plan == BattlePlan.Hold)
        {
            if (!s.IsVehicle || enemies.Min(e => Vector2.Distance(e.Position, s.Position)) > (IsCity ? 170 : 280)) return;
        }
        else if (Swings(s, plan) is { } edge)
        {
            if (!s.HasSwung)
            {
                var line = enemies.Average(e => e.Position.Y);
                s.Goal = Inside(new Vector2(edge, MathF.Abs(s.Position.X - edge) > 130 ? s.Position.Y + ahead * 50 : line));
                s.HasSwung = MathF.Abs(s.Position.X - edge) < 60 && (s.Position.Y - line) * ahead > -60;
                return;
            }
        }
        else if (plan is BattlePlan.FlankLeft or BattlePlan.FlankRight && Time < 22 * Field.Pace) return; // give the wing time to get there
        // Mostly whoever is straight ahead, so that the line stays a line.
        var prey = enemies.OrderBy(e => new Vector2((e.Position.X - s.Position.X) * 1.5f, e.Position.Y - s.Position.Y).Length() + _squads.Count(f => f != s && f.Side == s.Side && f.Target == e) * 40f).ThenBy(e => e.Id).First();
        if (prey.IsHidden)
        {
            s.Goal = prey.Position; // all the way: from a good range nobody would see them
            return;
        }
        if (s.IsVehicle && plan is (BattlePlan.Hold or BattlePlan.Advance))
        {
            var side = s.Position.X >= prey.Position.X ? 1 : -1;
            s.Goal = Inside(prey.Position + new Vector2(side * range * 0.7f, -ahead * range * 0.35f));
            return;
        }
        var away = s.Position - prey.Position;
        var near = plan == BattlePlan.Assault ? 0.5f : 0.8f;
        if (s.Block >= 0 && s.Target is not null && s.Blind < 3) s.Goal = s.Position; // a good place to shoot from
        else if (!Sees(s, prey)) s.Goal = prey.Position; // round the corner after them
        else if (Gap(s, prey) <= range * near && s.Blind < 3) s.Goal = s.Position;
        else s.Goal = Inside(prey.Position + Vector2.Normalize(away) * (range * near * 0.95f + away.Length() - Gap(s, prey)));
    }

    /// <summary>Aircraft go for what is dangerous and close. Helicopters stay at a good range and drift round it; aeroplanes fly over it again and again.</summary>
    private void Fly(Squad s, BattlePlan plan, Squad[] enemies, float range)
    {
        var prey = enemies.OrderBy(e => Vector2.Distance(e.Position, s.Position) * (e.IsVehicle ? 0.65f : 1) + _squads.Count(f => f != s && f.Side == s.Side && f.Flies && f.Target == e) * 60f).ThenBy(e => e.Id).First();
        var away = s.Position - prey.Position;
        var far = away.Length();
        if (plan == BattlePlan.Hold && far > 420) return;
        away = far < 1 ? Vector2.UnitY : away / far;
        if (Rules.Of(s.Kind).Circles)
        {
            // Past it and out the other side, then round for the next one.
            if (far > 190 || Vector2.Distance(s.Position, s.Goal) < 70) s.Goal = Inside(prey.Position - Spin(away, 0.5f * s.Hand) * 230);
            return;
        }
        s.Goal = Inside(prey.Position + Spin(away, 0.45f * s.Hand) * range * 0.78f);
    }

    private float RangeFor(Squad s) => RangeOf(s.Kind) * (s.Bonds.HasFlag(Bond.Spotters) ? Rules.SpotterRange : 1f) * (s.Block >= 0 ? 1.1f : 1f)
        * (!Rules.Of(s.Kind).Spots && _squads.Any(x => x.Side == s.Side && x.IsActive && Rules.Of(x.Kind).Spots) ? Rules.ScoutRange : 1f);

    private float PlanPower(Squad s) => (s.Bonds.HasFlag(Bond.Overwatch) ? Rules.OverwatchPower : 1f) * (Plans[s.Side] == BattlePlan.Assault ? Rules.AssaultPower : 1f);
    private float RunningCover(Squad s) => !s.IsMoving || s.IsRouting || s.IsVehicle ? 1f : Plans[s.Side] == BattlePlan.Assault ? Rules.AssaultCover : Rules.MovingCover;
    private static float PlanCover(Squad s) => s.Bonds.HasFlag(Bond.Line) ? Rules.LineCover : s.Bonds.HasFlag(Bond.Escort) ? Rules.EscortCover : 1f;
}
