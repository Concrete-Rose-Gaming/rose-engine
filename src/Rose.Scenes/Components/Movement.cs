using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

public enum ControlStyle
{
    /// <summary>Walks in every direction, seen from above (2D) or over the ground (3D).</summary>
    TopDown,
    /// <summary>Runs left and right, jumps and falls.</summary>
    Platformer,
}

/// <summary>Lets the player move the object with the keys or a gamepad, by the controls Left, Right, Up, Down and Jump of the project. Stops at solid colliders if it has one of its own, walks up slopes, and pushes what has a <see cref="Body"/>.</summary>
public sealed partial class PlayerControl : Behaviour
{
    public ControlStyle Style;
    [DataTip("Units per second. Around 250 suits a 2D scene, around 5 a 3D one.")]
    public float Speed = 250;
    [DataTip("How high a jump goes, in units. Used by the platformer style and in 3D.")]
    public float JumpHeight = 140;
    [DataTip("How fast it falls, in units per second per second. Used by the platformer style and in 3D.")]
    public float Gravity = 1800;
    [DataTip("Played at each jump. Leave empty for none.")]
    [DataKind(AssetKind.Sound)] public AssetId JumpSound;

    private float _fall;
    private bool _grounded, _jump, _held;

    public override void Update(float seconds)
    {
        // A press between two ticks still counts.
        var down = Input.Button("Jump").IsDown;
        if (down && !_held) _jump = true;
        _held = down;
    }

    public override void FixedUpdate(float seconds)
    {
        // A stick can be pushed part of the way, to go slower.
        var walk = new Vector2(Input.Button("Right").Value - Input.Button("Left").Value, Input.Button("Up").Value - Input.Button("Down").Value);
        // A picture drawn facing right looks the way it walks.
        if (!Scene.Is3D && walk.X != 0 && Object.Get<Sprite>() is { } sprite) sprite.FlipX = walk.X < 0;
        var falls = Scene.Is3D || Style == ControlStyle.Platformer;
        if (Style == ControlStyle.Platformer) walk.Y = 0;
        if (walk.LengthSquared() > 1) walk = Vector2.Normalize(walk);
        walk *= Speed * seconds;

        if (!falls)
        {
            _jump = false;
            Object.Move(walk);
            return;
        }
        if (_jump && _grounded)
        {
            _fall = MathF.Sqrt(2 * MathF.Max(0, Gravity) * MathF.Max(0, JumpHeight));
            Audio.Play(JumpSound);
        }
        _jump = false;
        _fall -= Gravity * seconds;
        var hit = Object.Walk(new Vector3(walk.X, _fall * seconds, Scene.Is3D ? walk.Y : 0));
        _grounded = (hit & Blocked.Below) != 0;
        if (_grounded || ((hit & Blocked.Above) != 0 && _fall > 0)) _fall = 0;
        // Models face the way they walk.
        if (Scene.Is3D && walk != Vector2.Zero) Object.Rotation.Y = MathF.Atan2(walk.X, walk.Y) * 180f / MathF.PI;
    }
}

/// <summary>Turns all the time.</summary>
public sealed partial class Spin : Behaviour
{
    [DataTip("Degrees per second around each axis. In 2D only z shows.")]
    public Vector3 Speed = new(0, 90, 90);

    public override void Update(float seconds) => Object.Rotation += Speed * seconds;
}
