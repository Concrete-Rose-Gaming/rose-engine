using System.Numerics;
using Rose.Animation;
using Rose.Data;
using Rose.Geometry;
using Rose.Render;

namespace Rose.Scenes;

public enum ShapeKind { Box, Ball, Cylinder, Cone, Ramp, Ground }

/// <summary>A simple solid shape, one unit big before the object's scale: for blocking out a 3D scene.</summary>
public sealed partial class Shape3D : Behaviour
{
    public ShapeKind Shape;
    public Vector4 Color = new(0.75f, 0.75f, 0.78f, 1);
    [DataRange(0, 1)] [DataTip("Used by scenes with realistic light.")] public float Roughness = 0.8f;
    [DataRange(0, 1)] [DataTip("Used by scenes with realistic light.")] public float Metallic;

    public override (Vector3 Min, Vector3 Max)? Bounds =>
        Shape == ShapeKind.Ground ? (new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f)) : (new Vector3(-0.5f), new Vector3(0.5f));

    public override void Draw(Renderer renderer) =>
        renderer.Meshes.Draw(Scene.Host.Shape(Shape), Object.World, Color, 0f, Roughness, Metallic);
}

/// <summary>An animated 3D model from a glTF file in Content.</summary>
public sealed partial class Model3D : Behaviour
{
    [DataTip("A .glb or .gltf file in Content.")]
    public AssetId Model;
    public Vector4 Color = Vector4.One;
    [DataTip("The clip to play. Empty stands still.")]
    public string Animation = "";
    [DataTip("The clip while it is moving, if it has one of its own.")]
    public string MovingAnimation = "";

    private readonly Motion _motion = new();
    private ModelPose? _pose;
    private Formats.ModelFile? _posed;

    public override void Update(float seconds) => _motion.Update(Object.WorldPosition, seconds);

    private Formats.ModelFile? File() =>
        Model != default && Scene.Host.Assets.Manifest.Find(Model) is { Kind: AssetKind.Model } ? Scene.Host.Assets.LoadModel(Model) : null;

    public override (Vector3 Min, Vector3 Max)? Bounds => File() is { } f ? (f.BoundsMin, f.BoundsMax) : null;

    public override void Draw(Renderer renderer)
    {
        if (File() is not { } file) return;
        if (_pose is null || _posed != file) (_pose, _posed) = (new ModelPose(file), file);
        _pose.Reset();
        var name = _motion.Moving && MovingAnimation.Length > 0 ? MovingAnimation : Animation;
        if (name.Length > 0 && file.FindClip(name) is { } clip) _pose.Sample(clip, (float)Scene.Seconds);
        renderer.Models.Draw(Scene.Host.Model(Model), Object.World, _pose, Color);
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
}
