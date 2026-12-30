using System.Numerics;

namespace Rose;

/// <summary>
/// Projection helpers for SDL_GPU's clip space: left-handed, x and y in [-1,1] with +y up, depth in [0,1].
/// Written once, tested, never thought about again.
/// </summary>
public static class Projection
{
    /// <summary>
    /// Orthographic projection mapping the world rectangle [left,right]x[bottom,top] to clip space,
    /// with z in [near,far] mapped to depth [0,1]. Row-vector convention (System.Numerics): clip = v * M.
    /// </summary>
    /// <param name="left">The world x at the left edge.</param>
    /// <param name="right">The world x at the right edge.</param>
    /// <param name="bottom">The world y at the bottom edge.</param>
    /// <param name="top">The world y at the top edge.</param>
    /// <param name="near">The nearest z that is drawn.</param>
    /// <param name="far">The furthest z that is drawn.</param>
    public static Matrix4x4 OrthoOffCenter(float left, float right, float bottom, float top, float near, float far) =>
        Matrix4x4.CreateOrthographicOffCenterLeftHanded(left, right, bottom, top, near, far);

    /// <summary>A projection in which things get smaller further away.</summary>
    /// <param name="fovY">How much is seen from bottom to top, in radians.</param>
    /// <param name="aspect">The width of the picture divided by its height.</param>
    /// <param name="near">The nearest distance that is drawn. Above 0.</param>
    /// <param name="far">The furthest distance that is drawn.</param>
    public static Matrix4x4 PerspectiveFov(float fovY, float aspect, float near, float far) =>
        Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(fovY, aspect, near, far);

    /// <summary>A view matrix for a camera that looks at a point.</summary>
    /// <param name="eye">Where the camera is.</param>
    /// <param name="target">The point in the middle of the picture.</param>
    /// <param name="up">The direction that is up in the picture. Not the same as the way it looks.</param>
    public static Matrix4x4 LookAt(Vector3 eye, Vector3 target, Vector3 up) =>
        Matrix4x4.CreateLookAtLeftHanded(eye, target, up);
}
