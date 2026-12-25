using System.Numerics;

namespace Rose;

/// <summary>A half-line in world space. <see cref="Direction"/> has length 1, so distances along it are world units.</summary>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction)
{
    public Vector3 At(float distance) => Origin + Direction * distance;

    /// <summary>Where the ray meets the horizontal plane at height <paramref name="y"/>. False if it never does.</summary>
    public bool TryHitHeight(float y, out float distance)
    {
        distance = 0;
        if (MathF.Abs(Direction.Y) < 1e-6f) return false;
        distance = (y - Origin.Y) / Direction.Y;
        return distance >= 0;
    }
}
