using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>Using the ground: vehicles look for roads, infantry hides in woods and moves into buildings.</summary>
public sealed partial class Skirmish
{
    /// <summary>Country roads of the field itself, beside the interstates from the map. They bridge rivers too.</summary>
    public IReadOnlyList<Vector2[]> Lanes { get; private set; } = [];
    public const float LaneWidth = 16;
    /// <summary>How close you must come to notice someone hiding in the woods.</summary>
    public const float SpotDistance = 80;
    private const float StormDistance = 65;

    private static bool IsInfantry(Squad s) => s.Kind != UnitKind.Trucks;
    public bool OnPaved(Vector2 p) => OnRoad(p) || Near(Lanes, p, LaneWidth / 2 + 4) || InCity(p);

    private float SpeedHere(Squad s)
    {
        var speed = SpeedOf(s.Kind);
        var paved = OnPaved(s.Position);
        if (InRiver(s.Position)) return speed * 0.35f;
        if (!IsInfantry(s)) return speed * (InCity(s.Position) ? 1.1f : paved ? 1.6f : In(PatchKind.Woods, s.Position) ? 0.35f : 0.85f);
        return speed * (InCity(s.Position) ? 0.95f : paved ? 1.15f : In(PatchKind.Woods, s.Position) ? 0.75f : 1f);
    }

    /// <summary>Where a truck should drive next: along a road, if that gets it there sooner.</summary>
    private Vector2 ByRoad(Vector2 at, Vector2 to)
    {
        var direct = Vector2.Distance(at, to);
        if (direct < 120) return to;
        var best = direct / 0.85f * 0.92f; // worth it only if clearly faster
        var next = to;
        foreach (var road in Roads.Concat(Lanes))
        {
            var (from, fromAlong) = Nearest(road, at);
            var (exit, exitAlong) = Nearest(road, to);
            var ride = MathF.Abs(exitAlong - fromAlong);
            if (ride < 60) continue;
            var time = Vector2.Distance(at, from) / 0.85f + ride / 1.6f + Vector2.Distance(exit, to) / 0.85f;
            if (time >= best) continue;
            best = time;
            next = Vector2.Distance(at, from) > 10 ? from : PointAt(road, fromAlong + MathF.Sign(exitAlong - fromAlong) * Math.Min(ride, 30));
        }
        return next;
    }

    private static (Vector2 Point, float Along) Nearest(Vector2[] line, Vector2 p)
    {
        var (best, along, gone, least) = (line[0], 0f, 0f, float.MaxValue);
        for (var i = 1; i < line.Length; i++)
        {
            var way = line[i] - line[i - 1];
            var length = way.Length();
            if (length < 0.01f) continue;
            var t = Math.Clamp(Vector2.Dot(p - line[i - 1], way) / (length * length), 0, 1);
            var at = line[i - 1] + way * t;
            var d = Vector2.DistanceSquared(p, at);
            if (d < least) (best, along, least) = (at, gone + length * t, d);
            gone += length;
        }
        return (best, along);
    }

    private static Vector2 PointAt(Vector2[] line, float along)
    {
        for (var i = 1; i < line.Length; i++)
        {
            var length = Vector2.Distance(line[i - 1], line[i]);
            if (along <= length) return length < 0.01f ? line[i] : Vector2.Lerp(line[i - 1], line[i], Math.Max(0, along) / length);
            along -= length;
        }
        return line[^1];
    }

    /// <summary>Who is out of sight in the woods right now.</summary>
    private void Hide()
    {
        foreach (var s in _squads)
        {
            s.IsHidden = false;
            if (!s.IsActive || !IsInfantry(s) || s.IsMoving || s.SinceFired < 10 || s.SinceHit < 6 || !In(PatchKind.Woods, s.Position)) continue;
            var seen = false;
            foreach (var e in _squads) if (e.Side != s.Side && e.IsOnField && Vector2.DistanceSquared(e.Position, s.Position) < SpotDistance * SpotDistance) { seen = true; break; }
            s.IsHidden = !seen;
        }
    }

    /// <summary>Squads that stop in a town go indoors; squads that hold near woods go in among the trees.</summary>
    private void TakeCover(Squad s)
    {
        if (!IsInfantry(s) || s.IsMoving || s.House >= 0) return;
        var plan = Plans[s.Side];
        if (IsCity && plan != BattlePlan.Assault)
        {
            var best = -1;
            var least = 64f;
            for (var i = 0; i < Buildings.Count; i++)
            {
                var d = Vector2.Distance(Buildings[i].Center, s.Position);
                if (d >= least || _squads.Any(o => o.House == i && o.IsOnField)) continue;
                (best, least) = (i, d);
            }
            if (best >= 0)
            {
                s.House = best;
                s.Position = s.Goal = Buildings[best].Center;
                return;
            }
        }
        if (plan != BattlePlan.Hold || s.SinceHit < 6 || Time > 25 || In(PatchKind.Woods, s.Position)) return;
        foreach (var p in Patches)
        {
            var d = Vector2.Distance(p.Center, s.Position);
            if (p.Kind != PatchKind.Woods || d > p.Radius + 70 || _squads.Any(o => o != s && o.Side == s.Side && o.IsActive && Vector2.Distance(o.Goal, p.Center) < p.Radius)) continue;
            s.Goal = p.Center + (s.Position - p.Center) / Math.Max(1, d) * p.Radius * 0.4f;
            return;
        }
    }

    /// <summary>Back out onto the street, on the side it wants to go.</summary>
    private void LeaveHouse(Squad s)
    {
        if (s.House < 0) return;
        var b = Buildings[s.House];
        s.House = -1;
        var left = s.Goal.X < b.Center.X;
        s.Position = new Vector2(left ? b.Min.X - 21 : b.Max.X + 21, s.Position.Y);
    }

    internal Skirmish WithLanes(int seed)
    {
        var noise = new Random(seed);
        float Off(float most) => (noise.NextSingle() * 2 - 1) * most;
        // Through a town they are its main streets; in the open they wander.
        var (x, bend) = IsCity ? (0f, 0f) : (Off(260), 45f);
        var reach = IsCity ? _cityHalf + 30 : 130;
        Lanes =
        [
            [new(x + Off(90), -Half.Y - 60), new(x, -reach), new(x + Off(bend), -60), new(x + Off(bend), 60), new(x, reach), new(x + Off(90), Half.Y + 60)],
            [new(-Half.X - 60, Off(60)), new(-reach - 60, Off(bend)), new(0, 0), new(reach + 60, Off(bend)), new(Half.X + 60, Off(60))],
        ];
        return this;
    }
}
