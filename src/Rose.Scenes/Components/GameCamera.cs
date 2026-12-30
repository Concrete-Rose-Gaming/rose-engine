using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

public enum CameraShowsOn { Window, Pictures }

/// <summary>
/// What the player sees through. The first one that fills the window is used, so switch it off to look through the next. One that
/// fills a part of the window lies over that: a map in a corner, or a half for each of two players.
/// </summary>
public sealed partial class GameCamera : Behaviour
{
    [DataTip("2D: how many units fit from the bottom of the window to the top. Smaller is closer.")]
    public float ViewHeight = 720;
    [DataRange(10, 120)] [DataTip("3D: how wide it sees, in degrees from bottom to top.")]
    public float FieldOfView = 50;
    [DataTip("The name of an object to keep in view. It keeps the distance it starts with in 3D, and centres in 2D.")]
    public string Follow = "";
    [DataRange(0, 1)] [DataTip("0 sticks to what it follows; higher trails behind more softly.")]
    public float Softness = 0.3f;

    [DataTip("Window: the player looks through it. Pictures: it is seen only where a Camera Picture in the scene shows it, as on a television.")]
    public CameraShowsOn ShowsOn;
    [DataRange(0, 1)] [DataTip("Window: the part it fills, from 0 to 1: left, bottom, width and height. 0, 0, 1, 1 is all of it.")]
    public Vector4 Part = new(0, 0, 1, 1);
    [DataTip("How many pixels a Camera Picture of it has, across and up. More is sharper and takes longer to draw.")]
    public Vector2 PictureSize = new(640, 360);

    internal bool FillsWindow => Part.X <= 0 && Part.Y <= 0 && Part.X + Part.Z >= 1 && Part.Y + Part.W >= 1;
    internal (int Width, int Height) Pixels
    {
        get
        {
            return (Sane(PictureSize.X), Sane(PictureSize.Y));
            static int Sane(float pixels) => pixels >= 16 ? (int)MathF.Min(pixels, 2048) : 16; // a script may have made it not a number
        }
    }

    private Vector3? _offset;

    public override void Update(float seconds)
    {
        if (Follow.Length == 0 || Scene.Find(Follow) is not { } target) return;
        _offset ??= Scene.Is3D ? Object.WorldPosition - target.WorldPosition : new Vector3(0, 0, Object.WorldPosition.Z - target.WorldPosition.Z);
        var wanted = target.WorldPosition + _offset.Value;
        Object.WorldPosition = Softness <= 0 ? wanted : Vector3.Lerp(Object.WorldPosition, wanted, 1f - MathF.Exp(-seconds / (Softness * 0.5f)));
    }

    /// <summary>Look through it: the renderer's camera is placed where it is, and its picture gets its effects.</summary>
    internal void Apply(Renderer renderer)
    {
        Place(renderer.Camera, renderer.ViewSize, Scene.Is3D, Object.WorldPosition, Object.WorldOrientation, ViewHeight, FieldOfView);
        renderer.Effects = Object.Get<CameraEffects>()?.Now;
    }

    internal static void Place(Camera camera, (int Width, int Height) size, bool is3D, Vector3 position, Quaternion rotation, float viewHeight, float fieldOfView)
    {
        camera.Orthographic = !is3D;
        if (is3D)
        {
            camera.Position = position;
            camera.Rotation = rotation;
            camera.FieldOfViewY = Math.Clamp(fieldOfView, 5, 150) * MathF.PI / 180f;
            (camera.Near, camera.Far) = (0.1f, 1000f);
        }
        else
        {
            camera.Position = new Vector3(position.X, position.Y, 0);
            camera.Rotation = Quaternion.Identity;
            camera.Zoom = Math.Max(1, size.Height) / MathF.Max(1f, viewHeight);
            (camera.Near, camera.Far) = (-1000f, 1000f);
        }
    }
}
