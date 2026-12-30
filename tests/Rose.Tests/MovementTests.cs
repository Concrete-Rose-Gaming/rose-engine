using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>What a character can do: steps, moving ground, jumps, and a camera that the player turns.</summary>
public sealed class MovementTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-move-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public MovementTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SceneObject With(Scene scene, string name, Vector3 at, params Behaviour[] behaviours)
    {
        var o = scene.Add(name);
        o.Position = at;
        foreach (var b in behaviours) o.Add(b);
        return o;
    }

    private static BoxCollider Box(float x, float y, float z) => new() { Size = new(x, y, z) };
    private static ScenePlayer Play(Scene scene) => new(scene, _ => throw new FileNotFoundException(), e => throw new Xunit.Sdk.XunitException(e));

    private static void Run(ScenePlayer player, float seconds, Action? each = null)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) { player.Update(1 / 60f); each?.Invoke(); player.FixedUpdate(1 / 60f); }
    }

    /// <summary>A floor, and someone 1 unit high on it, with feet at the place of the object.</summary>
    private (Scene Scene, SceneObject Me, PlayerControl Control) Level(bool is3D = true, bool box = false, float u = 1)
    {
        var scene = new Scene(_host) { Is3D = is3D };
        With(scene, "floor", new(0, -0.5f * u, 0), Box(200 * u, u, 200 * u));
        var control = new PlayerControl { Style = ControlStyle.Platformer, Speed = 4 * u, JumpHeight = 1 * u, Gravity = 20 * u, TurnTime = 0 };
        Collider body = box ? new BoxCollider { Size = new Vector3(0.6f, 1, 0.6f) * u, Offset = new Vector3(0, 0.5f, 0) * u } : new CapsuleCollider { Radius = 0.3f * u, Height = u, Offset = new Vector3(0, 0.5f, 0) * u };
        return (scene, With(scene, "me", new(0, 0.01f * u, 0), body, control), control);
    }

    // ---- steps ----

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void StairsAreWalkedUpAndDownAtAnEvenPace(bool is3D, bool box)
    {
        var u = is3D ? 1f : 64;
        var (scene, me, control) = Level(is3D, box, u);
        control.StepHeight = 0.3f * u;
        for (var i = 0; i < 10; i++) With(scene, "step", new Vector3(2 + i * 0.4f, 0.125f * (i + 1), 0) * u, Box(0.4f * u, 0.25f * (i + 1) * u, 4 * u));
        With(scene, "top", new Vector3(6.8f, 1.25f, 0) * u, Box(2 * u, 2.5f * u, 4 * u));
        var play = Play(scene);
        Run(play, 0.2f);
        _input.SetKey(Key.D, true);
        var last = me.Position;
        var slowest = float.MaxValue;
        void Watch()
        {
            slowest = MathF.Min(slowest, MathF.Abs(me.Position.X - last.X));
            last = me.Position;
        }
        Run(play, 0.1f);
        Run(play, 1.5f, Watch);
        Assert.InRange(me.Position.X / u, 6.2f, 6.5f);
        Assert.Equal(2.5f, me.Position.Y / u, 1);
        Assert.InRange(slowest / u, 0.06f, 0.067f); // a tick is 0.0667 of the way
        _input.SetKey(Key.D, false);
        _input.SetKey(Key.A, true);
        var flown = 0;
        Run(play, 1.6f, () => flown += me.InTheAir ? 1 : 0);
        Assert.Equal(0, flown);
        Assert.Equal(0, me.Position.Y / u, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsHigherThanAStepIsAWall(bool box)
    {
        var (scene, me, control) = Level(box: box);
        control.StepHeight = 0.3f;
        With(scene, "wall", new(2, 0.2f, 0), Box(1, 0.4f, 9));
        var crate = With(scene, "crate", new(0, 0.1f, 2), Box(0.2f, 0.2f, 0.2f), new Body { Mass = 1 });
        var play = Play(scene);
        _input.SetKey(Key.D, true);
        Run(play, 2);
        Assert.Equal(1.2f, me.Position.X, 1);
        Assert.Equal(0, me.Position.Y, 1);
        control.StepHeight = 0;
        (me.Position, crate.Position) = (new(0, 0, 0), new(0.8f, 0.1f, 0));
        control.StepHeight = 0.3f;
        Run(play, 0.3f);
        Assert.True(crate.Position.X > 0.95f, $"{crate.Position}"); // pushed, not stepped on
        Assert.InRange(me.Position.Y, -0.01f, 0.05f);
    }

    [Fact]
    public void UnderALowCeilingThereIsNoStep()
    {
        var (scene, me, control) = Level();
        control.StepHeight = 0.3f;
        With(scene, "step", new(3, 0.125f, 0), Box(2, 0.25f, 9));
        With(scene, "ceiling", new(3, 1.6f, 0), Box(2, 1, 9)); // 0.85 of room over the step
        var play = Play(scene);
        _input.SetKey(Key.D, true);
        Run(play, 2);
        Assert.InRange(me.Position.X, 1.5f, 2.1f);
        Assert.InRange(me.Position.Y, 0, 0.2f);
    }

    // ---- moving ground ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlatformTakesAlongWhoStandsOnIt(bool is3D)
    {
        var u = is3D ? 1f : 64;
        var (scene, me, _) = Level(is3D, u: u);
        var platform = With(scene, "platform", new Vector3(0, 0.25f, 0) * u, Box(3 * u, 0.5f * u, 3 * u));
        me.Position = new(0.5f * u, 0.51f * u, 0);
        var play = Play(scene);
        Run(play, 0.2f);
        Run(play, 2, () => platform.Position += new Vector3(2, 1, 0) * u / 60);
        Assert.InRange(Vector3.Distance(new Vector3(4.5f, 2.5f, 0), me.Position / u), 0, 0.02f);
        Run(play, 1, () => platform.Position -= new Vector3(0, 2, 0) * u / 60); // down again, and it does not hang in the air
        Assert.Equal(0.5f, me.Position.Y / u, 1);
        Assert.False(me.InTheAir);
        if (!is3D) return;

        platform.Position = new(4, 0.25f, 0);
        me.Position = new(5, 0.51f, 0);
        Run(play, 0.1f);
        me.Rotation = default;
        Run(play, 1, () => platform.Rotation.Y += 90 / 60f);
        Assert.InRange(Vector3.Distance(new Vector3(4, 0.5f, -1), me.Position), 0, 0.02f);
        Assert.Equal(90, me.Rotation.Y, 1);
    }

    [Fact]
    public void AJumpFromAPlatformLandsOnIt()
    {
        var (scene, me, control) = Level();
        var platform = With(scene, "platform", new(0, 0.25f, 0), Box(1, 0.5f, 1));
        me.Position = new(0, 0.51f, 0);
        var play = Play(scene);
        void Move() => platform.Position.X += 4 / 60f;
        Run(play, 0.5f, Move);
        var stood = me.Position.X - platform.Position.X;
        _input.SetKey(Key.Space, true);
        Run(play, 0.3f, Move);
        Assert.True(me.InTheAir && me.Position.Y > 1);
        Run(play, 0.7f, Move);
        Assert.False(me.InTheAir);
        Assert.Equal(0.5f, me.Position.Y, 2);
        Assert.Equal(stood, me.Position.X - platform.Position.X, 1);
    }

    // ---- jumping and speed ----

    private float HighestOf(ScenePlayer play, SceneObject me, float seconds)
    {
        var high = 0f;
        Run(play, seconds, () => high = MathF.Max(high, me.Position.Y));
        return high;
    }

    private void Tap(ScenePlayer play, float held = 1 / 60f)
    {
        _input.SetKey(Key.Space, true);
        Run(play, held);
        _input.SetKey(Key.Space, false);
    }

    [Fact]
    public void ASecondJumpInTheAirIsForThoseWhoHaveOne()
    {
        var (scene, me, control) = Level();
        var play = Play(scene);
        Run(play, 0.1f);
        Tap(play);
        Run(play, 0.25f);
        Tap(play);
        Assert.InRange(HighestOf(play, me, 1), 0.8f, 1.05f);
        control.Jumps = 2;
        Tap(play);
        Run(play, 0.25f);
        Tap(play);
        Run(play, 0.1f);
        Tap(play); // no third one
        Assert.InRange(HighestOf(play, me, 1), 1.75f, 2.05f);
    }

    [Fact]
    public void AJumpAMomentTooLateOrTooEarlyCounts()
    {
        var (scene, me, control) = Level();
        With(scene, "ledge", new(0, 1, 0), Box(2, 2, 2));
        me.Position = new(0.9f, 2.01f, 0);
        var play = Play(scene);
        Run(play, 0.1f);
        _input.SetKey(Key.D, true);
        while (!me.InTheAir) Run(play, 1 / 60f);
        Run(play, 0.05f);
        Tap(play);
        Assert.True(HighestOf(play, me, 0.3f) > 2.7f);
        while (me.Position.Y > 0.35f) Run(play, 1 / 60f);
        Tap(play); // still in the air, but nearly down
        Assert.True(me.InTheAir);
        Run(play, 0.1f);
        Assert.True(HighestOf(play, me, 0.3f) > 0.8f);

        me.Position = new(0.9f, 2.01f, 0);
        _input.SetKey(Key.D, false);
        Run(play, 0.5f);
        _input.SetKey(Key.D, true);
        while (!me.InTheAir) Run(play, 1 / 60f);
        Run(play, 0.2f);
        Tap(play); // much too late
        Assert.True(HighestOf(play, me, 0.2f) < 2);
    }

    [Fact]
    public void LettingGoOfJumpEarlyMakesALowerOne()
    {
        var (scene, me, control) = Level();
        control.ShortJumps = true;
        var play = Play(scene);
        Run(play, 0.1f);
        Tap(play, 0.05f);
        Assert.InRange(HighestOf(play, me, 1), 0.3f, 0.6f);
        _input.SetKey(Key.Space, true);
        Assert.InRange(HighestOf(play, me, 1), 0.9f, 1.05f);
    }

    [Fact]
    public void ItGetsUpToSpeedRunsAndIsHardToSteerInTheAir()
    {
        var (scene, me, control) = Level();
        (control.SpeedUpTime, control.RunSpeed, control.AirControl) = (0.5f, 8, 0);
        With(scene, "wall", new(-3, 1, 0), Box(1, 2, 9));
        var play = Play(scene);
        Run(play, 0.1f);
        float Speed()
        {
            var x = me.Position.X;
            Run(play, 1 / 60f);
            return (me.Position.X - x) * 60;
        }
        _input.SetKey(Key.D, true);
        Run(play, 0.1f);
        Assert.InRange(Speed(), 1, 2.5f);
        Run(play, 0.5f);
        Assert.Equal(4, Speed(), 1);
        _input.SetKey(Key.LeftShift, true);
        Run(play, 0.6f);
        Assert.Equal(8, Speed(), 1);
        Tap(play);
        _input.SetKey(Key.D, false);
        Run(play, 0.3f);
        Assert.Equal(8, Speed(), 1); // flies on
        Run(play, 1);
        Assert.Equal(0, Speed(), 2);

        // Against a wall there is no speed to keep.
        _input.SetKey(Key.A, true);
        Run(play, 4);
        Assert.Equal(-2.2f, me.Position.X, 1);
        _input.SetKey(Key.A, false);
        _input.SetKey(Key.D, true);
        Run(play, 0.1f);
        Assert.InRange(Speed(), 1, 2.5f);
    }

    // ---- the camera ----

    [Fact]
    public void UpIsAwayFromTheCamera()
    {
        var (scene, me, control) = Level();
        control.Style = ControlStyle.TopDown;
        var camera = With(scene, "camera", new(-5, 5, 0), new GameCamera());
        camera.Rotation = new(30, 90, 0);
        var play = Play(scene);
        Run(play, 0.1f);
        _input.SetKey(Key.W, true);
        Run(play, 1);
        Assert.InRange(Vector3.Distance(new(4, 0, 0), me.Position), 0, 0.1f);
        Assert.Equal(90, me.Rotation.Y, 1);
        _input.SetKey(Key.W, false);
        _input.SetKey(Key.D, true);
        Run(play, 1);
        Assert.InRange(Vector3.Distance(new(4, 0, -4), me.Position), 0, 0.1f);
        camera.Rotation = new(90, 0, 0); // from right above
        Run(play, 1);
        Assert.InRange(Vector3.Distance(new(8, 0, -4), me.Position), 0, 0.1f);
        camera.Rotation = new(30, 90, 0);
        control.ByCamera = false;
        Run(play, 1);
        Assert.InRange(Vector3.Distance(new(12, 0, -4), me.Position), 0, 0.1f);
    }

    [Fact]
    public void ThePlayerTurnsTheCameraAndWallsKeepItIn()
    {
        var (scene, me, _) = Level();
        var view = new GameCamera { Follow = "me", PlayerTurns = true, Distance = 4, LookHeight = 1, Softness = 0 };
        var camera = With(scene, "camera", new(0, 3, -4), view);
        var play = Play(scene);
        Run(play, 0.1f);
        Assert.InRange(Vector3.Distance(new(0, 1, -4), camera.Position), 0, 0.02f);
        Assert.True(_input.HoldsMouse);
        _input.SetPointer(new(5, 5));
        Assert.False(_input.HasPointer);

        void Mouse(float x, float y)
        {
            _input.AddMouseMove(new(x, y));
            play.Update(1 / 60f);
            _input.EndFrame();
            play.Update(1 / 60f);
        }
        Mouse(750, 0); // to the right, so the camera goes around to the left
        Assert.InRange(Vector3.Distance(new(-4, 1, 0), camera.Position), 0, 0.02f);
        With(scene, "wall", new(-3, 1, 0), Box(1, 4, 9));
        Mouse(0, 0);
        Assert.Equal(-2.25f, camera.Position.X, 2);
        Mouse(0, 5000); // not over the top
        Assert.Equal(85, camera.Rotation.X, 2);
        Assert.False(view.SeesFrom(me));

        // Out of its eyes: it looks where the player looks, and is not in the picture.
        view.Distance = 0;
        Mouse(-375, -5000);
        Assert.InRange(Vector3.Distance(new(0, 1, 0), camera.Position), 0, 0.02f);
        Assert.Equal((-85, 45), (MathF.Round(camera.Rotation.X), MathF.Round(me.Rotation.Y)));
        Assert.True(view.SeesFrom(me));

        play.Stop();
        Assert.False(_input.HoldsMouse);
    }
}
