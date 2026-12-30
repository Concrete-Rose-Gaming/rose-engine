using System.Numerics;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>Particles to start from, in the Add menu.</summary>
internal static class ParticleKinds
{
    public static IEnumerable<(string Name, Particles Particles, Vector3 Above)> All(bool in3D)
    {
        // Made for a 3D scene, where a person is about 2 units high. In a 2D one that is about 130.
        var unit = in3D ? 1f : 65f;
        yield return ("Fire", new Particles
        {
            Rate = 45, Life = 0.9f, Speed = 1.6f * unit, Spread = 14, Area = new Vector3(0.4f, 0, 0.4f) * unit, Size = 0.7f * unit, EndSize = 0.15f * unit,
            Color = new(1, 0.62f, 0.2f, 0.7f), EndColor = new(0.9f, 0.1f, 0.02f, 0), Shine = true,
        }, default);
        yield return ("Smoke", new Particles
        {
            Rate = 9, Life = 4, Speed = 0.8f * unit, Spread = 15, Drag = 0.2f, Turning = 40, Size = 0.5f * unit, EndSize = 1.8f * unit,
            Color = new(0.55f, 0.55f, 0.58f, 0.55f), EndColor = new(0.75f, 0.75f, 0.78f, 0),
        }, default);
        yield return ("Sparks", new Particles
        {
            Rate = 60, Life = 0.8f, Variety = 0.7f, Speed = 5 * unit, Spread = 35, Gravity = 9 * unit, Size = 0.09f * unit, EndSize = 0.03f * unit,
            Color = new(1, 0.85f, 0.45f, 1), EndColor = new(1, 0.4f, 0.1f, 0), Shine = true,
        }, default);
        yield return ("Bang", new Particles
        {
            Rate = 0, Burst = 70, Life = 0.9f, Variety = 0.8f, Speed = 6 * unit, Spread = 180, Drag = 3, Size = 0.8f * unit, EndSize = 0.1f * unit,
            Color = new(1, 0.7f, 0.3f, 0.9f), EndColor = new(0.8f, 0.15f, 0.05f, 0), Shine = true, RemoveWhenDone = true,
        }, default);
        yield return ("Snow", new Particles
        {
            // It is placed high, and its speed goes down.
            StartFull = true, Rate = 120, Life = 7, Speed = -1.2f * unit, Spread = 12, Area = new Vector3(16, 0, 16) * unit, Size = 0.09f * unit, EndSize = 0.09f * unit,
            Color = new(1, 1, 1, 0.9f), EndColor = new(1, 1, 1, 0.6f),
        }, new Vector3(0, 7, 0) * unit);
    }
}
