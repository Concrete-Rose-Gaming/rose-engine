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
    [DataRange(0, 3)] [DataTip("How much light spills over from what is bright. 0 is none.")]
    public float Glow = 0.5f;
    [DataRange(0, 1)] [DataTip("How bright something has to be to glow. In a 3D scene with realistic light, materials with a Glow Strength and strong highlights always do; at 1 nothing else does.")]
    public float GlowFrom = 0.9f;
    [DataRange(0, 1)] [DataTip("How far the glow reaches.")]
    public float GlowSize = 0.6f;
    [DataRange(0, 3)] [DataTip("1 changes nothing.")]
    public float Brightness = 1;
    [DataRange(0, 2)] [DataTip("1 changes nothing. More makes dark darker and bright brighter.")]
    public float Contrast = 1;
    [DataRange(0, 2)] [DataTip("0 is black and white, 1 changes nothing, and more makes colours stronger.")]
    public float Saturation = 1;
    [DataColor] [DataTip("Multiplies every colour: a little orange for an evening, blue for a night.")]
    public Vector3 Tint = Vector3.One;
    [DataRange(0, 1)] [DataTip("How much the corners turn into the colour below. 0 is not at all.")]
    public float Corners;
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
    [DataTip("A .frag.hlsl file in Content.")]
    [DataKind(AssetKind.Shader)] public AssetId Shader;
    [DataRange(0, 1)] [DataTip("How much of it there is. At 0 it is left out.")]
    public float Amount = 1;
    [DataTip("For the shader to use as it likes.")]
    public Vector4 Color = Vector4.One;
    [DataRange(-100, 100)] [DataTip("For the shader to use as it likes.")]
    public Vector4 Numbers;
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
