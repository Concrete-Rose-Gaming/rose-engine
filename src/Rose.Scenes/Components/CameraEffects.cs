using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// Changes the whole picture of the camera on the same object: glow, colours, darker corners. Texts, buttons and menus on the
/// screen stay as they are.
/// </summary>
public sealed partial class CameraEffects : Behaviour
{
    /// <summary>How much light spills over from what is bright. 0 is none.</summary>
    [DataRange(0, 3)] [DataTip("How much light spills over from what is bright. 0 is none.")]
    public float Glow = 0.5f;
    /// <summary>How bright something has to be to glow. In a 3D scene with realistic light, materials with a Glow Strength and strong highlights always do; at 1 nothing else does.</summary>
    [DataRange(0, 1)] [DataTip("How bright something has to be to glow. In a 3D scene with realistic light, materials with a Glow Strength and strong highlights always do; at 1 nothing else does.")]
    public float GlowFrom = 0.9f;
    /// <summary>How far the glow reaches.</summary>
    [DataRange(0, 1)] [DataTip("How far the glow reaches.")]
    public float GlowSize = 0.6f;
    /// <summary>1 changes nothing.</summary>
    [DataRange(0, 3)] [DataTip("1 changes nothing.")]
    public float Brightness = 1;
    /// <summary>1 changes nothing. More makes dark darker and bright brighter.</summary>
    [DataRange(0, 2)] [DataTip("1 changes nothing. More makes dark darker and bright brighter.")]
    public float Contrast = 1;
    /// <summary>0 is black and white, 1 changes nothing, and more makes colours stronger.</summary>
    [DataRange(0, 2)] [DataTip("0 is black and white, 1 changes nothing, and more makes colours stronger.")]
    public float Saturation = 1;
    /// <summary>Multiplies every colour: a little orange for an evening, blue for a night.</summary>
    [DataColor] [DataTip("Multiplies every colour: a little orange for an evening, blue for a night.")]
    public Vector3 Tint = Vector3.One;
    /// <summary>How much the corners turn into the colour below. 0 is not at all.</summary>
    [DataRange(0, 1)] [DataTip("How much the corners turn into the colour below. 0 is not at all.")]
    public float Corners;
    /// <summary>The colour that the corners go towards.</summary>
    [DataColor] public Vector3 CornerColor;

    private PictureEffects? _effects;

    internal PictureEffects Now
    {
        get
        {
            var e = _effects ??= new PictureEffects();
            (e.Glow, e.GlowFrom, e.GlowSize, e.Brightness, e.Contrast, e.Saturation, e.Tint, e.Corners, e.CornerColor) = (Glow, GlowFrom, GlowSize, Brightness, Contrast, Saturation, Tint, Corners, CornerColor);
            return e;
        }
    }
}

/// <summary>
/// Changes the whole picture of the camera on the same object with a shader of your own. Several are done one after another, in
/// their order on the object, before its <see cref="CameraEffects"/>.
/// </summary>
public sealed partial class PictureShader : Behaviour
{
    /// <summary>A .frag.hlsl file in Content.</summary>
    [DataTip("A .frag.hlsl file in Content.")]
    [DataKind(AssetKind.Shader)] public AssetId Shader;
    /// <summary>How much of it there is. At 0 it is left out.</summary>
    [DataRange(0, 1)] [DataTip("How much of it there is. At 0 it is left out.")]
    public float Amount = 1;
    /// <summary>For the shader to use as it likes.</summary>
    [DataTip("For the shader to use as it likes.")]
    public Vector4 Color = Vector4.One;
    /// <summary>For the shader to use as it likes.</summary>
    [DataRange(-100, 100)] [DataTip("For the shader to use as it likes.")]
    public Vector4 Numbers;
    /// <summary>A picture for the shader to use, such as noise or scratches. It repeats.</summary>
    [DataTip("A picture for the shader to use, such as noise or scratches. It repeats.")]
    [DataKind(AssetKind.Texture)] public AssetId Picture;

    private PictureStep? _step;

    internal PictureStep Now
    {
        get
        {
            var s = _step ??= new PictureStep();
            var assets = Scene.Host.Assets;
            (s.Shader, s.Amount, s.Color, s.Numbers, s.Seconds) = (Shader, Amount, Color, Numbers, (float)Scene.Seconds);
            s.Picture = Picture != default && assets.Manifest.Find(Picture) is { Kind: AssetKind.Texture } ? assets.LoadTexture(Picture) : default;
            return s;
        }
    }
}
