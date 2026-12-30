using System.Numerics;

namespace Rose;

/// <summary>A half-line in world space. <see cref="Direction"/> has length 1, so distances along it are world units.</summary>
/// <param name="Origin">Where it begins.</param>
/// <param name="Direction">Which way it goes. Its length must be 1.</param>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction)
{
    /// <summary>The point on the ray that is this far from its origin.</summary>
    /// <param name="distance">How far, in world units.</param>
    public Vector3 At(float distance) => Origin + Direction * distance;

    /// <summary>Where the ray meets the horizontal plane at height <paramref name="y"/>. False if it never does.</summary>
    /// <param name="y">The height of the plane.</param>
    /// <param name="distance">How far along the ray they meet, when the result is true.</param>
    public bool TryHitHeight(float y, out float distance)
    {
        distance = 0;
        if (MathF.Abs(Direction.Y) < 1e-6f) return false;
        distance = (y - Origin.Y) / Direction.Y;
        return distance >= 0;
    }
}
