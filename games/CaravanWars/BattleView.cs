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
    public Vector2 Back(Vector2 world) => Battle.ToField(world, Center, From);
    /// <summary>Close up every soldier is drawn; further away a few larger figures stand for a squad.</summary>
    public bool IsNear => MenPerFigure < 2;
    public float FlagSize => Figure * (IsNear ? 1.7f : MenPerFigure < 8 ? 1.25f : 1f);
}

/// <summary>Draws soldiers, trucks, gunfire and the ground they fight over.</summary>
public sealed class BattleView
{
    private readonly MeshBatch _meshes;
    private readonly Handle<Mesh>[] _figures;
    private readonly Handle<Mesh> _tree, _ruin, _wall, _cube, _puff, _ring, _flag, _fallenMesh;
    private readonly Handle<Mesh>[] _houses;
    private readonly Handle<Mesh> _car;
    private Skirmish? _seen;
    private bool _street;
    private float _detail;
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
        _houses = Enumerable.Range(0, 5).Select(k => meshes.Create(House(k), "house")).ToArray();
        b = new MeshBuilder();
        Works.Box(b, 0, 0, 0.9f, 2.1f, 0.25f, 0.85f, Vector4.One);
        Works.Box(b, 0, -0.2f, 0.8f, 1.1f, 0.85f, 1.45f, new(0.22f, 0.20f, 0.20f, 1));
        _car = meshes.Create(b.Build(), "wreck");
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

    /// <summary>What is left of a city building, one unit square and about one high: gutted, broken open, or still standing.</summary>
    private static MeshData House(int kind)
    {
        var b = new MeshBuilder();
        var wall = Vector4.One;
        var inside = new Vector4(0.62f, 0.60f, 0.58f, 1);
        var glass = new Vector4(0.24f, 0.24f, 0.27f, 1);
        var noise = new Random(kind * 11 + 3);
        if (kind == 4)
        {
            // Rubble, with one corner left.
            for (var i = 0; i < 9; i++)
            {
                var (x, z) = (noise.NextSingle() * 0.8f - 0.4f, noise.NextSingle() * 0.8f - 0.4f);
                Works.Box(b, x, z, 0.06f + noise.NextSingle() * 0.09f, 0.06f + noise.NextSingle() * 0.09f, 0, 0.06f + noise.NextSingle() * 0.16f, i % 3 == 0 ? inside : wall);
            }
            Works.Box(b, -0.46f, 0.2f, 0.04f, 0.3f, 0, 0.75f, wall);
            Works.Box(b, -0.2f, 0.46f, 0.3f, 0.04f, 0, 0.5f, wall);
            return b.Build();
        }
        var floors = kind == 3 ? 2 : 3;
        if (kind is 0 or 3)
        {
            // Whole, more or less: a flat roof with a parapet and a water tank.
            Works.Box(b, 0, 0, 0.5f, 0.5f, 0, 0.94f, wall);
            Works.Box(b, 0, 0, 0.46f, 0.46f, 0.94f, 0.95f, inside);
            foreach (var side in new[] { -0.48f, 0.48f })
            {
                Works.Box(b, side, 0, 0.02f, 0.5f, 0.94f, 1, wall);
                Works.Box(b, 0, side, 0.5f, 0.02f, 0.94f, 1, wall);
            }
            Works.Box(b, 0.18f, -0.15f, 0.12f, 0.12f, 0.95f, 1.16f, inside);
        }
        else
        {
            // Open to the sky: four walls broken at different heights, and the floors between them.
            float[] tall = kind == 1 ? [1f, 0.55f, 0.85f, 0.35f] : [0.45f, 0.95f, 0.6f, 1.05f];
            for (var part = 0; part < 4; part++)
            {
                var at = part * 0.25f - 0.375f;
                float Jag(int wallIndex) => Math.Max(0.2f, tall[wallIndex] - noise.NextSingle() * 0.3f);
                Works.Box(b, -0.47f, at, 0.03f, 0.126f, 0, Jag(0), wall);
                Works.Box(b, 0.47f, at, 0.03f, 0.126f, 0, Jag(1), wall);
                Works.Box(b, at, -0.47f, 0.126f, 0.03f, 0, Jag(2), wall);
                Works.Box(b, at, 0.47f, 0.126f, 0.03f, 0, Jag(3), wall);
            }
            Works.Box(b, -0.12f, 0.1f, 0.34f, 0.36f, 0.30f, 0.34f, inside);
            Works.Box(b, -0.25f, 0.2f, 0.2f, 0.25f, 0.62f, 0.66f, inside);
            Works.Box(b, 0.2f, -0.25f, 0.16f, 0.12f, 0, 0.14f, inside);
        }
        for (var floor = 0; floor < floors; floor++)
            for (var i = 0; i < 4; i++)
            {
                var (at, up) = (i * 0.22f - 0.33f, 0.10f + floor * (0.84f / floors));
                if (kind is 1 or 2 && floor > 0) continue; // the upper walls are not all there
                var high = up + 0.42f / floors;
                foreach (var side in new[] { -0.502f, 0.502f })
                {
                    Works.Box(b, side, at, 0.004f, 0.065f, up, high, glass);
                    Works.Box(b, at, side, 0.065f, 0.004f, up, high, glass);
                }
            }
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
    private Vector2 Slot(Squad s, int i, int full, Ground g)
    {
        var trucks = s.Kind == UnitKind.Trucks;
        // In a city they go in columns, narrow enough for the streets.
        var wide = trucks ? Math.Min(full, _street ? 2 : 5) : Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(full * (_street ? 1f : 4f))));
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
        if (_detail != g.MenPerFigure)
        {
            _detail = g.MenPerFigure;
            _counts.Clear(); // fewer figures after zooming out are not losses
        }
        if (_seen != fight)
        {
            _seen = fight;
            _counts.Clear();
            _fallen.Clear();
            _shown.Clear();
        }
        _street = fight.IsCity;
        Follow(fight, time);
        DrawLanes(fight, g);
        if (fight.IsCity) DrawCity(fight, g);
        DrawPatches(fight, g);
        foreach (var s in fight.Squads)
        {
            if (!s.IsOnField || seen?.Invoke(s) == false) continue;
            var tint = Cloth(s.Army.Faction);
            var full = Math.Max(1, (int)MathF.Ceiling(s.StartMen / (s.Kind == UnitKind.Trucks ? Math.Max(5f, g.MenPerFigure) : g.MenPerFigure)));
            var count = FiguresIn(s, g);
            var house = s.House;
            var roof = house < 0 ? 0 : HouseOf(fight, house) is var (look, tall) && look == 4 ? 0.1f : tall * (look is 0 or 3 ? 0.97f : 0.64f) + 0.05f;
            if (house < 0 && _counts.TryGetValue(s, out var before))
                for (var i = count; i < before && _fallen.Count < 900; i++)
                    _fallen.Add((Where(s) + Spin(Slot(s, i, full, g), Face(s)), Hash(s.Id, i + 900) * MathF.Tau, tint, s.Kind == UnitKind.Trucks));
            _counts[s] = count;
            if (house >= 0) count = Math.Min(count, g.IsNear ? 22 : 4); // the rest are inside

            for (var i = 0; i < count; i++)
            {
                var at = house < 0 ? Where(s) + Spin(Slot(s, i, full, g), Face(s)) : OnRoof(fight.Buildings[house], i, count);
                var where = g.At(at) + new Vector3(0, roof, 0);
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
            var middle = g.At(Where(s)) + new Vector3(0, roof, 0);
            _meshes.Draw(_flag, Matrix4x4.CreateScale(g.FlagSize) * Matrix4x4.CreateTranslation(middle), s.IsRouting ? Vector4.One : tint, unlit: 0.4f);
            if (!selected.Contains(s)) continue;
            var glow = new Vector4(1f, 0.95f, 0.75f, 1);
            _meshes.Draw(_ring, Matrix4x4.CreateScale(48f * g.Scale) * Matrix4x4.CreateTranslation(middle + new Vector3(0, 0.12f * g.Figure, 0)), glow, unlit: 1);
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
        void Dot(Vector2 at, float size, Vector4 color) => _meshes.Draw(_puff, Matrix4x4.CreateScale(new Vector3(size, size * 0.2f, size) * g.Scale) * Matrix4x4.CreateTranslation(g.At(at) + new Vector3(0, 0.08f, 0)), color, unlit: 1);
        for (var row = 0; row < Skirmish.Rows; row++)
            for (var column = 0; column < Skirmish.Columns; column++)
            {
                var at = fight.SlotAt(side, column, row);
                var here = fight.InSlot(side, column, row);
                var hot = hovered == (column, row);
                _meshes.Draw(_ring, Matrix4x4.CreateScale((hot ? 34 : 30) * g.Scale) * Matrix4x4.CreateTranslation(g.At(at) + new Vector3(0, 0.06f, 0)), hot ? paper : here is null ? new Vector4(0.42f, 0.34f, 0.28f, 1) : new Vector4(0.80f, 0.74f, 0.55f, 1), unlit: 1);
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

    /// <summary>Along the edge of a roof, looking out.</summary>
    private static Vector2 OnRoof(Building b, int i, int count)
    {
        var half = b.Size / 2 - new Vector2(5);
        var t = i / (float)Math.Max(1, count) * 4;
        var part = t - MathF.Floor(t);
        return b.Center + ((int)t % 4) switch
        {
            0 => new Vector2(float.Lerp(-half.X, half.X, part), half.Y), 1 => new Vector2(half.X, float.Lerp(half.Y, -half.Y, part)),
            2 => new Vector2(float.Lerp(half.X, -half.X, part), -half.Y), _ => new Vector2(-half.X, float.Lerp(-half.Y, half.Y, part)),
        };
    }

    /// <summary>Which building stands there, and how tall.</summary>
    private static (int Kind, float Tall) HouseOf(Skirmish fight, int n)
    {
        var kind = (int)(Hash(n, 31) * 4.999f);
        // Taller towards the middle of a real city.
        var middle = fight.CityBounds.Max.X > 300 ? 1f - Math.Clamp(MathF.Abs(fight.Buildings[n].Center.X) / 420f, 0, 1) : 0;
        return (kind, kind == 4 ? 0.9f : kind == 3 ? 0.65f + 0.3f * Hash(n, 33) : 0.75f + 0.5f * Hash(n, 32) + 0.5f * middle);
    }

    /// <summary>The field's own roads, cracked but good enough to drive on.</summary>
    private void DrawLanes(Skirmish fight, Ground g)
    {
        foreach (var lane in fight.Lanes)
            for (var i = 1; i < lane.Length; i++)
            {
                var pieces = Math.Max(1, (int)(Vector2.Distance(lane[i - 1], lane[i]) / 30));
                for (var k = 0; k < pieces; k++)
                {
                    var (a, b) = (Vector2.Lerp(lane[i - 1], lane[i], k / (float)pieces), Vector2.Lerp(lane[i - 1], lane[i], (k + 1f) / pieces));
                    var at = (a + b) / 2;
                    if (fight.InCity(at) || fight.OnRoad(at, 14)) continue;
                    var way = b - a;
                    _meshes.Draw(_cube, Matrix4x4.CreateScale(Skirmish.LaneWidth * g.Scale, 0.05f, way.Length() * g.Scale * 1.06f) * Matrix4x4.CreateRotationY(MathF.Atan2(way.X, way.Y) + g.Yaw) * Matrix4x4.CreateTranslation(g.At(at)), new Vector4(0.50f, 0.45f, 0.41f, 1) * (0.96f + 0.08f * Hash(i, k)));
                }
            }
    }

    private static readonly Vector4[] Walls = [new(0.72f, 0.52f, 0.42f, 1), new(0.80f, 0.74f, 0.65f, 1), new(0.64f, 0.61f, 0.58f, 1), new(0.74f, 0.63f, 0.48f, 1), new(0.58f, 0.43f, 0.38f, 1)];

    /// <summary>Pavement, the buildings that still stand on it, and what was left in the streets.</summary>
    private void DrawCity(Skirmish fight, Ground g)
    {
        Matrix4x4 Turn(float by = 0) => Matrix4x4.CreateRotationY(g.Yaw + by);
        var (min, max) = fight.CityBounds;
        int across = (int)MathF.Round((max.X - min.X) / 55), along = (int)MathF.Round((max.Y - min.Y) / 55);
        var tile = new Vector2((max.X - min.X) / across, (max.Y - min.Y) / along);
        for (var i = 0; i < across; i++)
            for (var k = 0; k < along; k++)
            {
                var at = min + tile * new Vector2(i + 0.5f, k + 0.5f);
                var spot = g.At(at) - new Vector3(0, 0.03f, 0);
                _meshes.Draw(_cube, Matrix4x4.CreateScale(tile.X * g.Scale * 1.005f, 0.02f, tile.Y * g.Scale * 1.005f) * Turn() * Matrix4x4.CreateTranslation(spot), new Vector4(0.47f, 0.44f, 0.42f, 1) * (0.97f + 0.05f * Hash(i + 400, k)));
            }
        for (var n = 0; n < fight.Buildings.Count; n++)
        {
            var b = fight.Buildings[n];
            var size = b.Size * g.Scale;
            var foot = g.At(b.Center) - new Vector3(0, 0.02f, 0);
            _meshes.Draw(_cube, Matrix4x4.CreateScale(size.X + 0.22f, 0.05f, size.Y + 0.1f) * Turn() * Matrix4x4.CreateTranslation(foot), new Vector4(0.66f, 0.62f, 0.57f, 1)); // the sidewalk
            var (kind, tall) = HouseOf(fight, n);
            _meshes.Draw(_houses[kind], Matrix4x4.CreateScale(size.X * 0.94f, tall, size.Y * 0.94f) * Turn(MathF.PI * (int)(Hash(n, 34) * 2)) * Matrix4x4.CreateTranslation(foot with { Y = foot.Y + 0.05f }), Walls[(int)(Hash(n, 35) * 4.999f)]);
            if (Hash(n, 36) > 0.5f) continue;
            var curb = new Vector2(Hash(n, 37) > 0.5f ? b.Max.X + 7 : b.Min.X - 7, b.Min.Y + (b.Max.Y - b.Min.Y) * Hash(n, 38));
            _meshes.Draw(_car, Matrix4x4.CreateScale(0.11f) * Turn((Hash(n, 39) - 0.5f) * 0.9f) * Matrix4x4.CreateTranslation(g.At(curb) - new Vector3(0, 0.01f, 0)), Vector4.Lerp(new(0.42f, 0.30f, 0.24f, 1), new(0.45f, 0.50f, 0.52f, 1), Hash(n, 40)));
        }
    }

    private void DrawPatches(Skirmish fight, Ground g)
    {
        for (var n = 0; n < fight.Patches.Count; n++)
        {
            var p = fight.Patches[n];
            var small = !g.IsNear;
            switch (p.Kind)
            {
                case PatchKind.Woods:
                    var trees = small ? 5 : (int)(p.Radius * p.Radius / 190f);
                    for (var i = 0; i < trees; i++)
                    {
                        var far = MathF.Sqrt(Hash(n * 50 + 7, i)) * p.Radius;
                        var turn = Hash(n * 50 + 8, i) * MathF.Tau;
                        var size = (small ? 0.34f : 1.9f * g.Scale) * (0.75f + 0.5f * Hash(n, i));
                        _meshes.Draw(_tree, Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Ruins:
                    var homes = small ? 3 : (int)(p.Radius * p.Radius / 480f);
                    for (var i = 0; i < homes; i++)
                    {
                        var turn = i * 2.4f + n;
                        var far = MathF.Sqrt((i + 0.5f) / homes) * p.Radius * 0.9f;
                        _meshes.Draw(_ruin, Matrix4x4.CreateScale((small ? 0.25f : 1.5f * g.Scale) * (0.8f + 0.6f * Hash(n + 90, i))) * Matrix4x4.CreateRotationY(MathF.Floor(Hash(n + 91, i) * 4) * MathF.PI / 2 + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Fort when !fight.IsCity:
                    for (var i = 0; i < 14; i++)
                    {
                        if (i % 7 == 3) continue; // the gates
                        var turn = i * MathF.Tau / 14;
                        _meshes.Draw(_wall, Matrix4x4.CreateScale(p.Radius / 24f * g.Scale, small ? 0.33f : 0.13f, 0.1f) * Matrix4x4.CreateRotationY(turn + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * p.Radius)));
                    }
                    break;
            }
        }
    }
}
