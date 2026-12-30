using System.Numerics;

namespace Rose.Render;

/// <summary>How 3D surfaces are lit.</summary>
public enum LightingStyle
{
    /// <summary>Three flat steps of light and distance haze: the engine's cel-shaded default.</summary>
    Toon,
    /// <summary>Physically based materials (glTF metal/roughness), a sun that casts shadows, sky and ground light, filmic exposure.</summary>
    Realistic,
}

/// <summary>
/// The one light and the distance haze for 3D. <see cref="Style"/> picks the look; colours are given as the
/// screen shows them (the realistic look converts them to linear light itself).
/// </summary>
public sealed class SceneLighting
{
    /// <summary>Cel-shaded or realistic.</summary>
    public LightingStyle Style { get; set; } = LightingStyle.Toon;
    /// <summary>Points from the scene towards the light. Any length but zero.</summary>
    public Vector3 ToLight { get; set; } = new(-0.45f, 0.8f, -0.4f);
    /// <summary>The colour of things that are far away.</summary>
    public Vector3 HazeColor { get; set; } = new(0.7f, 0.7f, 0.75f);
    /// <summary>Distance from the camera where haze begins. Haze is off until <see cref="HazeEnd"/> is larger.</summary>
    public float HazeStart { get; set; }
    /// <summary>Distance where only haze is left.</summary>
    public float HazeEnd { get; set; }

    // Toon.
    /// <summary>Toon: what colours are multiplied by where no light falls.</summary>
    public Vector3 ShadowTint { get; set; } = new(0.50f, 0.48f, 0.62f);
    /// <summary>Toon: what colours are multiplied by in the step between light and shadow.</summary>
    public Vector3 MiddleTint { get; set; } = new(0.78f, 0.75f, 0.80f);

    // Realistic.
    /// <summary>Realistic: the colour of the sun.</summary>
    public Vector3 SunColor { get; set; } = new(1f, 0.95f, 0.86f);
    /// <summary>How strong the sun is next to the sky; with <see cref="Exposure"/> 1 a white wall in full sun is near white.</summary>
    public float SunIntensity { get; set; } = 3.4f;
    /// <summary>Realistic: the colour of the light from above.</summary>
    public Vector3 SkyColor { get; set; } = new(0.62f, 0.72f, 0.86f);
    /// <summary>Realistic: the colour of the light from below.</summary>
    public Vector3 GroundColor { get; set; } = new(0.48f, 0.44f, 0.38f);
    /// <summary>How strong the light from the sky and the ground is.</summary>
    public float AmbientIntensity { get; set; } = 0.9f;
    /// <summary>Realistic: how bright the whole picture is.</summary>
    public float Exposure { get; set; } = 1f;
    /// <summary>
    /// The sun's shadows reach this far from the camera (world units), in the realistic look; 0 turns them off.
    /// Shorter is sharper: one map of <see cref="ShadowMapSize"/> texels covers it.
    /// </summary>
    public float ShadowDistance { get; set; } = 60f;
    /// <summary>Texels along each side of the shadow map. Read when the renderer starts.</summary>
    public int ShadowMapSize { get; set; } = 2048;

    internal SceneLighting Copy() => (SceneLighting)MemberwiseClone();
    internal void Set(SceneLighting from)
    {
        (Style, ToLight, HazeColor, HazeStart, HazeEnd, ShadowTint, MiddleTint) = (from.Style, from.ToLight, from.HazeColor, from.HazeStart, from.HazeEnd, from.ShadowTint, from.MiddleTint);
        (SunColor, SunIntensity, SkyColor, GroundColor, AmbientIntensity, Exposure, ShadowDistance, ShadowMapSize) = (from.SunColor, from.SunIntensity, from.SkyColor, from.GroundColor, from.AmbientIntensity, from.Exposure, from.ShadowDistance, from.ShadowMapSize);
    }
}
