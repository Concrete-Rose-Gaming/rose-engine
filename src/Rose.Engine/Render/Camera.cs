using System.Numerics;

namespace Rose.Render;

/// <summary>
/// One camera type for 2D and 3D (constraint 4): an orthographic-or-perspective flag.
/// World space is left-handed, +x right, +y up, +z into the screen. In orthographic mode one world
/// unit is one pixel at Zoom 1 and <see cref="Position"/> is the centre of the view.
/// </summary>
public sealed class Camera
{
    /// <summary>Where the camera is.</summary>
    public Vector3 Position { get; set; }
    /// <summary>Which way the camera faces. Identity looks along +z, which is what 2D uses.</summary>
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    /// <summary>How big things are when it is orthographic: pixels for one unit.</summary>
    public float Zoom { get; set; } = 1f;
    /// <summary>Everything has the same size, however far away: for 2D. Otherwise it is in perspective.</summary>
    public bool Orthographic { get; set; } = true;
    /// <summary>How much it sees from bottom to top in perspective, in radians.</summary>
    public float FieldOfViewY { get; set; } = MathF.PI / 3f;
    /// <summary>The nearest distance that is drawn. Above 0 in perspective.</summary>
    public float Near { get; set; } = -1000f;
    /// <summary>The furthest distance that is drawn.</summary>
    public float Far { get; set; } = 1000f;

    internal Camera Copy() => (Camera)MemberwiseClone();
    internal void Set(Camera c) => (Position, Rotation, Zoom, Orthographic, FieldOfViewY, Near, Far) = (c.Position, c.Rotation, c.Zoom, c.Orthographic, c.FieldOfViewY, c.Near, c.Far);

    /// <summary>The direction that it looks in. Its length is 1.</summary>
    public Vector3 Forward => Vector3.Transform(Vector3.UnitZ, Rotation);

    /// <summary>The matrix from the world to what the camera sees.</summary>
    public Matrix4x4 View => Rotation.IsIdentity
        ? Matrix4x4.CreateTranslation(-Position)
        : Matrix4x4.CreateTranslation(-Position) * Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(Rotation));

    /// <summary>The matrix from what the camera sees to the screen.</summary>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public Matrix4x4 Projection(float viewportWidth, float viewportHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0) return Matrix4x4.Identity;
        if (Orthographic)
        {
            var hw = viewportWidth * 0.5f / Zoom;
            var hh = viewportHeight * 0.5f / Zoom;
            return Rose.Projection.OrthoOffCenter(-hw, hw, -hh, hh, Near, Far);
        }
        return Rose.Projection.PerspectiveFov(FieldOfViewY, viewportWidth / viewportHeight, Math.Max(Near, 0.01f), Far);
    }

    /// <summary>The matrix from the world to the screen.</summary>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public Matrix4x4 ViewProjection(float viewportWidth, float viewportHeight) => View * Projection(viewportWidth, viewportHeight);

    /// <summary>Screen pixel (origin top-left, +y down) to world position on the z=0 plane (orthographic).</summary>
    /// <param name="screen">The pixel.</param>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public Vector2 ScreenToWorld(Vector2 screen, float viewportWidth, float viewportHeight)
    {
        var ndc = new Vector2(screen.X / viewportWidth * 2f - 1f, 1f - screen.Y / viewportHeight * 2f);
        Matrix4x4.Invert(ViewProjection(viewportWidth, viewportHeight), out var inv);
        var w = Vector4.Transform(new Vector4(ndc, 0.5f, 1f), inv);
        return new Vector2(w.X, w.Y) / w.W;
    }

    /// <summary>The line of sight through a screen pixel (origin top-left, +y down), for picking with the mouse.</summary>
    /// <param name="screen">The pixel.</param>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public Ray ScreenToRay(Vector2 screen, float viewportWidth, float viewportHeight)
    {
        var x = screen.X / viewportWidth * 2f - 1f;
        var y = 1f - screen.Y / viewportHeight * 2f;
        if (Orthographic)
        {
            var offset = new Vector3(x * viewportWidth * 0.5f / Zoom, y * viewportHeight * 0.5f / Zoom, Near);
            return new Ray(Position + Vector3.Transform(offset, Rotation), Forward);
        }
        // Built from the angles, not by inverting the projection, which loses precision far from the near plane.
        var tan = MathF.Tan(FieldOfViewY * 0.5f);
        var local = new Vector3(x * tan * viewportWidth / viewportHeight, y * tan, 1f);
        return new Ray(Position, Vector3.Normalize(Vector3.Transform(local, Rotation)));
    }

    /// <summary>Is a world point in front of the camera? <see cref="WorldToScreen"/> mirrors points behind it.</summary>
    /// <param name="world">The point.</param>
    public bool IsInFront(Vector3 world) => Orthographic || Vector3.Dot(world - Position, Forward) > Math.Max(Near, 0.01f);

    /// <summary>World position to screen pixel (origin top-left, +y down). In perspective, ask <see cref="IsInFront"/> first.</summary>
    /// <param name="world">The point.</param>
    /// <param name="viewportWidth">The width of the picture in pixels.</param>
    /// <param name="viewportHeight">The height of the picture in pixels.</param>
    public Vector2 WorldToScreen(Vector3 world, float viewportWidth, float viewportHeight)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), ViewProjection(viewportWidth, viewportHeight));
        var ndc = new Vector2(clip.X, clip.Y) / clip.W;
        return new Vector2((ndc.X + 1f) * 0.5f * viewportWidth, (1f - ndc.Y) * 0.5f * viewportHeight);
    }
}
