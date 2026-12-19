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
    public bool IsNear => MenPerFigure < 3;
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
    private bool _street;
    private float _detail;
    private readonly Dictionary<Squad, int> _counts = new();

    /// <summary>What has to be remembered about one battle while it lasts. There can be several at once.</summary>
    private sealed class Scene
    {
        public readonly List<(Vector2 At, float Turn, Vector4 Tint, bool Truck)> Fallen = new();
        public float Last;
        public Handle<Mesh>? Streets;
        public Handle<Mesh>[] Plates = [];
        public Lot[][] Lots = [];
    }

    /// <summary>One building of a block, or what is left of it. Turn is in field directions.</summary>
    private readonly record struct Lot(Vector2 At, float Size, float Turn, int Kind, float Tall, Vector4 Color)
    {
        public float Roof => Kind == 4 ? 0.12f : Tall * (Kind is 0 or 3 ? 0.97f : 0.64f) + 0.02f;
    }

    private readonly Dictionary<Skirmish, Scene> _scenes = new();
    private Scene _scene = new();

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

    private static int FiguresIn(Squad s, Ground g) => (int)MathF.Ceiling(s.Men / (s.IsVehicle ? Math.Max(5f, g.MenPerFigure) : g.MenPerFigure));

    /// <summary>Where each figure of a squad stands, in metres from its middle, before turning.</summary>
    private Vector2 Slot(Squad s, int i, int full, Ground g)
    {
        var trucks = s.IsVehicle;
        // In a city they go in columns, narrow enough for the streets.
        var wide = trucks ? Math.Min(full, _street ? 1 : 5) : _street ? Math.Min(full, 4) : Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(full * 4f)));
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

    /// <summary>Where a squad is drawn: it glides between the steps of the rules.</summary>
    public Vector2 Where(Squad s) => _shown.TryGetValue(s, out var x) ? x.At : s.Position;
    private float Face(Squad s) => _shown.TryGetValue(s, out var x) ? x.Turn : s.Facing;

    private void Follow(Skirmish fight, float time)
    {
        var t = 1f - MathF.Exp(-9f * Math.Clamp(time - _scene.Last, 0, 1));
        _scene.Last = time;
        foreach (var s in fight.Squads)
        {
            var (at, turn) = _shown.TryGetValue(s, out var x) && Vector2.Distance(x.At, s.Position) < 60 ? x : (s.Position, s.Facing);
            _shown[s] = (Vector2.Lerp(at, s.Position, t), turn + MathF.IEEERemainder(s.Facing - turn, MathF.Tau) * t);
        }
    }

    private void Forget(Skirmish fight)
    {
        var scene = _scenes[fight];
        _scenes.Remove(fight);
        if (scene.Streets is { } streets) _meshes.Destroy(streets);
        foreach (var plate in scene.Plates) _meshes.Destroy(plate);
        foreach (var s in fight.Squads)
        {
            _shown.Remove(s);
            _counts.Remove(s);
        }
    }

    public void Draw(Skirmish fight, Ground g, IReadOnlySet<Squad> selected, float time, Func<Squad, bool>? seen = null)
    {
        if (_detail != g.MenPerFigure)
        {
            _detail = g.MenPerFigure;
            _counts.Clear(); // fewer figures after zooming out are not losses
        }
        if (!_scenes.TryGetValue(fight, out _scene!))
        {
            foreach (var old in _scenes.Keys.Where(f => f.Winner is not null).ToArray()) Forget(old);
            _scenes[fight] = _scene = fight.IsCity ? BuildTown(fight) : new Scene();
        }
        _street = fight.IsCity;
        Follow(fight, time);
        foreach (var river in fight.Rivers) DrawStrip(river, Skirmish.RiverWidth * 0.8f, 0.01f, new(0.32f, 0.53f, 0.66f, 1), fight, g);
        foreach (var lane in fight.Lanes) DrawStrip(lane, Skirmish.LaneWidth, 0.02f, Asphalt * 1.12f, fight, g);
        foreach (var road in fight.Roads) DrawInterstate(road, fight, g);
        if (fight.IsCity) DrawCity(fight, g, seen);
        DrawPatches(fight, g);
        foreach (var s in fight.Squads)
        {
            if (!s.IsOnField || seen?.Invoke(s) == false) continue;
            var tint = Cloth(s.Army.Faction);
            var full = Math.Max(1, (int)MathF.Ceiling(s.StartMen / (s.IsVehicle ? Math.Max(5f, g.MenPerFigure) : g.MenPerFigure)));
            var count = FiguresIn(s, g);
            var block = s.Block;
            var lots = block < 0 ? null : LotsOf(s, fight);
            var roof = lots is null ? 0 : lots.Max(l => l.Roof);
            if (block < 0 && _counts.TryGetValue(s, out var before))
                for (var i = count; i < before && _scene.Fallen.Count < 900; i++)
                    _scene.Fallen.Add((Where(s) + Spin(Slot(s, i, full, g), Face(s)), Hash(s.Id, i + 900) * MathF.Tau, tint, s.IsVehicle));
            _counts[s] = count;
            if (lots is not null) count = Math.Min(count, g.IsNear ? 34 : 6); // the rest are inside

            for (var i = 0; i < count; i++)
            {
                var at = lots is null ? Where(s) + Spin(Slot(s, i, full, g), Face(s)) : OnRoof(lots[i % lots.Length], s, i);
                var where = g.At(at) + new Vector3(0, lots is null ? 0 : lots[i % lots.Length].Roof, 0);
                var step = s.IsMoving && !s.IsVehicle ? MathF.Abs(MathF.Sin(time * 9f + i * 1.7f)) * 0.22f : 0;
                var kick = 0f;
                if (s.Target is { } foe)
                {
                    var beat = time * (s.IsVehicle ? 2.6f : 0.55f) + Hash(s.Id, i);
                    var phase = beat - MathF.Floor(beat);
                    var muzzle = where + Turned(new Vector3(s.IsVehicle ? 0 : 0.2f, s.IsVehicle ? 2.6f : 1.28f, 1.35f), Face(s) + g.Yaw) * g.Figure;
                    if (phase < 0.10f)
                    {
                        kick = 0.12f;
                        _meshes.Draw(_puff, Matrix4x4.CreateScale(0.36f * g.Figure) * Matrix4x4.CreateTranslation(muzzle), new Vector4(1, 0.82f, 0.35f, 1), unlit: 1);
                    }
                    if (phase < 0.22f)
                    {
                        var hit = g.At(Where(foe) + Spin(Slot(foe, (int)(Hash(i, (int)beat) * 12), 12, g), Face(foe))) + new Vector3(0, g.Figure, 0);
                        Streak(Vector3.Lerp(muzzle, hit, phase / 0.22f), hit - muzzle, g.Figure * (s.IsVehicle ? 1.5f : 1f));
                    }
                    else if (phase < 0.75f && i % 2 == 0)
                    {
                        // Smoke rises from the line and thins out.
                        var t = (phase - 0.22f) / 0.53f;
                        _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * 0.75f * MathF.Sin(MathF.PI * (0.15f + 0.85f * t))) * Matrix4x4.CreateTranslation(muzzle + new Vector3(0.3f * t, 1.9f * t, 0) * g.Figure), new Vector4(0.90f, 0.86f, 0.78f, 1), unlit: 0.6f);
                    }
                }
                if (s.IsMoving && s.IsVehicle)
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
        foreach (var (at, turn, tint, truck) in _scene.Fallen)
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

    private static readonly Vector4 Asphalt = new(0.40f, 0.38f, 0.38f, 1), Sidewalk = new(0.66f, 0.62f, 0.56f, 1);

    /// <summary>The buildings a squad is spread over: those of its block nearest to where it gathers.</summary>
    private Lot[] LotsOf(Squad s, Skirmish fight)
    {
        var all = _scene.Lots[s.Block];
        if (all.Length == 0) return [new Lot(s.Position, 20, 0, 4, 0.9f, Sidewalk)];
        var (block, spot) = (fight.Blocks[s.Block], s.Position);
        // At the edge facing the enemy, if there is one.
        if (s.Target is { } foe) spot += Vector2.Normalize(foe.Position - spot) * MathF.Sqrt(block.Area) * 0.4f;
        return all.OrderBy(l => Vector2.DistanceSquared(l.At, spot)).Take(Math.Max(3, all.Length / block.Spots.Count)).Take(8).ToArray();
    }

    /// <summary>Along the front of a roof, looking out.</summary>
    private static Vector2 OnRoof(Lot lot, Squad s, int i)
    {
        var face = s.Target is { } foe ? MathF.Atan2(foe.Position.X - lot.At.X, foe.Position.Y - lot.At.Y) : s.Facing;
        // The side of the roof that looks that way.
        face = lot.Turn + MathF.Round((face - lot.Turn) / (MathF.PI / 2)) * MathF.PI / 2;
        return lot.At + Spin(new Vector2((Hash(s.Id, i + 60) - 0.5f) * lot.Size * 0.8f, lot.Size * (0.40f - 0.25f * Hash(s.Id, i + 160))), face);
    }

    private static readonly Vector4[] Walls = [new(0.72f, 0.52f, 0.42f, 1), new(0.80f, 0.74f, 0.65f, 1), new(0.64f, 0.61f, 0.58f, 1), new(0.74f, 0.63f, 0.48f, 1), new(0.58f, 0.43f, 0.38f, 1), new(0.55f, 0.53f, 0.54f, 1)];

    /// <summary>The town as one piece of ground, in field metres, and the buildings of every block.</summary>
    private Scene BuildTown(Skirmish fight)
    {
        var b = new MeshBuilder();
        foreach (var street in fight.Streets) Strip(b, street.Line, street.Width + 4, 0, Asphalt);
        // What is left of the paint on the main streets.
        var n = 0;
        foreach (var street in fight.Streets)
            for (var i = 1; i < street.Line.Length && street.Width > 34; i++)
                if (Hash(n++, 77) > 0.35f) Strip(b, [street.Line[i - 1], Vector2.Lerp(street.Line[i - 1], street.Line[i], 0.5f)], 1.4f, 0.012f, new(0.74f, 0.62f, 0.34f, 1));
        var scene = new Scene { Streets = _meshes.Create(b.Build(), "streets"), Lots = new Lot[fight.Blocks.Count][], Plates = new Handle<Mesh>[fight.Blocks.Count] };
        var downtown = fight.Blocks.Count > 11;
        for (var k = 0; k < fight.Blocks.Count; k++)
        {
            var block = fight.Blocks[k];
            b = new MeshBuilder();
            b.AddPolygon([block.Corners], 0, Vector4.One);
            scene.Plates[k] = _meshes.Create(b.Build(), "block");
            scene.Lots[k] = Build(block, k, downtown ? Math.Clamp(1 - (block.Center - new Vector2(0, -110)).Length() / 480f, 0, 1) : 0).ToArray();
        }
        return scene;
    }

    /// <summary>Fill a block with buildings, square to its longest side: big ones where they fit, small ones in the corners.</summary>
    private static IEnumerable<Lot> Build(Block block, int seed, float downtown)
    {
        var longest = Enumerable.Range(0, block.Corners.Length).Select(i => block.Corners[(i + 1) % block.Corners.Length] - block.Corners[i]).MaxBy(e => e.LengthSquared());
        var turn = MathF.Atan2(longest.X, longest.Y);
        var corners = block.Corners.Select(c => Spin(c - block.Center, -turn)).ToArray();
        var (min, max) = (corners.Aggregate(Vector2.Min) + new Vector2(4), corners.Aggregate(Vector2.Max) - new Vector2(4));
        var (across, deep) = (Math.Max(1, (int)MathF.Round((max.X - min.X) / 40)), Math.Max(1, (int)MathF.Round((max.Y - min.Y) / 40)));
        var size = Math.Min((max.X - min.X) / across, (max.Y - min.Y) / deep);
        var step = new Vector2((max.X - min.X) / across, (max.Y - min.Y) / deep);
        var id = seed * 97;
        for (var x = 0; x < across; x++)
            for (var y = 0; y < deep; y++)
            {
                var at = min + step * new Vector2(x + 0.5f, y + 0.5f);
                if (Fits(at, size)) { if (Make(at, size, ++id) is { } lot) yield return lot; continue; }
                for (var q = 0; q < 4; q++)
                {
                    var part = at + step * new Vector2(q % 2 - 0.5f, q / 2 - 0.5f) / 2;
                    if (Fits(part, size / 2) && Make(part, size / 2, ++id) is { } small) yield return small;
                }
            }

        bool Fits(Vector2 at, float wide)
        {
            var h = wide / 2 - 1;
            foreach (var c in new Vector2[] { new(-h, -h), new(h, -h), new(h, h), new(-h, h) }) if (!block.Contains(block.Center + Spin(at + c, turn))) return false;
            return true;
        }

        Lot? Make(Vector2 at, float wide, int n)
        {
            var place = block.Center + Spin(at, turn);
            var courtyard = Vector2.Distance(block.Edge(place), place) > wide * 0.9f;
            if (Hash(n, 30) < (courtyard ? 0.55f : 0.07f)) return null; // a yard, or an empty lot
            var kind = (int)(Hash(n, 31) * 4.8f);
            var tall = kind switch
            {
                4 => 0.9f,
                3 => 0.5f + 0.3f * Hash(n, 33),
                _ => 0.6f + 0.5f * Hash(n, 32) + downtown * (0.35f + (Hash(n, 36) > 0.72f ? 1.5f * Hash(n, 37) : 0)), // here and there a tower
            };
            return new Lot(place, wide, turn, kind, wide < 24 ? tall * 0.75f : tall, Walls[(int)(Hash(n, 35) * 5.999f)]);
        }
    }

    /// <summary>A flat band along a line, in field metres.</summary>
    private static void Strip(MeshBuilder b, Vector2[] line, float width, float above, Vector4 color)
    {
        for (var i = 1; i < line.Length; i++)
        {
            var way = Vector2.Normalize(line[i] - line[i - 1]);
            var side = new Vector2(-way.Y, way.X) * width / 2;
            // A little longer than it is, so that bends and crossings close.
            var (from, to) = (line[i - 1] - way * Math.Min(width / 3, 12), line[i] + way * Math.Min(width / 3, 12));
            if (above > 0) (from, to) = (line[i - 1], line[i]);
            Vector3 P(Vector2 p) => new(p.X, above, p.Y);
            b.AddTriangle(P(from + side), P(to + side), P(to - side), color);
            b.AddTriangle(P(from + side), P(to - side), P(from - side), color);
        }
    }

    /// <summary>A road or river across open country, following the land.</summary>
    private void DrawStrip(Vector2[] line, float width, float above, Vector4 color, Skirmish fight, Ground g)
    {
        for (var i = 1; i < line.Length; i++)
        {
            var pieces = Math.Max(1, (int)(Vector2.Distance(line[i - 1], line[i]) / 50));
            for (var k = 0; k < pieces; k++)
            {
                var (a, b) = (Vector2.Lerp(line[i - 1], line[i], k / (float)pieces), Vector2.Lerp(line[i - 1], line[i], (k + 1f) / pieces));
                var way = b - a;
                _meshes.Draw(_cube, Matrix4x4.CreateScale(width * g.Scale, 0.02f, (way.Length() + width * 0.3f) * g.Scale) * Matrix4x4.CreateRotationY(MathF.Atan2(way.X, way.Y) + g.Yaw) * Matrix4x4.CreateTranslation(g.At((a + b) / 2) + new Vector3(0, above, 0)), color);
            }
        }
    }

    /// <summary>Two carriageways and what is left of the line between them.</summary>
    private void DrawInterstate(Vector2[] road, Skirmish fight, Ground g)
    {
        DrawStrip(road, Skirmish.RoadWidth, 0.035f, Asphalt, fight, g);
        for (var i = 1; i < road.Length; i++)
        {
            var way = road[i] - road[i - 1];
            foreach (var part in new[] { 0.25f, 0.75f })
                _meshes.Draw(_cube, Matrix4x4.CreateScale(1.6f * g.Scale, 0.02f, way.Length() * 0.3f * g.Scale) * Matrix4x4.CreateRotationY(MathF.Atan2(way.X, way.Y) + g.Yaw) * Matrix4x4.CreateTranslation(g.At(Vector2.Lerp(road[i - 1], road[i], part)) + new Vector3(0, 0.048f, 0)), new(0.85f, 0.66f, 0.25f, 1));
        }
    }

    /// <summary>Streets, blocks in the colour of whoever holds them, the buildings, and what was left in the streets.</summary>
    private void DrawCity(Skirmish fight, Ground g, Func<Squad, bool>? seen)
    {
        var ground = g.At(new Vector2(0, -110)) with { X = g.Center.X, Z = g.Center.Y };
        Matrix4x4 Laid(float above) => Matrix4x4.CreateScale(g.Scale, 1, g.Scale) * Matrix4x4.CreateRotationY(g.Yaw) * Matrix4x4.CreateTranslation(ground + new Vector3(0, above, 0));
        _meshes.Draw(_scene.Streets!.Value, Laid(0.03f), Vector4.One);
        for (var k = 0; k < fight.Blocks.Count; k++)
        {
            var color = Sidewalk;
            foreach (var s in fight.Squads) if (s.Block == k && s.IsOnField && seen?.Invoke(s) != false) color = Vector4.Lerp(Sidewalk, Cloth(s.Army.Faction), 0.6f);
            _meshes.Draw(_scene.Plates[k], Laid(0.06f), color);
            foreach (var lot in _scene.Lots[k])
                _meshes.Draw(_houses[lot.Kind], Matrix4x4.CreateScale(lot.Size * 0.93f * g.Scale, lot.Tall, lot.Size * 0.93f * g.Scale) * Matrix4x4.CreateRotationY(g.Yaw + lot.Turn) * Matrix4x4.CreateTranslation(g.At(lot.At) with { Y = ground.Y + 0.06f }), lot.Color);
            if (!g.IsNear) continue;
            for (var c = 0; c < 3; c++)
            {
                if (Hash(k * 5 + c, 36) > 0.6f) continue;
                var (from, to) = (fight.Blocks[k].Corners[c], fight.Blocks[k].Corners[(c + 1) % fight.Blocks[k].Corners.Length]);
                var along = to - from;
                var curb = Vector2.Lerp(from, to, 0.15f + 0.7f * Hash(k * 5 + c, 38));
                curb += Vector2.Normalize(curb - fight.Blocks[k].Center) * 5;
                _meshes.Draw(_car, Matrix4x4.CreateScale(0.11f) * Matrix4x4.CreateRotationY(g.Yaw + MathF.Atan2(along.X, along.Y) + (Hash(k * 5 + c, 39) - 0.5f) * 0.9f) * Matrix4x4.CreateTranslation(g.At(curb) with { Y = ground.Y + 0.04f }), Vector4.Lerp(new(0.42f, 0.30f, 0.24f, 1), new(0.45f, 0.50f, 0.52f, 1), Hash(k, 40 + c)));
            }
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
