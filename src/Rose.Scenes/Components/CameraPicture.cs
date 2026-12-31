using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// Shows what a camera of the scene sees, as a television or a map on a table does. It is flat and has the camera's proportions:
/// one unit high in a 3D scene, and as big as the camera's picture in a 2D one.
/// </summary>
public sealed partial class CameraPicture : Behaviour
{
    /// <summary>The name of the object with the Game Camera. It shows nothing while that is switched off.</summary>
    [DataTip("The name of the object with the Game Camera. It shows nothing while that is switched off.")]
    public string Camera = "";
    /// <summary>2D: higher layers are drawn over lower ones.</summary>
    [DataTip("2D: higher layers are drawn over lower ones.")]
    public int Layer;

    internal GameCamera? Source => string.IsNullOrEmpty(Camera) ? null : Scene.Find(Camera)?.Get<GameCamera>();

    /// <summary>Before the object's scale: one unit high in 3D, and a unit to a pixel in 2D.</summary>
    private Vector2 Size
    {
        get
        {
            var (width, height) = Source?.Pixels ?? (640, 360);
            return Scene.Is3D ? new(width / (float)height, 1) : new(width, height);
        }
    }

    public override (Vector3 Min, Vector3 Max)? Bounds => (new Vector3(Size * -0.5f, 0), new Vector3(Size * 0.5f, 0));

    public override void Draw(Renderer renderer) => Scene.Host.Views.Draw(renderer, this, Size);
}
