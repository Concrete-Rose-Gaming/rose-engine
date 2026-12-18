using System.Numerics;

namespace Rose.Render;

/// <summary>
/// The one light and the distance haze for 3D. Surfaces get one of three flat tones (full light,
/// <see cref="MiddleTint"/>, <see cref="ShadowTint"/>), which is the engine's default cel-shaded look.
/// </summary>
public sealed class ToonLighting
{
    /// <summary>Points from the scene towards the light. Any length but zero.</summary>
    public Vector3 ToLight { get; set; } = new(-0.45f, 0.8f, -0.4f);
    public Vector3 ShadowTint { get; set; } = new(0.50f, 0.48f, 0.62f);
    public Vector3 MiddleTint { get; set; } = new(0.78f, 0.75f, 0.80f);
    public Vector3 HazeColor { get; set; } = new(0.7f, 0.7f, 0.75f);
    /// <summary>Distance from the camera where haze begins. Haze is off until <see cref="HazeEnd"/> is larger.</summary>
    public float HazeStart { get; set; }
    /// <summary>Distance where only haze is left.</summary>
    public float HazeEnd { get; set; }
}
