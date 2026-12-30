using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// The light of a 3D scene when it is not a bright day: an evening, a night, fog. The first one that is switched on counts. Where the
/// sun stands is a setting of the scene itself.
/// </summary>
public sealed partial class Daylight : Behaviour
{
    private static readonly SceneLighting Usual = new();

    /// <summary>The colour of the sun, or the moon. Used by scenes with realistic light, as are the four below.</summary>
    [DataColor] [DataTip("The colour of the sun, or the moon. Used by scenes with realistic light, as are the four below.")]
    public Vector3 SunColor = Usual.SunColor;
    /// <summary>1 is a bright day, 0.3 the light of the moon in a film. 0 is no sun and no shadows.</summary>
    [DataRange(0, 3)] [DataTip("1 is a bright day, 0.3 the light of the moon in a film. 0 is no sun and no shadows.")]
    public float SunStrength = 1;
    /// <summary>The colour of the light from above, which reaches the shade too.</summary>
    [DataColor] [DataTip("The colour of the light from above, which reaches the shade too.")]
    public Vector3 SkyColor = Usual.SkyColor;
    /// <summary>The colour of the light that comes back from the ground.</summary>
    [DataColor] [DataTip("The colour of the light that comes back from the ground.")]
    public Vector3 GroundColor = Usual.GroundColor;
    /// <summary>How strong the light from the sky and the ground is. 1 is a bright day.</summary>
    [DataRange(0, 3)] [DataTip("How strong the light from the sky and the ground is. 1 is a bright day.")]
    public float SkyStrength = 1;
    /// <summary>How far from the camera fog begins, in units. It has the colour of the scene's background.</summary>
    [DataTip("How far from the camera fog begins, in units. It has the colour of the scene's background.")]
    public float FogFrom = 20;
    /// <summary>How far from the camera there is only fog. 0 is no fog.</summary>
    [DataTip("How far from the camera there is only fog. 0 is no fog.")]
    public float FogTo;

    /// <summary>Give the renderer the light of this scene, or that of a bright day where the scene says nothing.</summary>
    internal static void Apply(Scene scene, SceneLighting light)
    {
        var day = scene.All<Daylight>().FirstOrDefault(d => !d.Faulted);
        light.SunColor = day?.SunColor ?? Usual.SunColor;
        light.SunIntensity = Usual.SunIntensity * MathF.Max(0, day?.SunStrength ?? 1);
        light.SkyColor = day?.SkyColor ?? Usual.SkyColor;
        light.GroundColor = day?.GroundColor ?? Usual.GroundColor;
        light.AmbientIntensity = Usual.AmbientIntensity * MathF.Max(0, day?.SkyStrength ?? 1);
        // The renderer draws haze when it ends further away than it begins.
        (light.HazeStart, light.HazeEnd) = day is { FogTo: > 0 } ? (MathF.Max(0, MathF.Min(day.FogFrom, day.FogTo - 0.01f)), day.FogTo) : (0, 0);
    }
}
