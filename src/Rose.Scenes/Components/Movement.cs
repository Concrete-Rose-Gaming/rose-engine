using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>How the player moves an object.</summary>
public enum ControlStyle
{
    /// <summary>Walks in every direction, seen from above (2D) or over the ground (3D).</summary>
    TopDown,
    /// <summary>Runs left and right, jumps and falls.</summary>
    Platformer,
}

/// <summary>Lets the player move the object with the keys or a gamepad, by the controls Left, Right, Up, Down, Jump and Run of the project. Stops at solid colliders if it has one of its own, walks up slopes, and pushes what has a <see cref="Body"/>. Moving ground takes it along.</summary>
public sealed partial class PlayerControl : Behaviour
{
    /// <summary>Seen from above, or running and jumping.</summary>
    public ControlStyle Style;
    /// <summary>Units per second. Around 250 suits a 2D scene, around 5 a 3D one.</summary>
    [DataTip("Units per second. Around 250 suits a 2D scene, around 5 a 3D one.")]
    public float Speed = 250;
    /// <summary>The speed while Run is held. 0: it does not run.</summary>
    [DataTip("The speed while Run is held. 0: it does not run.")]
    public float RunSpeed;
    /// <summary>How many seconds it takes to get up to its speed, and to stop. 0 is at once.</summary>
    [DataTip("How many seconds it takes to get up to its speed, and to stop. 0 is at once.")]
    public float SpeedUpTime;
    /// <summary>How high a jump goes, in units. Used by the platformer style and in 3D.</summary>
    [DataTip("How high a jump goes, in units. Used by the platformer style and in 3D.")]
    public float JumpHeight = 140;
    /// <summary>How many jumps it has before it has to land: 2 for a double jump.</summary>
    [DataTip("How many jumps it has before it has to land: 2 for a double jump.")]
    public int Jumps = 1;
    /// <summary>Letting go of Jump early makes a lower jump.</summary>
    [DataTip("Letting go of Jump early makes a lower jump.")]
    public bool ShortJumps;
    /// <summary>How well it can be steered in the air. 1 is as on the ground, 0 not at all.</summary>
    [DataRange(0, 1)] [DataTip("How well it can be steered in the air. 1 is as on the ground, 0 not at all.")]
    public float AirControl = 1;
    /// <summary>How fast it falls, in units per second per second. Used by the platformer style and in 3D.</summary>
    [DataTip("How fast it falls, in units per second per second. Used by the platformer style and in 3D.")]
    public float Gravity = 1800;
    /// <summary>It goes up and down steps that are no higher than this, in units, as if they were not there. Around 0.3 suits a 3D scene.</summary>
    [DataTip("It goes up and down steps that are no higher than this, in units, as if they were not there. Around 0.3 suits a 3D scene.")]
    public float StepHeight;
    /// <summary>3D: Up is away from the camera, whichever way that looks. Off, it is always the same way.</summary>
    [DataTip("3D: Up is away from the camera, whichever way that looks. Off, it is always the same way.")]
    public bool ByCamera = true;
    /// <summary>3D: how many seconds it takes to turn around to the way it walks. 0 is at once.</summary>
    [DataTip("3D: how many seconds it takes to turn around to the way it walks. 0 is at once.")]
    public float TurnTime = 0.15f;
    /// <summary>Played at each jump. Leave empty for none.</summary>
    [DataTip("Played at each jump. Leave empty for none.")]
    [DataKind(AssetKind.Sound)] public AssetId JumpSound;

    /// <summary>A jump asked for a moment too early or too late counts: nobody presses to the frame.</summary>
    private const float Forgiven = 0.1f;

    public override RunsOn RunsOn => RunsOn.ServerAndOwner;

    private float _fall, _asked, _flown = 1;
    private int _jumped;
    private bool _grounded, _held, _rising;
    private Vector2 _going;

    public override void Update(float seconds)
    {
        // A press between two ticks still counts.
        var down = Input.Button("Jump").IsDown;
        if (down && !_held) _asked = Forgiven;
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
        if (Scene.Is3D && ByCamera && (Player?.Seen?.Look ?? Scene.MainCamera?.Object.WorldOrientation) is { } look) walk = ByLook(walk, look);
        Go(walk * (RunSpeed > 0 && Input.Button("Run").IsDown ? RunSpeed : Speed), seconds, falls && !_grounded);

        var before = Object.WorldPosition - Object.Ridden;
        if (!falls)
        {
            _asked = 0;
            Object.Move(_going * seconds);
            Stopped();
            return;
        }
        Jump(seconds);
        _fall -= Gravity * seconds;
        var hit = Object.Walk(new Vector3(_going.X, _fall, Scene.Is3D ? _going.Y : 0) * seconds, StepHeight);
        _grounded = (hit & Blocked.Below) != 0;
        if (_grounded) (_jumped, _flown, _rising) = (0, 0, false);
        else _flown += seconds;
        if (_grounded || ((hit & Blocked.Above) != 0 && _fall > 0)) _fall = 0;
        // Models face the way they walk.
        if (Scene.Is3D && walk != Vector2.Zero && Scene.MainCamera?.SeesFrom(Object) != true)
        {
            var turn = MathF.IEEERemainder(MathF.Atan2(walk.X, walk.Y) * 180f / MathF.PI - Object.Rotation.Y, 360);
            Object.Rotation.Y += TurnTime > 0 ? turn * (1 - MathF.Exp(-3 * seconds / TurnTime)) : turn;
        }
        Stopped();

        // Against a wall it does not stay at its speed, to be gone at once when the wall ends.
        void Stopped()
        {
            var speed = _going.Length();
            if (SpeedUpTime <= 0 || speed < 1e-4f) return;
            var gone = (Object.WorldPosition - Object.Ridden - before) / seconds;
            var along = Vector2.Dot(_going, falls ? new(gone.X, Scene.Is3D ? gone.Z : 0) : new(gone.X, gone.Y)) / speed;
            _going *= Math.Clamp(along / speed, 0, 1);
        }
    }

    private static Vector2 ByLook(Vector2 walk, Quaternion look)
    {
        var ahead = Vector3.Transform(Vector3.UnitZ, look);
        // Straight down, the top of the picture is ahead.
        if (MathF.Abs(ahead.Y) > 0.999f) ahead = Vector3.Transform(Vector3.UnitY, look);
        var to = Vector2.Normalize(new Vector2(ahead.X, ahead.Z));
        return walk.Y * to + walk.X * new Vector2(to.Y, -to.X);
    }

    private void Go(Vector2 wanted, float seconds, bool flies)
    {
        var control = flies ? Math.Clamp(AirControl, 0, 1) : 1;
        if (SpeedUpTime <= 0 && control >= 1) { _going = wanted; return; }
        var change = wanted - _going;
        var most = MathF.Max(MathF.Max(Speed, RunSpeed), 0) / (SpeedUpTime > 0 ? SpeedUpTime : Forgiven) * control * seconds;
        _going = change.Length() <= most ? wanted : _going + Vector2.Normalize(change) * most;
    }

    private void Jump(float seconds)
    {
        // Who has walked off an edge has used up the jump from the ground.
        var used = _jumped == 0 && _flown > Forgiven ? 1 : _jumped;
        if (_asked > 0 && used < Jumps)
        {
            _fall = MathF.Sqrt(2 * MathF.Max(0, Gravity) * MathF.Max(0, JumpHeight));
            (_jumped, _asked, _rising) = (used + 1, 0, true);
            Audio.Play(JumpSound);
        }
        _asked -= seconds;
        if (!_rising) return;
        if (_fall <= 0) _rising = false;
        else if (ShortJumps && !_held) (_fall, _rising) = (_fall * 0.45f, false);
    }
}

/// <summary>Turns all the time.</summary>
public sealed partial class Spin : Behaviour
{
    /// <summary>Degrees per second around each axis. In 2D only z shows.</summary>
    [DataTip("Degrees per second around each axis. In 2D only z shows.")]
    public Vector3 Speed = new(0, 90, 90);

    public override void Update(float seconds) => Object.Rotation += Speed * seconds;
}
