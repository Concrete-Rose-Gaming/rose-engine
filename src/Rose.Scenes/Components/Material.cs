using System.Numerics;
using Rose.Data;
using Rose.Formats;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// What a surface is made of: bricks, gold, a glowing screen. It is a file in Content that shapes and models share, so a
/// change to it shows on everything made of it. A script can give a thing another one: <c>Object.Get&lt;Shape3D&gt;()!.Material = Gold</c>,
/// where <c>Gold</c> is a public <c>Material?</c> field.
/// </summary>
[DataAsset]
public sealed partial class Material : DataAsset
{
    /// <summary>Multiplies the picture's colours.</summary>
    [DataColor] [DataTip("Multiplies the picture's colours.")]
    public Vector3 Color = Vector3.One;
    /// <summary>1 is solid. Below 1 what is behind shows through, as with water and glass, also where the picture is see-through. It then casts no shadow.</summary>
    [DataRange(0, 1)] [DataTip("1 is solid. Below 1 what is behind shows through, as with water and glass, also where the picture is see-through. It then casts no shadow.")]
    public float Opacity = 1;
    /// <summary>A PNG file in Content. Leave empty for a plain colour.</summary>
    [DataTip("A PNG file in Content. Leave empty for a plain colour.")]
    [DataKind(AssetKind.Texture)] public AssetId Picture;
    /// <summary>How wide and high one copy of the picture is in the scene. On a model: how much of the layout in its file one copy covers.</summary>
    [DataTip("How wide and high one copy of the picture is in the scene. On a model: how much of the layout in its file one copy covers.")]
    public Vector2 PictureSize = Vector2.One;
    /// <summary>One picture on each side of a shape, however big it is, instead of copies of the same size.</summary>
    [DataTip("One picture on each side of a shape, however big it is, instead of copies of the same size.")]
    public bool Stretch;
    /// <summary>What is see-through in the picture is a hole, as in a fence or leaves, and it is seen from both sides.</summary>
    [DataTip("What is see-through in the picture is a hole, as in a fence or leaves, and it is seen from both sides.")]
    public bool Holes;
    /// <summary>0 shines like glass, 1 is dull like chalk. Used by scenes with realistic light, as is everything below.</summary>
    [DataRange(0, 1)] [DataTip("0 shines like glass, 1 is dull like chalk. Used by scenes with realistic light, as is everything below.")]
    public float Roughness = 0.8f;
    /// <summary>1 for metal, 0 for everything else.</summary>
    [DataRange(0, 1)] [DataTip("1 for metal, 0 for everything else.")]
    public float Metallic;
    /// <summary>A normal map: a PNG, mostly light blue, that makes the surface look bumpy. Those made for OpenGL are right.</summary>
    [DataTip("A normal map: a PNG, mostly light blue, that makes the surface look bumpy. Those made for OpenGL are right.")]
    [DataKind(AssetKind.Texture)] public AssetId Bumps;
    /// <summary>How deep the bumps look.</summary>
    [DataRange(0, 3)] [DataTip("How deep the bumps look.")]
    public float BumpDepth = 1;
    /// <summary>A PNG that says how rough (green), metallic (blue) and shaded (red) each spot is. It multiplies Roughness and Metallic.</summary>
    [DataTip("A PNG that says how rough (green), metallic (blue) and shaded (red) each spot is. It multiplies Roughness and Metallic.")]
    [DataKind(AssetKind.Texture)] public AssetId Details;
    /// <summary>The colour of the light it gives off itself.</summary>
    [DataColor] [DataTip("The colour of the light it gives off itself.")]
    public Vector3 Glow = Vector3.One;
    /// <summary>How strongly it glows. It does not light up what is around it.</summary>
    [DataRange(0, 10)] [DataTip("How strongly it glows. It does not light up what is around it.")]
    public float GlowStrength;
}

/// <summary>Turns materials into what the renderer draws with, and shapes into models that have room for a picture.</summary>
internal sealed class Surfaces(SceneHost host)
{
    private readonly Dictionary<Material, Surface> _surfaces = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(Material, ShapeKind), SurfaceSet> _onShapes = new();
    private readonly Dictionary<(ModelFile, string), SurfaceSet> _onModels = new();
    private readonly Dictionary<ShapeKind, Handle<Model>> _shapes = new();
    private readonly Dictionary<(float, float), SurfaceSet> _plain = new();
    private readonly Dictionary<Material, int> _numbers = new(ReferenceEqualityComparer.Instance);

    /// <summary>Content was built again, so the materials are other objects now. The shapes stay: they are the same for every project.</summary>
    public void Forget()
    {
        _surfaces.Clear();
        _onShapes.Clear();
        _onModels.Clear();
        _numbers.Clear();
    }

    /// <summary>The material as it is now: the inspector or a script may have changed it since the last frame.</summary>
    private Surface Now(Material m)
    {
        if (!_surfaces.TryGetValue(m, out var s)) _surfaces[m] = s = new Surface();
        (s.Color, s.Picture, s.Holes, s.Bumps, s.BumpScale) = (m.Color, Texture(m.Picture), m.Holes, Texture(m.Bumps), m.BumpDepth);
        (s.Roughness, s.Metallic, s.Details, s.TileSize, s.Stretch) = (m.Roughness, m.Metallic, Texture(m.Details), m.PictureSize, m.Stretch);
        s.Opacity = Math.Clamp(m.Opacity, 0, 1);
        s.Emissive = new Vector3(Linear(m.Glow.X), Linear(m.Glow.Y), Linear(m.Glow.Z)) * m.GlowStrength;
        return s;

        static float Linear(float c) => MathF.Pow(MathF.Max(c, 0), 2.2f);
    }

    private Handle<Gpu.Texture> Texture(AssetId id) =>
        id != default && host.Assets.Manifest.Find(id) is { Kind: AssetKind.Texture } ? host.Assets.LoadSurface(id) : default;

    private Handle<Model> Shape(ShapeKind kind) =>
        _shapes.TryGetValue(kind, out var shape) ? shape : _shapes[kind] = host.Renderer.Models.Create(Shapes.BuildModel(kind), kind.ToString());

    /// <summary>A see-through shape without a material.</summary>
    public void Draw(ShapeKind kind, Vector4 color, float roughness, float metallic, in Matrix4x4 world)
    {
        if (!_plain.TryGetValue((roughness, metallic), out var set))
        {
            // Every value that a script or a slider goes through would stay otherwise.
            if (_plain.Count > 100) _plain.Clear();
            var surface = new Surface { Roughness = roughness, Metallic = metallic };
            _plain[(roughness, metallic)] = set = new SurfaceSet(surface, surface);
        }
        var shape = Shape(kind);
        host.Renderer.Models.Draw(shape, world, host.Renderer.Models.Get(shape).Rest, color, surfaces: set);
    }

    /// <summary>A flat square with its own colours, whatever the light is.</summary>
    public void DrawFlat(in Matrix4x4 world, SurfaceSet surfaces)
    {
        var shape = Shape(ShapeKind.Ground);
        host.Renderer.Models.Draw(shape, world, host.Renderer.Models.Get(shape).Rest, unlit: 1, surfaces: surfaces);
    }

    public void Draw(ShapeKind kind, Material material, in Matrix4x4 world)
    {
        host.Refresh();
        var shape = Shape(kind);
        var surface = Now(material);
        if (!_onShapes.TryGetValue((material, kind), out var set)) _onShapes[(material, kind)] = set = new SurfaceSet(Shapes.Sides(kind), surface);
        host.Renderer.Models.Draw(shape, world, host.Renderer.Models.Get(shape).Rest, surfaces: set);
    }

    /// <summary>For a model with other materials than its own; null when it has none.</summary>
    public SurfaceSet? For(ModelFile file, Material? all, List<ModelPart> parts)
    {
        if (all is null && parts.TrueForAll(p => p.Material is null)) return null;
        host.Refresh();
        var materials = file.Materials.Select(m => parts.Find(p => p.Material is not null && p.Part == m.Name).Material ?? all).ToArray();
        foreach (var m in materials)
            if (m is not null) Now(m);
        // Models that wear the same are drawn together.
        var key = string.Join(',', materials.Select(m => m is null ? 0 : Number(m)));
        if (!_onModels.TryGetValue((file, key), out var set)) _onModels[(file, key)] = set = new SurfaceSet(materials.Select(m => m is null ? null : _surfaces[m]).ToArray());
        return set;

        int Number(Material m) => _numbers.TryGetValue(m, out var n) ? n : _numbers[m] = _numbers.Count + 1;
    }
}
