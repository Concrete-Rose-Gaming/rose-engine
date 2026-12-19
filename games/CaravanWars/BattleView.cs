using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>Where a battlefield lies in the world: its middle, which way the attack comes from, and its size.</summary>
/// <param name="From">World direction (x, z) of the attacking side, as a unit vector.</param>
/// <param name="Scale">World units per metre of the field.</param>
/// <param name="Figure">World units per metre of a soldier. Larger than the ground's scale, or nobody would see them.</param>
/// <param name="MenPerFigure">How many men one figure stands for.</param>
public readonly record struct Ground(Vector2 Center, Vector2 From, float Scale, float Figure, float MenPerFigure, Func<Vector2, float> Height)
{
    public float Yaw => MathF.Atan2(From.X, From.Y);
    public Vector2 Flat(Vector2 p) => Center + (new Vector2(From.Y, -From.X) * p.X + From * p.Y) * Scale;
    public Vector3 At(Vector2 p)
    {
        var flat = Flat(p);
        return new Vector3(flat.X, Height(flat), flat.Y);
    }
    public Vector2 Back(Vector2 world)
    {
        var d = (world - Center) / Scale;
        return new Vector2(d.X * From.Y - d.Y * From.X, Vector2.Dot(d, From));
    }
}

/// <summary>Draws soldiers, trucks, gunfire and the ground they fight over.</summary>
public sealed class BattleView
{
    private readonly MeshBatch _meshes;
    private readonly Handle<Mesh>[] _figures;
    private readonly Handle<Mesh> _tree, _ruin, _wall, _cube, _puff, _ring, _flag, _fallenMesh;
    private Handle<Mesh>? _land;
    private Skirmish? _landOf, _seen;
    private readonly Dictionary<Squad, int> _counts = new();
    private readonly List<(Vector2 At, float Turn, Vector4 Tint, bool Truck)> _fallen = new();

    public BattleView(MeshBatch meshes)
    {
        _meshes = meshes;
        _figures = [meshes.Create(Soldier(false), "militia"), meshes.Create(Soldier(true), "ranger"), meshes.Create(GunTruck(), "gun truck")];
        var b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.5f, 0.5f, 0, 4, new(0.36f, 0.26f, 0.18f, 1));
        b.AddCone(new(0, 2.5f, 0), 3.2f, 6, 7, new(0.30f, 0.38f, 0.22f, 1), new(0.47f, 0.55f, 0.30f, 1));
        b.AddCone(new(0, 5.5f, 0), 2.4f, 5.5f, 7, new(0.34f, 0.43f, 0.24f, 1), new(0.56f, 0.63f, 0.35f, 1));
        _tree = meshes.Create(b.Build(), "tree");
        b = new MeshBuilder();
        var brick = new Vector4(0.62f, 0.47f, 0.40f, 1);
        Works.Box(b, 0, 4.5f, 5, 0.5f, 0, 7, brick);
        Works.Box(b, -4.5f, 0, 0.5f, 4.5f, 0, 9, brick * 0.95f);
        Works.Box(b, 4.5f, 2, 0.5f, 2.5f, 0, 3.5f, brick);
        Works.Box(b, 1, -1, 1.6f, 1.2f, 0, 0.9f, new(0.50f, 0.47f, 0.44f, 1));
        _ruin = meshes.Create(b.Build(), "ruin");
        b = new MeshBuilder();
        Works.Box(b, 0, 0, 5.5f, 0.8f, 0, 2.4f, new(0.60f, 0.57f, 0.52f, 1));
        _wall = meshes.Create(b.Build(), "wall");
        b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.5f, 0.5f, 0, 1, Vector4.One);
        _cube = meshes.Create(b.Build(), "cube");
        b = new MeshBuilder();
        Works.Round(b, 0, 0, 1, -0.4f, 0.4f, Vector4.One);
        Works.Round(b, 0, 0, 0.62f, 0.4f, 0.85f, Vector4.One);
        _puff = meshes.Create(b.Build(), "puff");
        b = new MeshBuilder();
        b.AddBorder([Works.Circle(0, 0, 1, 40)], 0, 0.06f, Vector4.One);
        _ring = meshes.Create(b.Build(), "ring");
        b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.09f, 0.09f, 0, 5.4f, new(0.28f, 0.22f, 0.19f, 1));
        Works.Box(b, 1.15f, 0, 1.1f, 0.06f, 3.7f, 5.3f, Vector4.One);
        _flag = meshes.Create(b.Build(), "squad flag");
        b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.3f, 0.75f, 0, 0.3f, Vector4.One);
        Works.Box(b, 0, 0.95f, 0.17f, 0.2f, 0, 0.3f, new(0.85f, 0.70f, 0.56f, 1));
        _fallenMesh = meshes.Create(b.Build(), "fallen");
    }

    /// <summary>1.8 m tall, facing north, rifle at the shoulder.</summary>
    private static MeshData Soldier(bool ranger)
    {
        var b = new MeshBuilder();
        var dark = new Vector4(0.22f, 0.18f, 0.17f, 1);
        var skin = new Vector4(0.93f, 0.76f, 0.60f, 1);
        Works.Box(b, -0.16f, 0, 0.12f, 0.14f, 0, 0.75f, dark);
        Works.Box(b, 0.16f, 0, 0.12f, 0.14f, 0, 0.75f, dark);
        Works.Box(b, 0, 0, 0.34f, 0.2f, 0.75f, 1.42f, Vector4.One);
        Works.Box(b, 0, 0, 0.16f, 0.16f, 1.42f, 1.78f, skin);
        if (ranger) { Works.Round(b, 0, 0, 0.36f, 1.74f, 1.80f, dark); Works.Round(b, 0, 0, 0.2f, 1.80f, 1.98f, dark); }
        Works.Box(b, 0.2f, 0.55f, 0.05f, ranger ? 0.75f : 0.55f, 1.22f, 1.34f, dark);
        return b.Build();
    }

    private static MeshData GunTruck()
    {
        var b = new MeshBuilder();
        var dark = new Vector4(0.20f, 0.17f, 0.16f, 1);
        foreach (var x in new[] { -1.05f, 1.05f }) foreach (var z in new[] { -1.5f, 1.5f }) Works.Box(b, x, z, 0.22f, 0.5f, 0, 1f, dark);
        Works.Box(b, 0, 0, 1.05f, 2.6f, 0.55f, 1.15f, Vector4.One);
        Works.Box(b, 0, 0.7f, 1.0f, 0.75f, 1.15f, 2.2f, Vector4.One);
        Works.Box(b, 0, 1.46f, 0.85f, 0.03f, 1.5f, 2.05f, new(0.45f, 0.60f, 0.66f, 1));
        Works.Box(b, 0, -1.3f, 0.2f, 0.2f, 1.15f, 2.5f, dark);
        Works.Box(b, 0, -0.3f, 0.12f, 1.5f, 2.5f, 2.75f, dark);
        return b.Build();
    }

    private static float Hash(int a, int b)
    {
        unchecked
        {
            var h = (uint)a * 2654435761u ^ (uint)b * 2246822519u;
            h = (h ^ h >> 15) * 3266489917u;
            return ((h ^ h >> 13) & 0xFFFF) / 65536f;
        }
    }

    private static Vector4 Cloth(Faction f) => Vector4.Lerp(MapView.ColorOf(f), Vector4.One, 0.12f);

    private static int FiguresIn(Squad s, Ground g) => (int)MathF.Ceiling(s.Men / (s.Kind == UnitKind.Trucks ? Math.Max(5f, g.MenPerFigure) : g.MenPerFigure));

    /// <summary>Where each figure of a squad stands, in metres from its middle, before turning.</summary>
    private static Vector2 Slot(Squad s, int i, int full, Ground g)
    {
        var trucks = s.Kind == UnitKind.Trucks;
        var wide = trucks ? Math.Min(full, 5) : Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(full * 4f)));
        var body = g.Figure / g.Scale; // metres of ground a one-metre body covers
        var gap = (trucks ? 4.2f : 1.25f) * body;
        var loose = s.IsRouting ? 2.4f : 1f;
        var jitter = new Vector2(Hash(s.Id, i * 2) - 0.5f, Hash(s.Id, i * 2 + 1) - 0.5f) * gap * (s.IsRouting ? 1.6f : 0.35f);
        return new Vector2(i % wide - (Math.Min(full, wide) - 1) / 2f, -(i / wide) + 0.8f) * new Vector2(gap, gap * (trucks ? 1.4f : 1.15f)) * loose + jitter;
    }

    private static Vector2 Spin(Vector2 v, float turn)
    {
        var (s, c) = MathF.SinCos(turn);
        return new Vector2(v.X * c + v.Y * s, v.Y * c - v.X * s);
    }

    private readonly Dictionary<Squad, (Vector2 At, float Turn)> _shown = new();
    private float _last;

    /// <summary>Where a squad is drawn: it glides between the steps of the rules.</summary>
    public Vector2 Where(Squad s) => _shown.TryGetValue(s, out var x) ? x.At : s.Position;
    private float Face(Squad s) => _shown.TryGetValue(s, out var x) ? x.Turn : s.Facing;

    private void Follow(Skirmish fight, float time)
    {
        var t = 1f - MathF.Exp(-9f * Math.Clamp(time - _last, 0, 1));
        _last = time;
        foreach (var s in fight.Squads)
        {
            var (at, turn) = _shown.TryGetValue(s, out var x) && Vector2.Distance(x.At, s.Position) < 60 ? x : (s.Position, s.Facing);
            _shown[s] = (Vector2.Lerp(at, s.Position, t), turn + MathF.IEEERemainder(s.Facing - turn, MathF.Tau) * t);
        }
    }

    public void Draw(Skirmish fight, Ground g, IReadOnlySet<Squad> selected, float time, Func<Squad, bool>? seen = null)
    {
        if (_seen != fight)
        {
            _seen = fight;
            _counts.Clear();
            _fallen.Clear();
            _shown.Clear();
        }
        Follow(fight, time);
        DrawPatches(fight, g);
        foreach (var s in fight.Squads)
        {
            if (!s.IsOnField || seen?.Invoke(s) == false) continue;
            var tint = Cloth(s.Army.Faction);
            var full = Math.Max(1, (int)MathF.Ceiling(s.StartMen / (s.Kind == UnitKind.Trucks ? Math.Max(5f, g.MenPerFigure) : g.MenPerFigure)));
            var count = FiguresIn(s, g);
            if (_counts.TryGetValue(s, out var before))
                for (var i = count; i < before && _fallen.Count < 900; i++)
                    _fallen.Add((Where(s) + Spin(Slot(s, i, full, g), Face(s)), Hash(s.Id, i + 900) * MathF.Tau, tint, s.Kind == UnitKind.Trucks));
            _counts[s] = count;

            for (var i = 0; i < count; i++)
            {
                var at = Where(s) + Spin(Slot(s, i, full, g), Face(s));
                var where = g.At(at);
                var step = s.IsMoving && s.Kind != UnitKind.Trucks ? MathF.Abs(MathF.Sin(time * 9f + i * 1.7f)) * 0.22f : 0;
                var kick = 0f;
                if (s.Target is { } foe)
                {
                    var beat = time * (s.Kind == UnitKind.Trucks ? 2.6f : 0.55f) + Hash(s.Id, i);
                    var phase = beat - MathF.Floor(beat);
                    var muzzle = where + Turned(new Vector3(s.Kind == UnitKind.Trucks ? 0 : 0.2f, s.Kind == UnitKind.Trucks ? 2.6f : 1.28f, 1.35f), Face(s) + g.Yaw) * g.Figure;
                    if (phase < 0.10f)
                    {
                        kick = 0.12f;
                        _meshes.Draw(_puff, Matrix4x4.CreateScale(0.36f * g.Figure) * Matrix4x4.CreateTranslation(muzzle), new Vector4(1, 0.82f, 0.35f, 1), unlit: 1);
                    }
                    if (phase < 0.22f)
                    {
                        var hit = g.At(Where(foe) + Spin(Slot(foe, (int)(Hash(i, (int)beat) * 12), 12, g), Face(foe))) + new Vector3(0, g.Figure, 0);
                        Streak(Vector3.Lerp(muzzle, hit, phase / 0.22f), hit - muzzle, g.Figure * (s.Kind == UnitKind.Trucks ? 1.5f : 1f));
                    }
                    else if (phase < 0.75f && i % 2 == 0)
                    {
                        // Smoke rises from the line and thins out.
                        var t = (phase - 0.22f) / 0.53f;
                        _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * 0.75f * MathF.Sin(MathF.PI * (0.15f + 0.85f * t))) * Matrix4x4.CreateTranslation(muzzle + new Vector3(0.3f * t, 1.9f * t, 0) * g.Figure), new Vector4(0.90f, 0.86f, 0.78f, 1), unlit: 0.6f);
                    }
                }
                if (s.IsMoving && s.Kind == UnitKind.Trucks)
                {
                    var t = time * 1.4f + Hash(s.Id, i);
                    t -= MathF.Floor(t);
                    _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * 1.1f * MathF.Sin(MathF.PI * t)) * Matrix4x4.CreateTranslation(where + Turned(new Vector3(0, 0.5f + t, -2.8f - 3f * t), Face(s) + g.Yaw) * g.Figure), new Vector4(0.80f, 0.70f, 0.55f, 1), unlit: 0.5f);
                }
                _meshes.Draw(_figures[(int)s.Kind], Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(Face(s) + g.Yaw) * Matrix4x4.CreateTranslation(where + new Vector3(0, step * g.Figure, 0) + Turned(new Vector3(0, 0, -kick), Face(s) + g.Yaw) * g.Figure), tint);
            }
            var middle = g.At(Where(s));
            var size = g.Figure * (g.MenPerFigure > 2 ? 1.0f : 1.7f);
            _meshes.Draw(_flag, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(middle), s.IsRouting ? Vector4.One : tint, unlit: 0.4f);
            if (!selected.Contains(s)) continue;
            var glow = new Vector4(1f, 0.95f, 0.75f, 1);
            _meshes.Draw(_ring, Matrix4x4.CreateScale(48f * g.Scale) * Matrix4x4.CreateTranslation(middle + new Vector3(0, 0.12f * g.Figure, 0)), glow, unlit: 1);
            var goal = s.Prey is { } prey ? Where(prey) : s.Goal;
            if (fight.Plans is not null || Vector2.Distance(goal, Where(s)) < 12) continue;
            var steps = (int)(Vector2.Distance(goal, Where(s)) / 16f);
            for (var k = 1; k < steps; k++)
                _meshes.Draw(_ring, Matrix4x4.CreateScale(2.6f * g.Scale) * Matrix4x4.CreateTranslation(g.At(Vector2.Lerp(Where(s), goal, k / (float)steps)) + new Vector3(0, 0.14f * g.Figure, 0)), s.Prey is null ? glow : new Vector4(0.95f, 0.30f, 0.20f, 1), unlit: 1);
            _meshes.Draw(_ring, Matrix4x4.CreateScale((s.Prey is null ? 14f : 40f) * g.Scale) * Matrix4x4.CreateTranslation(g.At(goal) + new Vector3(0, 0.14f * g.Figure, 0)), s.Prey is null ? glow : new Vector4(0.95f, 0.30f, 0.20f, 1), unlit: 1);
        }
        foreach (var (at, turn, tint, truck) in _fallen)
            if (truck) _meshes.Draw(_figures[2], Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(g.At(at)), new Vector4(0.25f, 0.21f, 0.20f, 1)); // burnt out
            else _meshes.Draw(_fallenMesh, Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(g.At(at)), tint * new Vector4(0.7f, 0.7f, 0.7f, 1));
    }

    /// <summary>The player's grid before a planned battle: places, who supports whom, and the way each squad means to go.</summary>
    public void DrawPlan(Skirmish fight, Ground g, int side, (int Column, int Row)? hovered, float time)
    {
        var paper = new Vector4(1f, 0.95f, 0.78f, 1);
        var gold = new Vector4(0.98f, 0.78f, 0.28f, 1);
        void Dot(Vector2 at, float size, Vector4 color) => _meshes.Draw(_puff, Matrix4x4.CreateScale(size, size * 0.2f, size) * Matrix4x4.CreateTranslation(g.At(at) + new Vector3(0, 0.6f, 0)), color, unlit: 1);
        for (var row = 0; row < Skirmish.Rows; row++)
            for (var column = 0; column < Skirmish.Columns; column++)
            {
                var at = fight.SlotAt(side, column, row);
                var here = fight.InSlot(side, column, row);
                var hot = hovered == (column, row);
                _meshes.Draw(_ring, Matrix4x4.CreateScale(hot ? 31 : 27) * Matrix4x4.CreateTranslation(g.At(at) + new Vector3(0, 1.4f, 0)), hot ? paper : here is null ? new Vector4(0.45f, 0.42f, 0.30f, 1) : new Vector4(0.80f, 0.74f, 0.55f, 1), unlit: 1);
                if (here is null || here.Bonds == Bond.None) continue;
                foreach (var (dc, dr) in new[] { (1, 0), (0, 1) })
                    if (fight.InSlot(side, column + dc, row + dr) is { } next && next.Bonds != Bond.None && Linked(here, next))
                        for (var k = 2; k <= 8; k++) Dot(Vector2.Lerp(at, fight.SlotAt(side, column + dc, row + dr), k / 10f), 2.2f, gold);
            }
        foreach (var s in fight.Squads)
        {
            if (s.Side != side || s.Slot is null) continue;
            var path = fight.Intent(s);
            var gone = 36f - time * 22f % 16f;
            for (var i = 1; i < path.Count; i++)
            {
                var length = Vector2.Distance(path[i - 1], path[i]);
                for (gone += 16; gone < length; gone += 16) Dot(Vector2.Lerp(path[i - 1], path[i], gone / length), 1.9f, paper);
                gone -= length + 16;
            }
        }

        static bool Linked(Squad a, Squad b) => (a.Kind, b.Kind) switch
        {
            (UnitKind.Militia, UnitKind.Militia) => a.Slot!.Value.Row == b.Slot!.Value.Row && a.Bonds.HasFlag(Bond.Line),
            (UnitKind.Militia, UnitKind.Rangers) => a.Slot!.Value.Row < b.Slot!.Value.Row,
            _ => a.Kind != b.Kind && (a.Kind == UnitKind.Trucks || b.Kind == UnitKind.Trucks),
        };
    }

    /// <summary>For battles that are only numbers: a handful of figures from each side shooting at each other.</summary>
    public void DrawPair(Ground g, Faction home, Faction guest, float time, float ordersHome, float ordersGuest)
    {
        for (var side = 0; side < 2; side++)
        {
            var tint = Cloth(side == 0 ? home : guest);
            var face = side == 0 ? 0 : MathF.PI;
            var standing = 2 + (int)MathF.Round(4 * (side == 0 ? ordersHome : ordersGuest) / 100f);
            for (var i = 0; i < standing; i++)
            {
                var at = new Vector2((i - 2.5f) * 62f, (side == 0 ? -1 : 1) * (95 + i % 2 * 45));
                var where = g.At(at);
                _meshes.Draw(_figures[i == 5 ? 2 : i % 2], Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(face + g.Yaw) * Matrix4x4.CreateTranslation(where), tint);
                var beat = time * 0.8f + Hash(side, i);
                var phase = beat - MathF.Floor(beat);
                var muzzle = where + Turned(new Vector3(0.2f, 1.28f, 1.35f), face + g.Yaw) * g.Figure;
                if (phase < 0.12f) _meshes.Draw(_puff, Matrix4x4.CreateScale(0.4f * g.Figure) * Matrix4x4.CreateTranslation(muzzle), new Vector4(1, 0.82f, 0.35f, 1), unlit: 1);
                if (phase < 0.25f)
                {
                    var hit = g.At(at with { Y = -at.Y }) + new Vector3(0, g.Figure, 0);
                    Streak(Vector3.Lerp(muzzle, hit, phase / 0.25f), hit - muzzle, g.Figure);
                }
            }
        }
    }

    private static Vector3 Turned(Vector3 v, float yaw)
    {
        var (s, c) = MathF.SinCos(yaw);
        return new Vector3(v.X * c + v.Z * s, v.Y, v.Z * c - v.X * s);
    }

    private void Streak(Vector3 at, Vector3 along, float size)
    {
        var yaw = MathF.Atan2(along.X, along.Z);
        _meshes.Draw(_cube, Matrix4x4.CreateScale(0.09f * size, 0.09f * size, 2.2f * size) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at), new Vector4(1, 0.88f, 0.50f, 1), unlit: 1);
    }

    private void DrawPatches(Skirmish fight, Ground g)
    {
        for (var n = 0; n < fight.Patches.Count; n++)
        {
            var p = fight.Patches[n];
            var small = g.MenPerFigure > 2;
            switch (p.Kind)
            {
                case PatchKind.Woods:
                    var trees = small ? 5 : (int)(p.Radius * p.Radius / 190f);
                    for (var i = 0; i < trees; i++)
                    {
                        var far = MathF.Sqrt(Hash(n * 50 + 7, i)) * p.Radius;
                        var turn = Hash(n * 50 + 8, i) * MathF.Tau;
                        var size = (small ? 0.42f * g.Figure : 1.15f) * (0.75f + 0.5f * Hash(n, i));
                        _meshes.Draw(_tree, Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Ruins:
                    var homes = small ? 3 : (int)(p.Radius * p.Radius / 480f);
                    for (var i = 0; i < homes; i++)
                    {
                        var turn = i * 2.4f + n;
                        var far = MathF.Sqrt((i + 0.5f) / homes) * p.Radius * 0.9f;
                        _meshes.Draw(_ruin, Matrix4x4.CreateScale((small ? 0.30f * g.Figure : 1.0f) * (0.8f + 0.6f * Hash(n + 90, i))) * Matrix4x4.CreateRotationY(MathF.Floor(Hash(n + 91, i) * 4) * MathF.PI / 2 + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Fort:
                    for (var i = 0; i < 14; i++)
                    {
                        if (i % 7 == 3) continue; // the gates
                        var turn = i * MathF.Tau / 14;
                        _meshes.Draw(_wall, Matrix4x4.CreateScale(p.Radius / 24f * g.Scale, small ? 0.4f * g.Figure : 1.6f, small ? g.Scale * 2 : 1.4f) * Matrix4x4.CreateRotationY(turn + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * p.Radius)));
                    }
                    break;
            }
        }
    }

    // --- The separate battlefield.

    /// <summary>Free the last field's ground. Call from Update.</summary>
    public void Forget()
    {
        if (_land is { } old) _meshes.Destroy(old);
        (_land, _landOf) = (null, null);
    }

    public void PrepareLand(Skirmish fight, Vector4 color)
    {
        if (_landOf == fight) return;
        Forget();
        _landOf = fight;
        _land = _meshes.Create(BuildLand(fight, color), "battlefield");
    }

    public void DrawLand()
    {
        if (_land is { } land) _meshes.Draw(land, Vector3.Zero);
    }

    private static MeshData BuildLand(Skirmish fight, Vector4 color)
    {
        var b = new MeshBuilder();
        const float cell = 25;
        const int wide = 56, deep = 44; // well past the edges, into the haze
        static float Wave(float x, float z) => 1.6f * MathF.Sin(x / 70f + 1) * MathF.Cos(z / 55f);
        Vector3 Point(int i, int k)
        {
            var p = new Vector2((i - wide / 2) * cell, (k - deep / 2) * cell);
            var outside = Math.Max(0, Math.Max(MathF.Abs(p.X) - Skirmish.Half.X, MathF.Abs(p.Y) - Skirmish.Half.Y));
            return new Vector3(p.X, fight.HeightAt(p) + outside * 0.06f + (outside > 0 ? Wave(p.X, p.Y) * 3 : 0), p.Y);
        }
        for (var i = 0; i < wide; i++)
            for (var k = 0; k < deep; k++)
            {
                var (p, q, r, s) = (Point(i, k), Point(i, k + 1), Point(i + 1, k + 1), Point(i + 1, k));
                var inside = MathF.Abs(p.X + cell / 2) < Skirmish.Half.X && MathF.Abs(p.Z + cell / 2) < Skirmish.Half.Y;
                b.AddQuad(p, q, r, s, Tone(p), Tone(q), Tone(r), Tone(s));
                Vector4 Tone(Vector3 v)
                {
                    // Broad, soft patches of greener and drier ground.
                    var n = 0.5f + 0.25f * MathF.Sin(v.X / 83f + 2 * MathF.Sin(v.Z / 120f)) + 0.25f * MathF.Sin(v.Z / 61f + 1.5f * MathF.Sin(v.X / 97f));
                    var c = Vector4.Lerp(color * 1.03f, color * new Vector4(0.80f, 0.88f, 0.74f, 1), n) * (inside ? 1f : 0.86f);
                    return c with { W = 1 };
                }
            }
        if (fight.HasRiver)
        {
            for (var x = -700f; x < 700; x += 10)
            {
                Vector3 Bank(float at, float side, float lift) => new(at, fight.HeightAt(new Vector2(at, Skirmish.RiverAt(at))) * 0 + lift, Skirmish.RiverAt(at) + side);
                var half = Skirmish.RiverWidth / 2;
                var mud = new Vector4(0.50f, 0.42f, 0.33f, 1);
                b.AddQuad(Bank(x, -half - 5, 0.15f), Bank(x, half + 5, 0.15f), Bank(x + 10, half + 5, 0.15f), Bank(x + 10, -half - 5, 0.15f), mud, mud, mud, mud);
                b.AddQuad(Bank(x, -half, 0.35f), Bank(x, half, 0.35f), Bank(x + 10, half, 0.35f), Bank(x + 10, -half, 0.35f), MapView.RiverColor, MapView.RiverColor, MapView.RiverColor, MapView.RiverColor);
            }
            foreach (var x in Skirmish.Bridges)
            {
                var z = Skirmish.RiverAt(x);
                Works.Box(b, x, z, 13, 27, 0.2f, 1.0f, new(0.58f, 0.52f, 0.46f, 1));
                foreach (var side in new[] { -13f, 13f }) Works.Box(b, x + side, z, 0.7f, 27, 1.0f, 2.6f, new(0.66f, 0.36f, 0.24f, 1));
            }
        }
        return b.Build();
    }
}
