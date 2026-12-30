using System.Numerics;
using Rose.Animation;
using Rose.Data;
using Rose.Formats;
using Rose.Geometry;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>A simple 3D shape. Each is 1 unit big.</summary>
public enum ShapeKind
{
    /// <summary>A cube.</summary>
    Box,
    /// <summary>A ball.</summary>
    Ball,
    /// <summary>A cylinder that stands upright.</summary>
    Cylinder,
    /// <summary>A cone that stands upright.</summary>
    Cone,
    /// <summary>A slope.</summary>
    Ramp,
    /// <summary>A flat square that lies on the ground.</summary>
    Ground,
}

/// <summary>A simple solid shape, one unit big before the object's scale: for blocking out a 3D scene.</summary>
public sealed partial class Shape3D : Behaviour
{
    /// <summary>Which shape it is.</summary>
    public ShapeKind Shape;
    /// <summary>What it is made of, from Content. It then takes the place of the three below.</summary>
    [DataTip("What it is made of, from Content. It then takes the place of the three below.")]
    public Material? Material;
    /// <summary>The last number is how solid it is: below 1 what is behind shows through.</summary>
    [DataTip("The last number is how solid it is: below 1 what is behind shows through.")]
    public Vector4 Color = new(0.75f, 0.75f, 0.78f, 1);
    /// <summary>Used by scenes with realistic light.</summary>
    [DataRange(0, 1)] [DataTip("Used by scenes with realistic light.")] public float Roughness = 0.8f;
    /// <summary>Used by scenes with realistic light.</summary>
    [DataRange(0, 1)] [DataTip("Used by scenes with realistic light.")] public float Metallic;

    public override (Vector3 Min, Vector3 Max)? Bounds =>
        Shape == ShapeKind.Ground ? (new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f)) : (new Vector3(-0.5f), new Vector3(0.5f));

    public override void Draw(Renderer renderer)
    {
        if (Material is null && Color.W < 1) Scene.Host.Surfaces.Draw(Shape, Color, Roughness, Metallic, Object.World);
        else if (Material is null) renderer.Meshes.Draw(Scene.Host.Shape(Shape), Object.World, Color, 0f, Roughness, Metallic);
        else Scene.Host.Surfaces.Draw(Shape, Material, Object.World);
    }
}

/// <summary>What one part of a model is made of.</summary>
[DataStruct]
public partial struct ModelPart
{
    /// <summary>The name of a material in the model's file.</summary>
    public string Part;
    /// <summary>What this part is made of, in place of what the file says. Null leaves it.</summary>
    public Material? Material;
}

/// <summary>An animated 3D model from a glTF file in Content.</summary>
public sealed partial class Model3D : Behaviour
{
    /// <summary>A .glb or .gltf file in Content.</summary>
    [DataTip("A .glb or .gltf file in Content.")]
    [DataKind(AssetKind.Model)] public AssetId Model;
    /// <summary>The last number is how solid it is: below 1 what is behind shows through.</summary>
    [DataTip("The last number is how solid it is: below 1 what is behind shows through.")]
    public Vector4 Color = Vector4.One;
    /// <summary>What it is made of, from Content, in place of all the materials in its file.</summary>
    [DataTip("What it is made of, from Content, in place of all the materials in its file.")]
    public Material? Material;
    /// <summary>Other materials for some of its parts.</summary>
    [DataTip("Other materials for some of its parts.")]
    public List<ModelPart> Parts = new();
    /// <summary>The clip to play. Empty stands still.</summary>
    [DataTip("The clip to play. Empty stands still.")]
    public string Animation = "";
    /// <summary>The clip while it is moving, if it has one of its own.</summary>
    [DataTip("The clip while it is moving, if it has one of its own.")]
    public string MovingAnimation = "";

    /// <summary>The clip while it goes at least as fast as FastSpeed, such as running.</summary>
    [DataTip("The clip while it goes at least as fast as FastSpeed, such as running.")]
    public string FastAnimation = "";
    /// <summary>In units per second.</summary>
    [DataTip("In units per second.")]
    public float FastSpeed = 4;
    /// <summary>The clip while it jumps or falls. It is played once, and stays at its end until it lands.</summary>
    [DataTip("The clip while it jumps or falls. It is played once, and stays at its end until it lands.")]
    public string AirAnimation = "";
    /// <summary>How many seconds it takes to go over from one clip into another. 0 is at once.</summary>
    [DataTip("How many seconds it takes to go over from one clip into another. 0 is at once.")]
    public float FadeTime = 0.2f;

    private readonly Motion _motion = new();
    private ClipMixer? _mixer;

    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds) => _motion.Update(Object, seconds);

    private ModelFile? File() =>
        Model != default && Scene.Host.Assets.Manifest.Find(Model) is { Kind: AssetKind.Model } ? Scene.Host.Assets.LoadModel(Model) : null;

    public override (Vector3 Min, Vector3 Max)? Bounds => File() is { } f ? (f.BoundsMin, f.BoundsMax) : null;

    /// <summary>
    /// Play a clip once, over the others: an attack, a wave. The same clip can be played again before it is over.
    /// </summary>
    /// <param name="from">Only this part of the model and what hangs on it, by its name in the file: the legs go on walking while an arm waves.</param>
    /// <param name="stay">It stays at its end until <see cref="Stop"/>: lying down.</param>
    /// <param name="clip">The name of the clip.</param>
    public void Play(string clip, string from = "", bool stay = false)
    {
        if (File() is not { } file) return;
        var mixer = Mixer(file);
        if (file.FindClip(clip) is not { } found) { Log.Warn($"The model of {Object.Name} has no clip called '{clip}'"); return; }
        var only = from.Length == 0 ? null : mixer.Under(from);
        if (from.Length > 0 && only is null) { Log.Warn($"The model of {Object.Name} has no part called '{from}'"); return; }
        mixer.Play(found, Scene.Seconds, FadeTime, stay, only);
    }

    /// <summary>Go back from what <see cref="Play"/> started, before it is over.</summary>
    public void Stop() => _mixer?.Stop(Scene.Seconds);

    /// <summary>The clip that <see cref="Play"/> started, or null when it is over.</summary>
    public string? Playing => _mixer?.Playing(Scene.Seconds);

    private ClipMixer Mixer(ModelFile file) => _mixer?.File == file ? _mixer : _mixer = new ClipMixer(file);

    public override void Draw(Renderer renderer)
    {
        if (File() is not { } file) return;
        var name = _motion.Choose(Animation, MovingAnimation, FastAnimation, FastSpeed, AirAnimation);
        var air = name.Length > 0 && name == AirAnimation;
        var pose = Mixer(file).Pose(Scene.Seconds, name, FadeTime, loop: !air, steps: !air && name.Length > 0 && (name == MovingAnimation || name == FastAnimation));
        renderer.Models.Draw(Scene.Host.Model(Model), Object.World, pose, Color, surfaces: Scene.Host.Surfaces.For(file, Material, Parts));
    }
}

internal static class Shapes
{
    public static MeshData Build(ShapeKind kind)
    {
        var m = new MeshBuilder();
        const float h = 0.5f;
        const int sides = 24;
        switch (kind)
        {
            case ShapeKind.Box:
                Quad(new(-h, h, -h), new(-h, h, h), new(h, h, h), new(h, h, -h));
                Quad(new(-h, -h, h), new(-h, -h, -h), new(h, -h, -h), new(h, -h, h));
                Quad(new(-h, -h, -h), new(-h, h, -h), new(h, h, -h), new(h, -h, -h));
                Quad(new(h, -h, h), new(h, h, h), new(-h, h, h), new(-h, -h, h));
                Quad(new(-h, -h, h), new(-h, h, h), new(-h, h, -h), new(-h, -h, -h));
                Quad(new(h, -h, -h), new(h, h, -h), new(h, h, h), new(h, -h, h));
                break;
            case ShapeKind.Ground:
                Quad(new(-h, 0, -h), new(-h, 0, h), new(h, 0, h), new(h, 0, -h));
                break;
            case ShapeKind.Ramp: // climbs forwards, towards +z
                Quad(new(-h, -h, -h), new(-h, h, h), new(h, h, h), new(h, -h, -h));
                Quad(new(-h, -h, h), new(-h, -h, -h), new(h, -h, -h), new(h, -h, h));
                Quad(new(h, -h, h), new(h, h, h), new(-h, h, h), new(-h, -h, h));
                m.AddTriangle(new(-h, -h, h), new(-h, h, h), new(-h, -h, -h), Vector4.One);
                m.AddTriangle(new(h, -h, -h), new(h, h, h), new(h, -h, h), Vector4.One);
                break;
            case ShapeKind.Ball:
                for (var row = 0; row < sides / 2; row++)
                    for (var i = 0; i < sides; i++)
                        Quad(OnBall(row + 1, i), OnBall(row, i), OnBall(row, i + 1), OnBall(row + 1, i + 1));
                break;
            default:
                var top = kind == ShapeKind.Cone ? 0f : h;
                for (var i = 0; i < sides; i++)
                {
                    Quad(Ring(i, -h, h), Ring(i, h, top), Ring(i + 1, h, top), Ring(i + 1, -h, h));
                    m.AddTriangle(new(0, h, 0), Ring(i + 1, h, top), Ring(i, h, top), Vector4.One);
                    m.AddTriangle(new(0, -h, 0), Ring(i, -h, h), Ring(i + 1, -h, h), Vector4.One);
                }
                break;
        }
        return m.Build();

        // Corners clockwise seen from outside; a quad that comes to a point (at a pole) loses that triangle by itself.
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => m.AddQuad(a, b, c, d, Vector4.One, Vector4.One, Vector4.One, Vector4.One);
        static Vector3 Ring(int i, float y, float radius)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            return new Vector3(cos * radius, y, sin * radius);
        }
        static Vector3 OnBall(int row, int i)
        {
            var (sin, cos) = MathF.SinCos(row * MathF.PI / (sides / 2));
            return Ring(i, cos * h, sin * h);
        }
    }

    // ---- with a layout for pictures ----

    /// <summary>How long one side is in the layout, across and up, for the two materials below.</summary>
    public static Vector2[] Sides(ShapeKind kind) => [Vector2.One, kind switch
    {
        ShapeKind.Ball => new(Around, 1.5f),
        ShapeKind.Ramp => new(1, MathF.Sqrt(2)),
        _ => new(Around, 1),
    }];

    /// <summary>Once around something one unit wide, as a whole number of pictures, so that no seam shows.</summary>
    private const float Around = 3;

    /// <summary>
    /// The shape as a model whose texture layout is in units, from the top left of each side. Its first material is on the
    /// flat sides; its second goes around a ball, a cylinder or a cone, and up a ramp. Round sides are smooth.
    /// </summary>
    public static ModelFile BuildModel(ShapeKind kind)
    {
        const float h = 0.5f;
        const int sides = 24, rows = sides / 2;
        var (vertices, indices) = (new List<ModelVertex>[] { [], [] }, new List<uint>[] { [], [] });
        switch (kind)
        {
            case ShapeKind.Box:
                Flat(new(-h, h, -h), new(-h, h, h), new(h, h, h), new(h, h, -h));
                Flat(new(-h, -h, h), new(-h, -h, -h), new(h, -h, -h), new(h, -h, h));
                Flat(new(-h, -h, -h), new(-h, h, -h), new(h, h, -h), new(h, -h, -h));
                Flat(new(h, -h, h), new(h, h, h), new(-h, h, h), new(-h, -h, h));
                Flat(new(-h, -h, h), new(-h, h, h), new(-h, h, -h), new(-h, -h, -h));
                Flat(new(h, -h, -h), new(h, h, -h), new(h, h, h), new(h, -h, h));
                break;
            case ShapeKind.Ground:
                Flat(new(-h, 0, -h), new(-h, 0, h), new(h, 0, h), new(h, 0, -h));
                break;
            case ShapeKind.Ramp:
                Flat(new(-h, -h, -h), new(-h, h, h), new(h, h, h), new(h, -h, -h), material: 1);
                Flat(new(-h, -h, h), new(-h, -h, -h), new(h, -h, -h), new(h, -h, h));
                Flat(new(h, -h, h), new(h, h, h), new(-h, h, h), new(-h, -h, h));
                Triangle(0, Corner(new(-h, -h, h), -Vector3.UnitX, -Vector3.UnitZ, new(0, 1)), Corner(new(-h, h, h), -Vector3.UnitX, -Vector3.UnitZ, new(0, 0)), Corner(new(-h, -h, -h), -Vector3.UnitX, -Vector3.UnitZ, new(1, 1)));
                Triangle(0, Corner(new(h, -h, -h), Vector3.UnitX, Vector3.UnitZ, new(0, 1)), Corner(new(h, h, h), Vector3.UnitX, Vector3.UnitZ, new(1, 0)), Corner(new(h, -h, h), Vector3.UnitX, Vector3.UnitZ, new(1, 1)));
                break;
            case ShapeKind.Ball:
                for (var row = 0; row < rows; row++)
                    for (var i = 0; i < sides; i++)
                    {
                        var (a, b, c, d) = (OnBall(row + 1, i), OnBall(row, i), OnBall(row, i + 1), OnBall(row + 1, i + 1));
                        if (row > 0) Triangle(1, b, c, d); // at the top the two are the same point
                        if (row < rows - 1) Triangle(1, a, b, d);
                    }
                break;
            default:
                var cone = kind == ShapeKind.Cone;
                for (var i = 0; i < sides; i++)
                {
                    var (a, b, c, d) = (Side(i, -h), Side(i, h), Side(i + 1, h), Side(i + 1, -h));
                    Triangle(1, a, b, d);
                    if (!cone)
                    {
                        Triangle(1, b, c, d);
                        Triangle(0, Cap(0, 0, h), Cap(i + 1, h, h), Cap(i, h, h));
                    }
                    Triangle(0, Cap(0, 0, -h), Cap(i, h, -h), Cap(i + 1, h, -h));
                }
                break;

                ModelVertex Side(float i, float y)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
                    // The tip of a cone faces every way: the layout there is that of the middle of each strip.
                    var out_ = cone ? Vector3.Normalize(new Vector3(cos, 0.5f, sin)) : new Vector3(cos, 0, sin);
                    var radius = cone && y > 0 ? 0 : h;
                    return Corner(new(cos * radius, y, sin * radius), out_, new(-sin, 0, cos), new(Around * i / sides, h - y));
                }
                ModelVertex Cap(int i, float radius, float y)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
                    var p = new Vector3(cos * radius, y, sin * radius);
                    return Corner(p, new(0, MathF.Sign(y), 0), Vector3.UnitX, new(h + p.X, h - p.Z * MathF.Sign(y)));
                }
        }
        var parts = Enumerable.Range(0, 2).Where(i => indices[i].Count > 0).Select(i => new ModelPrimitive(vertices[i].ToArray(), indices[i].ToArray(), i)).ToArray();
        return new ModelFile
        {
            Nodes = [new ModelNode("shape", -1, Vector3.Zero, Quaternion.Identity, Vector3.One)],
            Bones = [new ModelBone(0, Matrix4x4.Identity)],
            Materials = [new ModelMaterial("flat", -1, false, 0), new ModelMaterial("round", -1, false, 0)],
            Textures = [], Primitives = parts, Clips = [],
            BoundsMin = new(-h, kind == ShapeKind.Ground ? 0 : -h, -h), BoundsMax = new(h, kind == ShapeKind.Ground ? 0 : h, h),
        };

        // Bottom left, top left, top right, bottom right, seen from outside.
        void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int material = 0)
        {
            var (across, up) = (d - a, b - a);
            var (n, t, size) = (Vector3.Normalize(Vector3.Cross(up, across)), Vector3.Normalize(across), new Vector2(across.Length(), up.Length()));
            var (va, vb, vc, vd) = (Corner(a, n, t, new(0, size.Y)), Corner(b, n, t, Vector2.Zero), Corner(c, n, t, new(size.X, 0)), Corner(d, n, t, size));
            Triangle(material, va, vb, vc);
            Triangle(material, va, vc, vd);
        }
        static ModelVertex Corner(Vector3 p, Vector3 normal, Vector3 across, Vector2 uv) => new(p, normal, new Vector4(across, -1), uv, uint.MaxValue, 0, 255);
        static ModelVertex OnBall(int row, int i)
        {
            var (up, out_) = MathF.SinCos(MathF.PI / 2 - row * MathF.PI / rows);
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            var n = new Vector3(cos * out_, up, sin * out_);
            return Corner(n * h, n, new(-sin, 0, cos), new(Around * i / sides, 1.5f * row / rows));
        }
        void Triangle(int material, params ReadOnlySpan<ModelVertex> corners)
        {
            foreach (var v in corners)
            {
                indices[material].Add((uint)vertices[material].Count);
                vertices[material].Add(v);
            }
        }
    }
}
