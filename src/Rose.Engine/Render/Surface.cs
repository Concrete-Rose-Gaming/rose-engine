using System.Numerics;
using Rose.Gpu;

namespace Rose.Render;

/// <summary>
/// What a surface is made of, in place of a model's own <see cref="Formats.ModelMaterial"/>. Change it whenever you like:
/// what is drawn with it changes on the next frame. Textures come from <see cref="Assets.AssetStore.LoadSurface"/>.
/// </summary>
public sealed class Surface
{
    /// <summary>As the screen shows it. Multiplies the picture.</summary>
    public Vector3 Color = Vector3.One;
    /// <summary>The picture on it, or an invalid handle for none.</summary>
    public Handle<Texture> Picture;
    /// <summary>
    /// Below 1 what is behind shows through, also where the picture is see-through. Such things are drawn after everything
    /// solid, the furthest first, and cast no shadow.
    /// </summary>
    public float Opacity = 1;
    /// <summary>What is see-through in the picture is not drawn, and the rest is seen from both sides.</summary>
    public bool Holes;
    /// <summary>Tangent-space normal map, +y up as in glTF.</summary>
    public Handle<Texture> Bumps;
    /// <summary>How strong the bumps are.</summary>
    public float BumpScale = 1;
    /// <summary>How rough and how much like metal it is, each from 0 to 1.</summary>
    public float Roughness = 1, Metallic;
    /// <summary>Occlusion in red, roughness in green, metalness in blue, as in glTF. Multiplies the two above.</summary>
    public Handle<Texture> Details;
    /// <summary>Light it gives off itself (linear).</summary>
    public Vector3 Emissive;
    /// <summary>How much of the texture layout one copy of the picture covers.</summary>
    public Vector2 TileSize = Vector2.One;
    /// <summary>On shapes: one picture on each side, however big that is, instead of copies of <see cref="TileSize"/>.</summary>
    public bool Stretch;
}

/// <summary>
/// The surfaces a model is drawn with, one for each of its materials. Null keeps the model's own. Things drawn with the
/// same set are drawn together, so share it.
/// </summary>
public sealed class SurfaceSet
{
    private static int _last;
    internal readonly int Id = Interlocked.Increment(ref _last);
    internal readonly Surface?[] ByMaterial;
    /// <summary>
    /// For shapes, whose texture layout is in units of length: how much of it one side is, for each material. The size of
    /// what is drawn then counts too, so bricks are as big on a long wall as on a short one.
    /// </summary>
    internal readonly Vector2[]? Sides;

    /// <summary>One surface for each material of a model.</summary>
    /// <param name="byMaterial">In the order of the model's materials. Null leaves the model's own.</param>
    public SurfaceSet(params Surface?[] byMaterial) => ByMaterial = byMaterial;

    /// <summary>For a shape: the same surface all over, with <paramref name="sides"/> saying how long one side is in its texture layout, for each material.</summary>
    /// <param name="sides">For each material, the length of a side of the texture layout.</param>
    /// <param name="surface">What it is made of.</param>
    public SurfaceSet(Vector2[] sides, Surface surface) : this(sides.Select(_ => (Surface?)surface).ToArray()) => Sides = sides;

    internal Surface? For(int material) => material < ByMaterial.Length ? ByMaterial[material] : null;
}
