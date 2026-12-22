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

    private static bool IsInfantry(Squad s) => !s.IsVehicle;
    public bool OnPaved(Vector2 p) => OnRoad(p) || Near(Lanes, p, LaneWidth / 2 + 4) || InCity(p);

    private float SpeedHere(Squad s, Vector2 at)
    {
        var speed = SpeedOf(s.Kind);
        if (s.Flies) return speed;
        var paved = OnPaved(at);
        if (InRiver(at)) return speed * 0.35f;
        if (!IsInfantry(s)) return speed * (InCity(at) ? 1.1f : paved ? 1.6f : In(PatchKind.Woods, at) ? 0.35f : 0.85f);
        return speed * (InCity(at) ? 0.95f : paved ? 1.15f : In(PatchKind.Woods, at) && !Rules.Of(s.Kind).Woodsman ? 0.75f : 1f);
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
            foreach (var e in _squads) if (e.Side != s.Side && e.IsOnField && Vector2.DistanceSquared(e.Position, s.Position) is var d && d < SpotDistance * SpotDistance * (Rules.Of(s.Kind).Woodsman ? 0.5f : 1) * (Rules.Of(e.Kind).Spots ? Rules.ScoutSight : e.Flies ? 2.2f : 1)) { seen = true; break; }
            s.IsHidden = !seen;
        }
    }

    /// <summary>Squads that stop in a town go indoors; squads that hold near woods go in among the trees.</summary>
    private void TakeCover(Squad s)
    {
        if (!IsInfantry(s) || s.IsMoving || s.Block >= 0) return;
        var plan = Plans[s.Side];
        if (IsCity && plan != BattlePlan.Assault && EnterBlock(s, HasBegun && Time > 0 ? 45 : 80)) return;
        if (plan != BattlePlan.Hold || s.SinceHit < 6 || Time > 25 || In(PatchKind.Woods, s.Position)) return;
        foreach (var p in Patches)
        {
            var d = Vector2.Distance(p.Center, s.Position);
            if (p.Kind != PatchKind.Woods || d > p.Radius + 70 || _squads.Any(o => o != s && o.Side == s.Side && o.IsActive && Vector2.Distance(o.Goal, p.Center) < p.Radius)) continue;
            s.Goal = p.Center + (s.Position - p.Center) / Math.Max(1, d) * p.Radius * 0.4f;
            return;
        }
    }

    internal Skirmish WithLanes(int seed)
    {
        var noise = new Random(seed);
        float Off(float most) => (noise.NextSingle() * 2 - 1) * most;
        if (IsCity)
        {
            // From the ends of the streets out into the country.
            var ends = Streets.SelectMany(t => new[] { t.Line[0], t.Line[^1] }).ToArray();
            var (north, south, west, east) = (ends.MaxBy(p => p.Y), ends.MinBy(p => p.Y), ends.MinBy(p => p.X), ends.MaxBy(p => p.X));
            Lanes = [[north, new(north.X + Off(60), Half.Y + 60)], [south, new(south.X, -Half.Y - 60)], [west, new(-Half.X - 60, west.Y)], [east, new(Half.X + 60, east.Y)]];
            return this;
        }
        var x = Off(260);
        Lanes =
        [
            [new(x + Off(90), -Half.Y - 60), new(x, -130), new(x + Off(45), -60), new(x + Off(45), 60), new(x, 130), new(x + Off(90), Half.Y + 60)],
            [new(-Half.X - 60, Off(60)), new(-190, Off(45)), new(0, 0), new(190, Off(45)), new(Half.X + 60, Off(60))],
        ];
        return this;
    }
}
