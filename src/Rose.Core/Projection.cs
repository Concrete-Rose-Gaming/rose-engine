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
    public static Matrix4x4 OrthoOffCenter(float left, float right, float bottom, float top, float near, float far) =>
        Matrix4x4.CreateOrthographicOffCenterLeftHanded(left, right, bottom, top, near, far);

    public static Matrix4x4 PerspectiveFov(float fovY, float aspect, float near, float far) =>
        Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(fovY, aspect, near, far);

    public static Matrix4x4 LookAt(Vector3 eye, Vector3 target, Vector3 up) =>
        Matrix4x4.CreateLookAtLeftHanded(eye, target, up);
}
