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
