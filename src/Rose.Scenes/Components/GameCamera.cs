using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>Where the picture of a camera goes.</summary>
public enum CameraShowsOn
{
    /// <summary>In the game's window.</summary>
    Window,
    /// <summary>On things in the scene that show it, such as a screen or a mirror.</summary>
    Pictures,
}

/// <summary>
/// What the player sees through. The first one that fills the window is used, so switch it off to look through the next. One that
/// fills a part of the window lies over that: a map in a corner, or a half for each of two players.
/// </summary>
public sealed partial class GameCamera : Behaviour
{
    /// <summary>2D: how many units fit from the bottom of the window to the top. Smaller is closer.</summary>
    [DataTip("2D: how many units fit from the bottom of the window to the top. Smaller is closer.")]
    public float ViewHeight = 720;
    /// <summary>3D: how wide it sees, in degrees from bottom to top.</summary>
    [DataRange(10, 120)] [DataTip("3D: how wide it sees, in degrees from bottom to top.")]
    public float FieldOfView = 50;
    /// <summary>The name of an object to keep in view. Online, a player's own comes first. It keeps the distance it starts with in 3D, and centres in 2D.</summary>
    [DataTip("The name of an object to keep in view. Online, a player's own comes first. It keeps the distance it starts with in 3D, and centres in 2D.")]
    public string Follow = "";
    /// <summary>0 sticks to what it follows; higher trails behind more softly.</summary>
    [DataRange(0, 1)] [DataTip("0 sticks to what it follows; higher trails behind more softly.")]
    public float Softness = 0.3f;

    /// <summary>Window: the player looks through it. Pictures: it is seen only where a Camera Picture in the scene shows it, as on a television.</summary>
    [DataTip("Window: the player looks through it. Pictures: it is seen only where a Camera Picture in the scene shows it, as on a television.")]
    public CameraShowsOn ShowsOn;
    /// <summary>Window: the part it fills, from 0 to 1: left, bottom, width and height. 0, 0, 1, 1 is all of it.</summary>
    [DataRange(0, 1)] [DataTip("Window: the part it fills, from 0 to 1: left, bottom, width and height. 0, 0, 1, 1 is all of it.")]
    public Vector4 Part = new(0, 0, 1, 1);
    /// <summary>How many pixels a Camera Picture of it has, across and up. More is sharper and takes longer to draw.</summary>
    [DataTip("How many pixels a Camera Picture of it has, across and up. More is sharper and takes longer to draw.")]
    public Vector2 PictureSize = new(640, 360);

    /// <summary>3D: the player turns it around what it follows, with the mouse or the right stick of a gamepad.</summary>
    [DataTip("3D: the player turns it around what it follows, with the mouse or the right stick of a gamepad.")]
    public bool PlayerTurns;
    /// <summary>PlayerTurns: how far it stays from what it follows, in units, if no wall is in the way. 0 looks out of its eyes.</summary>
    [DataTip("PlayerTurns: how far it stays from what it follows, in units, if no wall is in the way. 0 looks out of its eyes.")]
    public float Distance = 5;
    /// <summary>PlayerTurns: how far above the place of what it follows it looks, in units: at the height of its eyes.</summary>
    [DataTip("PlayerTurns: how far above the place of what it follows it looks, in units: at the height of its eyes.")]
    public float LookHeight = 1.5f;
    /// <summary>PlayerTurns: how fast it turns. 2 is twice as fast.</summary>
    [DataTip("PlayerTurns: how fast it turns. 2 is twice as fast.")]
    public float TurnSpeed = 1;

    internal bool FillsWindow => Part.X <= 0 && Part.Y <= 0 && Part.X + Part.Z >= 1 && Part.Y + Part.W >= 1;
    internal (int Width, int Height) Pixels
    {
        get
        {
            return (Sane(PictureSize.X), Sane(PictureSize.Y));
            static int Sane(float pixels) => pixels >= 16 ? (int)MathF.Min(pixels, 2048) : 16; // a script may have made it not a number
        }
    }

    private Vector3? _offset, _pivot;
    /// <summary>A wall has pushed it so close that it would show what it follows from within.</summary>
    private bool _inside;

    /// <summary>It looks out of the eyes of an object, which is not seen itself then.</summary>
    internal bool SeesFrom(SceneObject o) => Scene.Is3D && PlayerTurns && Distance <= 0 && Follow.Length > 0 && Scene.FindMine(Follow) == o;

    public override void Update(float seconds)
    {
        _inside = false;
        if (Follow.Length == 0 || Scene.FindMine(Follow) is not { } target) return;
        if (Scene.Is3D && PlayerTurns) { Turn(target, seconds); return; }
        _offset ??= Scene.Is3D ? Object.WorldPosition - target.WorldPosition : new Vector3(0, 0, Object.WorldPosition.Z - target.WorldPosition.Z);
        var wanted = target.WorldPosition + _offset.Value;
        Object.WorldPosition = Softness <= 0 ? wanted : Vector3.Lerp(Object.WorldPosition, wanted, 1f - MathF.Exp(-seconds / (Softness * 0.5f)));
    }

    private void Turn(SceneObject target, float seconds)
    {
        var input = Input;
        input.HoldsMouse = true;
        // A stick turns half around in a second when it is pushed all the way.
        var turn = (input.MouseMoved * 0.12f + new Vector2(1, -1) * input.Stick(PadStick.Right) * 180 * seconds) * TurnSpeed;
        var look = Object.Rotation;
        look = new Vector3(Math.Clamp(MathF.IEEERemainder(look.X, 360) + turn.Y, -85, 85), look.Y + turn.X, 0);
        Object.Rotation = look;

        var wanted = target.WorldPosition + new Vector3(0, LookHeight, 0);
        // Eyes are where the head is; from behind it may trail a little.
        _pivot = _pivot is not { } last || Distance <= 0 || Softness <= 0 ? wanted : Vector3.Lerp(last, wanted, 1f - MathF.Exp(-seconds / (Softness * 0.2f)));
        var back = -Vector3.Transform(Vector3.UnitZ, Object.WorldOrientation);
        var far = MathF.Max(0, Distance);
        // In front of a wall, not in it or behind it.
        const float room = 0.25f;
        if (far > 0 && Scene.Look(_pivot.Value, back, far + room, target) is { } wall) far = MathF.Max(0.1f, wall.Distance - room);
        Object.WorldPosition = _pivot.Value + back * far;
        _inside = far < 0.6f;
        if (Distance <= 0) target.Rotation.Y = look.Y;
    }

    private PictureEffects? _plain;

    /// <summary>What its object says about its picture: Camera Effects, and the shaders of Picture Shaders in their order.</summary>
    private PictureEffects? EffectsNow()
    {
        var effects = Object.Behaviours.OfType<CameraEffects>().FirstOrDefault(e => !e.Faulted)?.Now;
        var steps = Object.Behaviours.OfType<PictureShader>().Where(s => s.Shader != default && s.Amount != 0);
        if (effects is null && steps.Any()) effects = _plain ??= new PictureEffects();
        if (effects is null) return null;
        effects.Steps.Clear();
        foreach (var s in steps) effects.Steps.Add(s.Now);
        return effects;
    }

    /// <summary>Look through it: the renderer's camera is placed where it is, and its picture gets its effects.</summary>
    internal void Apply(Renderer renderer)
    {
        Place(renderer.Camera, renderer.ViewSize, Scene.Is3D, Object.WorldPosition, Object.WorldOrientation, ViewHeight, FieldOfView);
        renderer.Effects = EffectsNow();
        Scene.Unseen = _inside || (Scene.Is3D && PlayerTurns && Distance <= 0 && Follow.Length > 0) ? Scene.FindMine(Follow) : null;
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
