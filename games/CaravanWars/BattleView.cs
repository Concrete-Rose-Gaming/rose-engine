using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>Where a battlefield lies in the world: its middle, which way the attack comes from, and its size.</summary>
/// <param name="From">World direction (x, z) of the attacking side, as a unit vector.</param>
/// <param name="Scale">World units per metre of the field.</param>
/// <param name="Shrink">How much smaller than on the normal field everything is drawn.</param>
/// <param name="Figure">World units per metre of a soldier. Larger than the ground's scale, or nobody would see them.</param>
/// <param name="Every">Draw one soldier in so many: from far away they are drawn larger, and fewer.</param>
public readonly record struct Ground(Vector2 Center, Vector2 From, float Scale, float Shrink, float Figure, int Every, Func<Vector2, float> Height)
{
    public float Yaw => MathF.Atan2(From.X, From.Y);
    public Vector2 Flat(Vector2 p) => Center + (new Vector2(From.Y, -From.X) * p.X + From * p.Y) * Scale;
    public Vector3 At(Vector2 p)
    {
        var flat = Flat(p);
        return new Vector3(flat.X, Height(flat), flat.Y);
    }
    /// <summary>Close up every soldier is drawn; further away a few larger figures stand for a squad.</summary>
    public bool IsNear => Every == 1;
    /// <summary>How high aircraft fly, in world units: over the roofs, and not out of sight.</summary>
    public float Altitude => Math.Clamp(13f * Figure, 2.9f * Shrink, 5f * Shrink);
    public float FlagSize => Figure * (IsNear ? 1.7f : Every < 4 ? 1.25f : 1f);
}

/// <summary>Draws soldiers, vehicles, aircraft, gunfire and the ground they fight over.</summary>
public sealed class BattleView
{
    private readonly MeshBatch _meshes;
    private readonly Figure[] _figures;
    private readonly Handle<Mesh> _tree, _ruin, _wall, _cube, _puff, _ring, _flag, _fallenMesh, _fallenFace, _face;
    private readonly Handle<Mesh>[] _houses;
    private readonly Handle<Mesh> _car, _rotor, _shadow;

    /// <summary>What has to be remembered about one battle while it lasts. There can be several at once.</summary>
    private sealed class Scene
    {
        public float Last, Drawn;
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
    private readonly SoldierRig _rig;
    /// <summary>How each soldier is moving, as drawn: the step it is in, how fast it goes, how far its rifle is up.</summary>
    private sealed class Gait { public float Phase, Speed, Aim, Crouch, Walked; public Vector2 Last; public bool Seen; }
    private readonly Dictionary<Soldier, Gait> _gaits = new();
    /// <summary>When a soldier was first seen dead, so that it falls once.</summary>
    private readonly Dictionary<Soldier, float> _fellAt = new();
    private float _dt;
    /// <summary>Aircraft wait on the ground while the armies set up, and take off when it starts: 0 to 1.</summary>
    private float _airborne;

    private readonly SoldierModels? _soldiers;
    private readonly VehicleModels? _vehicles;
    /// <summary>The renderer casts real shadows: no painted shadow under aircraft.</summary>
    public bool RealShadows { get; set; }
    /// <summary>Where the camera is, for choosing how much detail each soldier gets.</summary>
    public Vector3 Eye { get; set; }

    public BattleView(MeshBatch meshes, ModelBatch? models = null, Rose.Assets.AssetStore? assets = null)
    {
        _meshes = meshes;
        if (models is not null && assets is not null)
        {
            _soldiers = new SoldierModels(assets, models);
            if (!_soldiers.Ready) _soldiers = null;
            _vehicles = new VehicleModels(assets, models);
            if (!_vehicles.Ready) _vehicles = null;
        }
        _figures = UnitFigures.BuildAll(meshes);
        _rig = new SoldierRig(meshes);
        _rotor = UnitFigures.BuildRotor(meshes);
        _shadow = Works.BuildDot(meshes);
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
        _fallenMesh = meshes.Create(b.Build(), "fallen");
        b = new MeshBuilder();
        Works.Box(b, 0, 0.95f, 0.17f, 0.2f, 0, 0.3f, Vector4.One);
        _fallenFace = meshes.Create(b.Build(), "fallen face");
        _face = UnitFigures.BuildFace(meshes);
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
                // Proud of the wall by more than a shadow texel, so light and depth can tell glass from brick.
                foreach (var side in new[] { -0.507f, 0.507f })
                {
                    Works.Box(b, side, at, 0.007f, 0.065f, up, high, glass);
                    Works.Box(b, at, side, 0.065f, 0.007f, up, high, glass);
                }
            }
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

    private static Vector2 Spin(Vector2 v, float turn)
    {
        var (s, c) = MathF.SinCos(turn);
        return new Vector2(v.X * c + v.Y * s, v.Y * c - v.X * s);
    }

    private readonly Dictionary<Squad, Vector2> _shown = new();
    private readonly Dictionary<Soldier, (Vector2 At, float Turn, float High)> _people = new();

    /// <summary>The middle of a squad as drawn: it glides between the steps of the rules.</summary>
    public Vector2 Where(Squad s) => _shown.TryGetValue(s, out var at) ? at : s.Position;

    private void Follow(Skirmish fight, float time)
    {
        var t = 1f - MathF.Exp(-9f * Math.Clamp(time - _scene.Last, 0, 1));
        _scene.Last = time;
        foreach (var s in fight.Squads)
        {
            if (!s.IsOnField) continue;
            var (sum, count) = (Vector2.Zero, 0);
            foreach (var m in s.Soldiers)
            {
                if (m.IsDead && _people.ContainsKey(m)) continue; // they lie where they fell
                var high = m.IsIndoors ? RoofAt(s.Block, m.Position) : 0;
                var (at, turn, up) = _people.TryGetValue(m, out var x) && Vector2.Distance(x.At, m.Position) < 40 ? x : (m.Position, m.Facing, high);
                _people[m] = (at, turn, up) = (Vector2.Lerp(at, m.Position, t), turn + MathF.IEEERemainder(m.Facing - turn, MathF.Tau) * t, float.Lerp(up, high, t * 0.5f));
                if (!m.IsDead) (sum, count) = (sum + at, count + 1);
            }
            if (count > 0) _shown[s] = sum / count;
        }
    }

    /// <summary>How high the houses are at some place in a block. Between them people are in the yard.</summary>
    private float RoofAt(int block, Vector2 at)
    {
        if (block < 0) return 0;
        foreach (var lot in _scene.Lots[block])
        {
            var off = Spin(at - lot.At, -lot.Turn);
            if (MathF.Abs(off.X) < lot.Size * 0.48f && MathF.Abs(off.Y) < lot.Size * 0.48f) return lot.Roof;
        }
        return 0;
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
            foreach (var m in s.Soldiers)
            {
                _people.Remove(m);
                _gaits.Remove(m);
                _fellAt.Remove(m);
            }
        }
    }

    public void Draw(Skirmish fight, Ground g, IReadOnlySet<Squad> selected, float time, Func<Squad, bool>? seen = null)
    {
        if (!_scenes.TryGetValue(fight, out _scene!))
        {
            foreach (var old in _scenes.Keys.Where(f => f.Winner is not null).ToArray()) Forget(old);
            _scenes[fight] = _scene = fight.IsCity ? BuildTown(fight) : new Scene();
        }
        Follow(fight, time);
        _soldiers?.BeginFrame();
        _dt = Math.Clamp(time - _scene.Drawn, 0, 0.1f);
        _scene.Drawn = time;
        _airborne = Math.Clamp(fight.Time / 3.5f, 0, 1);
        _airborne *= _airborne * (3 - 2 * _airborne);
        foreach (var river in fight.Rivers) DrawStrip(river, Skirmish.RiverWidth * 0.8f, 0.01f, new(0.32f, 0.53f, 0.66f, 1), fight, g);
        foreach (var lane in fight.Lanes) DrawStrip(lane, Skirmish.LaneWidth, 0.02f, Asphalt * 1.12f, fight, g);
        foreach (var road in fight.Roads) DrawInterstate(road, fight, g);
        if (fight.IsCity) DrawCity(fight, g, seen);
        DrawPatches(fight, g);
        foreach (var s in fight.Squads)
        {
            var tint = Cloth(s.Army.Faction);
            var there = s.IsOnField && seen?.Invoke(s) != false;
            var highest = 0f;
            foreach (var m in s.Soldiers)
            {
                if (!_people.TryGetValue(m, out var shown)) continue;
                if (m.IsDead)
                {
                    if (s.IsVehicle) DrawWreck(m, shown.At, shown.Turn + g.Yaw, g, time);
                    else if (g.Every <= 2)
                    {
                        if (!_fellAt.TryGetValue(m, out var fell)) _fellAt[m] = fell = _gaits.ContainsKey(m) ? time : time - 10;
                        var gait = _gaits.GetValueOrDefault(m);
                        var pose = new Pose(gait?.Phase ?? Hash(m.Id, 75) * MathF.Tau, 0, 0, gait?.Crouch ?? 0, gait?.Aim ?? 0, 0, 0, Math.Clamp((time - fell) / 1.1f, 0.001f, 1), Hash(m.Id, 72) > 0.65f, time - fell);
                        var lying = Matrix4x4.CreateScale(g.Figure * Height(m)) * Matrix4x4.CreateRotationY(shown.Turn + g.Yaw) * Matrix4x4.CreateTranslation(g.At(shown.At) + new Vector3(0, shown.High * g.Shrink, 0));
                        if (_soldiers?.Has(s.Kind) == true)
                            _soldiers.Draw(s.Kind, IsWoman(m), lying, pose, tint * new Vector4(0.8f, 0.8f, 0.8f, 1), UnitFigures.ToneOf(s.Army.Faction, Hash(m.Id, 71)), Detail(lying.Translation, g));
                        else
                            _rig.Draw(s.Kind, lying, pose, tint * new Vector4(0.8f, 0.8f, 0.8f, 1), UnitFigures.ToneOf(s.Army.Faction, Hash(m.Id, 71)));
                    }
                    continue;
                }
                highest = Math.Max(highest, shown.High);
                if (there && (s.IsVehicle ? m.Id % Math.Min(2, g.Every) : g.Every <= 2 ? 0 : m.Id % g.Every) == 0) DrawOne(m, shown, tint, g, time);
            }
            if (!there) continue;
            var middle = g.At(Where(s)) + new Vector3(0, s.Flies ? Lift(s, g) : highest * g.Shrink, 0);
            _meshes.Draw(_flag, Matrix4x4.CreateScale(g.FlagSize) * Matrix4x4.CreateTranslation(middle), s.IsRouting ? Vector4.One : tint, unlit: 0.4f);
            if (!selected.Contains(s)) continue;
            var glow = new Vector4(1f, 0.95f, 0.75f, 1);
            _meshes.Draw(_ring, Matrix4x4.CreateScale(48f * g.Scale) * Matrix4x4.CreateTranslation(middle + new Vector3(0, 0.12f * g.Figure, 0)), glow, unlit: 1);
        }
    }

    /// <summary>Burnt out, and still smoking. An aircraft lies on its side.</summary>
    private void DrawWreck(Soldier m, Vector2 at, float turn, Ground g, float time)
    {
        var where = g.At(at);
        var tilt = m.Squad.Flies ? Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateRotationX(0.25f) : Matrix4x4.Identity;
        var burnt = new Vector4(0.25f, 0.21f, 0.20f, 1);
        var placed = Matrix4x4.CreateScale(g.Figure) * tilt * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(where);
        if (_vehicles?.Has(m.Squad.Kind) == true) _vehicles.Draw(m, m.Squad.Kind, placed, burnt, null, 0, burnt, Detail(where, g));
        else UnitFigures.Draw(_meshes, _figures[(int)m.Squad.Kind], placed, default, burnt);
        for (var i = 0; i < 3; i++)
        {
            var t = time * 0.22f + i / 3f + Hash(m.Id, 5);
            t -= MathF.Floor(t);
            _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * (0.8f + 2.2f * t) * MathF.Sin(MathF.PI * (0.12f + 0.88f * t))) * Matrix4x4.CreateTranslation(where + new Vector3(2.2f * t, 1.5f + 9f * t, 0) * g.Figure), new Vector4(0.24f, 0.22f, 0.22f, 1) * (1 + 0.8f * t), unlit: 0.6f);
        }
    }

    /// <summary>About one in four soldiers is a woman.</summary>
    private static bool IsWoman(Soldier m) => Hash(m.Id, 73) < 0.25f;

    /// <summary>People differ in height: 0.94 to 1.04 of the model's own.</summary>
    private static float Height(Soldier m) => 0.94f + 0.1f * Hash(m.Id, 74);

    /// <summary>Full detail up close, simpler copies further away (by distance in the soldiers' own metres).</summary>
    private int Detail(Vector3 at, Ground g)
    {
        var d = Vector3.Distance(at, Eye) / Math.Max(g.Figure, 1e-4f);
        return d < 28 ? 0 : d < 85 ? 1 : 2;
    }

    /// <summary>How high a whole squad is, for what is written over it.</summary>
    public float Lift(Squad s, Ground g) => s.Flies ? g.Altitude * _airborne : 0;

    /// <summary>How far above the ground someone is drawn: on a roof, or in the air.</summary>
    private float Above(Soldier m, float high, Ground g, float time) => m.Squad.Flies ? (g.Altitude + MathF.Sin(time * 1.3f + m.Id) * 0.8f * g.Figure) * _airborne : high * g.Shrink;

    /// <summary>One soldier or vehicle, with the smoke and dust that go with what it is doing.</summary>
    private void DrawOne(Soldier m, (Vector2 At, float Turn, float High) shown, Vector4 tint, Ground g, float time)
    {
        var truck = m.Squad.IsVehicle;
        var face = shown.Turn + g.Yaw;
        var flies = m.Squad.Flies;
        var where = g.At(shown.At) + new Vector3(0, Above(m, shown.High, g, time), 0);
        var step = m.IsMoving && !truck ? MathF.Abs(MathF.Sin(time * 9f + m.Id * 1.7f)) * 0.22f : 0;
        var kick = 0f;
        var phase = 1f;
        if (m.Aim is { } aimed && _people.ContainsKey(aimed))
        {
            var beat = time * (truck ? 2.6f : 0.55f) + Hash(m.Id, 1);
            phase = beat - MathF.Floor(beat);
            if (phase < 0.10f) kick = 0.12f;
        }
        Vector3? rigged = null;
        if (!truck && g.Every <= 2)
        {
            // Close enough to see arms and legs.
            if (!_gaits.TryGetValue(m, out var gait)) _gaits[m] = gait = new Gait();
            var moved = gait.Seen ? Vector2.Distance(shown.At, gait.Last) * g.Scale / g.Figure : 0; // in the soldier's own metres
            (gait.Last, gait.Seen) = (shown.At, true);
            var ease = 1 - MathF.Exp(-8 * _dt);
            gait.Speed += ((_dt > 0 ? moved / _dt : 0) - gait.Speed) * ease;
            var run = Math.Clamp((gait.Speed - 1.25f) / 0.7f, 0, 1);
            gait.Phase = (gait.Phase + moved / (1.35f + 0.5f * run) * MathF.PI) % MathF.Tau;
            gait.Walked = (gait.Walked + moved) % 10000f;
            var squad = m.Squad;
            gait.Aim += ((m.Aim is not null && !squad.IsRouting ? 1 : 0) - gait.Aim) * (1 - MathF.Exp(-6 * _dt));
            gait.Crouch += ((squad.IsHidden || (squad.DugIn > 0.4f && !m.IsMoving && !m.IsIndoors) ? 1 : 0) - gait.Crouch) * (1 - MathF.Exp(-3 * _dt));
            var stride = Math.Clamp(gait.Speed / 0.45f, 0, 1);
            var pose = new Pose(gait.Phase, stride, run, gait.Crouch, gait.Aim, kick / 0.12f, squad.IsRouting ? 1 : 0, 0, false, time + m.Id * 0.37f, gait.Walked);
            var tone = UnitFigures.ToneOf(squad.Army.Faction, Hash(m.Id, 71));
            if (_soldiers?.Has(squad.Kind) == true)
            {
                var body = Matrix4x4.CreateScale(g.Figure * Height(m)) * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where);
                rigged = _soldiers.Draw(squad.Kind, IsWoman(m), body, pose, tint, tone, Detail(where, g));
            }
            else rigged = _rig.Draw(squad.Kind, Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where), pose, tint, tone);
        }
        var modelled = false;
        if (truck && _vehicles?.Has(m.Squad.Kind) == true)
        {
            Vector3? aimAt = m.Aim is { } aimed2 && _people.TryGetValue(aimed2, out var seen2) ? g.At(seen2.At) : null;
            Matrix4x4 body;
            if (flies)
            {
                var turning = MathF.IEEERemainder(m.Facing - shown.Turn, MathF.Tau);
                var lean = Matrix4x4.CreateRotationZ(Math.Clamp(-turning * 1.6f, -0.9f, 0.9f)) * Matrix4x4.CreateRotationX(m.IsMoving && !Rules.Of(m.Squad.Kind).Circles ? 0.20f : 0.04f);
                body = Matrix4x4.CreateScale(g.Figure) * lean * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where);
            }
            else body = Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where);
            var spin = flies ? (_airborne > 0.05f ? time + m.Id : 0) : 0;
            rigged = _vehicles.Draw(m, m.Squad.Kind, body, tint, aimAt, spin, null, Detail(where, g));
            modelled = true;
        }
        if (m.Aim is { } foe && _people.TryGetValue(foe, out var target))
        {
            var muzzle = rigged ?? where + Turned(flies ? new Vector3(m.Id % 2 == 0 ? 1.2f : -1.2f, 0.9f, 2.2f) : new Vector3(truck ? 0 : 0.2f, truck ? 2.6f : 1.28f, 1.35f), face) * g.Figure;
            if (phase < 0.10f) _meshes.Draw(_puff, Matrix4x4.CreateScale((rigged is null ? 0.36f : 0.22f) * g.Figure) * Matrix4x4.CreateTranslation(muzzle), new Vector4(1, 0.82f, 0.35f, 1), unlit: 1);
            if (phase < 0.22f)
            {
                var hit = g.At(target.At) + new Vector3(0, Above(foe, target.High, g, time) + g.Figure, 0);
                Streak(Vector3.Lerp(muzzle, hit, phase / 0.22f), hit - muzzle, g.Figure * (truck ? 1.5f : rigged is null ? 1f : 0.6f));
            }
            else if (phase < 0.75f)
            {
                // Smoke rises from the line and thins out.
                var t = (phase - 0.22f) / 0.53f;
                _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * (rigged is null ? 0.6f : 0.17f) * MathF.Sin(MathF.PI * (0.15f + 0.85f * t))) * Matrix4x4.CreateTranslation(muzzle + new Vector3(0.3f * t, (rigged is null ? 1.9f : 0.7f) * t, 0) * g.Figure), new Vector4(0.80f, 0.77f, 0.72f, 1), unlit: 0.6f);
            }
        }
        if (rigged is not null && !modelled) return;
        if (flies)
        {
            if (modelled) return;
            if (!RealShadows) _meshes.Draw(_shadow, Matrix4x4.CreateScale(1.3f * g.Figure, 1, 3.4f * g.Figure) * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(g.At(shown.At) + new Vector3(0, 0.07f, 0)), new Vector4(0.30f, 0.25f, 0.21f, 1), unlit: 1);
            // Nose down on the move; an aeroplane leans into its turns.
            var turning = MathF.IEEERemainder(m.Facing - shown.Turn, MathF.Tau);
            var lean = Matrix4x4.CreateRotationZ(Math.Clamp(-turning * 1.6f, -0.9f, 0.9f)) * Matrix4x4.CreateRotationX(m.IsMoving && !Rules.Of(m.Squad.Kind).Circles ? 0.20f : 0.04f);
            UnitFigures.DrawAircraft(_meshes, _figures, _rotor, m.Squad.Kind, Matrix4x4.CreateScale(g.Figure) * lean * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where), tint, time + m.Id);
            return;
        }
        if (m.IsMoving && truck)
        {
            var t = time * 1.4f + Hash(m.Id, 2);
            t -= MathF.Floor(t);
            _meshes.Draw(_puff, Matrix4x4.CreateScale(g.Figure * 1.1f * MathF.Sin(MathF.PI * t)) * Matrix4x4.CreateTranslation(where + Turned(new Vector3(0, 0.5f + t, -2.8f - 3f * t), face) * g.Figure), new Vector4(0.80f, 0.70f, 0.55f, 1), unlit: 0.5f);
        }
        if (modelled) return;
        var stands = Matrix4x4.CreateScale(g.Figure) * Matrix4x4.CreateRotationY(face) * Matrix4x4.CreateTranslation(where + new Vector3(0, step * g.Figure, 0) + Turned(new Vector3(0, 0, -kick), face) * g.Figure);
        UnitFigures.Draw(_meshes, _figures[(int)m.Squad.Kind], stands, tint);
        if (!truck) _meshes.Draw(_face, stands, UnitFigures.ToneOf(m.Squad.Army.Faction, Hash(m.Id, 71)));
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

        static bool Linked(Squad a, Squad b) => (Rules.Of(a.Kind).Role, Rules.Of(b.Kind).Role) switch
        {
            (Role.Line, Role.Line) => a.Slot!.Value.Row == b.Slot!.Value.Row && a.Bonds.HasFlag(Bond.Line),
            (Role.Line, Role.Rifles) => a.Slot!.Value.Row < b.Slot!.Value.Row,
            var (one, two) => one != two && (one == Role.Vehicles || two == Role.Vehicles),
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
            scene.Lots[k] = Build(block, k, downtown ? Math.Clamp(1 - (block.Center - fight.Field.TownMiddle).Length() / (fight.Field.Half.X * 0.8f), 0, 1) : 0).ToArray();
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
        var ground = g.At(fight.Field.TownMiddle) with { X = g.Center.X, Z = g.Center.Y };
        Matrix4x4 Laid(float above) => Matrix4x4.CreateScale(g.Scale, 1, g.Scale) * Matrix4x4.CreateRotationY(g.Yaw) * Matrix4x4.CreateTranslation(ground + new Vector3(0, above, 0));
        _meshes.Draw(_scene.Streets!.Value, Laid(0.03f), Vector4.One);
        for (var k = 0; k < fight.Blocks.Count; k++)
        {
            var color = Sidewalk;
            foreach (var s in fight.Squads) if (s.Block == k && s.IsOnField && seen?.Invoke(s) != false) color = Vector4.Lerp(Sidewalk, Cloth(s.Army.Faction), 0.6f);
            _meshes.Draw(_scene.Plates[k], Laid(0.06f), color);
            foreach (var lot in _scene.Lots[k])
                _meshes.Draw(_houses[lot.Kind], Matrix4x4.CreateScale(lot.Size * 0.93f * g.Scale, lot.Tall * g.Shrink, lot.Size * 0.93f * g.Scale) * Matrix4x4.CreateRotationY(g.Yaw + lot.Turn) * Matrix4x4.CreateTranslation(g.At(lot.At) with { Y = ground.Y + 0.06f }), lot.Color);
            if (!g.IsNear) continue;
            for (var c = 0; c < 3; c++)
            {
                if (Hash(k * 5 + c, 36) > 0.6f) continue;
                var (from, to) = (fight.Blocks[k].Corners[c], fight.Blocks[k].Corners[(c + 1) % fight.Blocks[k].Corners.Length]);
                var along = to - from;
                var curb = Vector2.Lerp(from, to, 0.15f + 0.7f * Hash(k * 5 + c, 38));
                curb += Vector2.Normalize(curb - fight.Blocks[k].Center) * 5;
                _meshes.Draw(_car, Matrix4x4.CreateScale(0.11f * g.Shrink) * Matrix4x4.CreateRotationY(g.Yaw + MathF.Atan2(along.X, along.Y) + (Hash(k * 5 + c, 39) - 0.5f) * 0.9f) * Matrix4x4.CreateTranslation(g.At(curb) with { Y = ground.Y + 0.04f }), Vector4.Lerp(new(0.42f, 0.30f, 0.24f, 1), new(0.45f, 0.50f, 0.52f, 1), Hash(k, 40 + c)));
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
                        var size = (small ? 0.34f * g.Shrink : 1.9f * g.Scale) * (0.75f + 0.5f * Hash(n, i));
                        _meshes.Draw(_tree, Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Ruins:
                    var homes = small ? 3 : (int)(p.Radius * p.Radius / 480f);
                    for (var i = 0; i < homes; i++)
                    {
                        var turn = i * 2.4f + n;
                        var far = MathF.Sqrt((i + 0.5f) / homes) * p.Radius * 0.9f;
                        _meshes.Draw(_ruin, Matrix4x4.CreateScale((small ? 0.25f * g.Shrink : 1.5f * g.Scale) * (0.8f + 0.6f * Hash(n + 90, i))) * Matrix4x4.CreateRotationY(MathF.Floor(Hash(n + 91, i) * 4) * MathF.PI / 2 + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * far)));
                    }
                    break;
                case PatchKind.Fort when !fight.IsCity:
                    for (var i = 0; i < 14; i++)
                    {
                        if (i % 7 == 3) continue; // the gates
                        var turn = i * MathF.Tau / 14;
                        _meshes.Draw(_wall, Matrix4x4.CreateScale(p.Radius / 24f * g.Scale, (small ? 0.33f : 0.13f) * g.Shrink, 0.1f * g.Shrink) * Matrix4x4.CreateRotationY(turn + g.Yaw) * Matrix4x4.CreateTranslation(g.At(p.Center + new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * p.Radius)));
                    }
                    break;
            }
        }
    }
}
