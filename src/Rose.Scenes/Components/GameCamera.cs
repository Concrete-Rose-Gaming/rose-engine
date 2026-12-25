using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>What the player sees through. A scene uses its first one.</summary>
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

    private Vector3? _offset;

    public override void Update(float seconds)
    {
        if (Follow.Length == 0 || Scene.Find(Follow) is not { } target) return;
        _offset ??= Scene.Is3D ? Object.Position - target.Position : new Vector3(0, 0, Object.Position.Z - target.Position.Z);
        var wanted = target.Position + _offset.Value;
        Object.Position = Softness <= 0 ? wanted : Vector3.Lerp(Object.Position, wanted, 1f - MathF.Exp(-seconds / (Softness * 0.5f)));
    }

    internal void Apply(Camera camera, (int Width, int Height) size) => Place(camera, size, Scene.Is3D, Object.Position, Object.Rotation, ViewHeight, FieldOfView);

    internal static void Place(Camera camera, (int Width, int Height) size, bool is3D, Vector3 position, Vector3 rotation, float viewHeight, float fieldOfView)
    {
        camera.Orthographic = !is3D;
        if (is3D)
        {
            camera.Position = position;
            camera.Rotation = Quaternion.CreateFromYawPitchRoll(rotation.Y * MathF.PI / 180f, rotation.X * MathF.PI / 180f, rotation.Z * MathF.PI / 180f);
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
