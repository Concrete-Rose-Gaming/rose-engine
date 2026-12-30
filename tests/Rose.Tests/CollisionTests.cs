using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Colliders of every shape and turn, walking on slopes, looking along a line, and what physics moves.</summary>
public sealed class CollisionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-collide-").FullName;
    private readonly Input _input = new();
    private readonly SceneHost _host;

    public CollisionTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), _input);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene NewScene(bool is3D = false) => new(_host) { Name = "test", Is3D = is3D };

    private static SceneObject With(Scene scene, string name, Vector3 at, params Behaviour[] behaviours)
    {
        var o = scene.Add(name);
        o.Position = at;
        foreach (var b in behaviours) o.Add(b);
        return o;
    }

    private static BoxCollider Box(float x, float y, float z = 1, bool solid = true) => new() { Size = new(x, y, z), Solid = solid };

    private static ScenePlayer Play(Scene scene) => new(scene, _ => throw new FileNotFoundException(), e => throw new Xunit.Sdk.XunitException(e));

    private static void Run(ScenePlayer player, float seconds)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) { player.Update(1 / 60f); player.FixedUpdate(1 / 60f); }
    }

    // ---- shapes ----

    [Fact]
    public void ABallRollsPastACornerThatABoxCatchesOn()
    {
        var scene = NewScene();
        With(scene, "wall", new(100, 0, 0), Box(40, 40));
        var box = With(scene, "box", new(0, 38, 0), Box(40, 40));
        var ball = With(scene, "ball", new(0, 38, 0), new BallCollider { Radius = 20 });
        Assert.Equal(Blocked.X, box.Move(new Vector2(200, 0)));
        Assert.Equal(60, box.Position.X, 1);
        box.Active = false;
        for (var i = 0; i < 100; i++) ball.Move(new Vector2(2, 0));
        Assert.InRange(ball.Position.Y, 39.9f, 45);
        Assert.InRange(ball.Position.X, 100, 201);
    }

    [Fact]
    public void ACollidersShapeTurnsAndGrowsWithItsObjectAndWhatItHangsOn()
    {
        var scene = NewScene();
        var arm = scene.Add("arm");
        (arm.Rotation, arm.Scale) = (new(0, 0, 45), new(2, 2, 1));
        var plank = With(scene, "plank", default, Box(100, 10));
        plank.Rotation = new(0, 0, 45);
        plank.SetParent(arm, stay: false);
        // Upright now, 200 high and 20 wide.
        var me = With(scene, "me", new(-100, 95, 0), Box(10, 10));
        Assert.Equal(Blocked.X, me.Move(new Vector2(500, 0)));
        Assert.Equal(-15, me.Position.X, 1);
        me.Position = new(-100, 106, 0);
        Assert.Equal(Blocked.None, me.Move(new Vector2(500, 0)));
    }

    [Fact]
    public void ACapsuleIsAsHighAsItSays()
    {
        var scene = NewScene(is3D: true);
        With(scene, "floor", new(0, -0.5f, 0), Box(20, 1, 20));
        var me = With(scene, "me", new(0, 5, 0), new CapsuleCollider { Radius = 0.3f, Height = 1.8f });
        Assert.Equal(Blocked.Below, me.Move(new Vector3(0, -10, 0)));
        Assert.Equal(0.9f, me.Position.Y, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingCatchesOnTheSeamsOfAFloorOfTiles(bool is3D)
    {
        var scene = NewScene(is3D);
        var u = is3D ? 1f : 64f;
        for (var i = 0; i < 60; i++) With(scene, "tile", new(i * u, 0, 0), Box(u, u, is3D ? 9 : 1));
        var player = With(scene, "me", new(0, 3 * u, 0), Box(u * 0.7f, u, u), new PlayerControl { Style = ControlStyle.Platformer, Speed = u * 5, Gravity = u * 20, JumpHeight = u });
        var play = Play(scene);
        Run(play, 1);
        _input.SetKey(Key.D, true);
        Run(play, 8);
        _input.SetKey(Key.D, false);
        Assert.Equal(40 * u, player.Position.X, is3D ? 1 : 0);
        Assert.Equal(u, player.Position.Y, is3D ? 2 : 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARampIsWalkedUpFromItsThinEndAndIsAWallFromTheOther(bool is3D)
    {
        var scene = NewScene(is3D);
        var u = is3D ? 1f : 64f;
        var ahead = is3D ? Vector3.UnitZ : Vector3.UnitX;
        With(scene, "floor", new(0, -0.5f * u, 0), Box(100 * u, u, 100 * u));
        With(scene, "ramp", new(0, u, 0), new RampCollider { Size = is3D ? new(4, 2, 4) : new(4 * u, 2 * u, 1) });
        var me = With(scene, "me", ahead * (-4 * u) + new Vector3(0, u, 0), new CapsuleCollider { Radius = 0.3f * u, Height = u }, new PlayerControl { Style = is3D ? ControlStyle.TopDown : ControlStyle.Platformer, Speed = 4 * u, JumpHeight = 1, Gravity = 20 * u });
        var play = Play(scene);
        Run(play, 0.5f);
        var on = is3D ? Key.W : Key.D;
        _input.SetKey(on, true);
        Run(play, 1);
        Assert.InRange(me.Position.Y / u, 1.45f, 1.7f); // the middle of the ramp
        Assert.InRange(Vector3.Dot(me.Position, ahead) / u, -0.1f, 0.1f);
        Run(play, 1.5f);
        Assert.InRange(me.Position.Y / u, 0.49f, 0.51f);
        _input.SetKey(on, false);
        _input.SetKey(is3D ? Key.S : Key.A, true);
        Run(play, 2);
        Assert.Equal(2.3f, Vector3.Dot(me.Position, ahead) / u, 1);
        var seen = scene.Look(new Vector3(0, u, 0) + ahead * 5 * u, -ahead, 9 * u, me)!.Value;
        Assert.InRange(Vector3.Distance(ahead, seen.Normal), 0, 0.001f);
        Assert.Equal(3, seen.Distance / u, 2);
    }

    [Fact]
    public void ABallRollsDownARamp()
    {
        var scene = NewScene();
        With(scene, "floor", new(0, -10, 0), Box(4000, 20));
        With(scene, "ramp", new(0, 50, 0), new RampCollider { Size = new(300, 100, 1) });
        var ball = With(scene, "ball", new(80, 130, 0), new BallCollider { Radius = 20 }, new Body());
        Run(Play(scene), 2);
        Assert.True(ball.Position.X < -200, $"{ball.Position}");
        Assert.InRange(ball.Position.Y, 19, 21);
        Assert.True(ball.Rotation.Z != 0);
    }

    [Fact]
    public void WhatWasPutIntoAWallComesOutTheShortWay()
    {
        var scene = NewScene();
        With(scene, "wall", default, Box(200, 40));
        var me = With(scene, "me", new(0, 25, 0), Box(20, 20));
        me.Move(new Vector2(0.001f, 0));
        Assert.Equal(30, me.Position.Y, 1);
    }

    [Fact]
    public void ACornerHoldsWhatRunsIntoIt()
    {
        var scene = NewScene(is3D: true);
        With(scene, "right", new(3, 0, 0), Box(1, 10, 10)).Rotation = new(0, 20, 0);
        With(scene, "ahead", new(0, 0, 3), Box(10, 10, 1));
        var me = With(scene, "me", default, new CapsuleCollider { Radius = 0.4f, Height = 1.6f });
        for (var i = 0; i < 100; i++) me.Move(new Vector3(0.3f, 0, 0.3f));
        var there = me.Position;
        Assert.Equal(2.1f, there.Z, 2);
        for (var i = 0; i < 100; i++) me.Move(new Vector3(0.3f, 0, 0.3f));
        Assert.InRange(Vector3.Distance(there, me.Position), 0, 0.01f);
    }

    // ---- walking ----

    private (ScenePlayer Play, SceneObject Me) OnASlope(float degrees, bool is3D, bool box)
    {
        var scene = NewScene(is3D);
        var u = is3D ? 1f : 64f;
        With(scene, "slope", default, Box(100 * u, u, 20 * u)).Rotation = new(0, 0, degrees);
        var me = With(scene, "me", new(0, 5 * u, 0), box ? Box(0.6f * u, u, 0.6f * u) : new CapsuleCollider { Radius = 0.3f * u, Height = u },
            new PlayerControl { Style = ControlStyle.Platformer, Speed = 5 * u, Gravity = 20 * u, JumpHeight = u, TurnTime = 0 });
        var play = Play(scene);
        Run(play, 1.5f);
        return (play, me);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnASlopeItStandsStillAndWalksUpAndDownAtAnEvenPace(bool is3D, bool box)
    {
        var (play, me) = OnASlope(40, is3D, box);
        var u = is3D ? 1f : 64f;
        var there = me.Position;
        Run(play, 2);
        Assert.InRange(Vector3.Distance(there, me.Position) / u, 0, 0.001f);
        _input.SetKey(Key.D, true);
        Run(play, 1);
        var up = me.Position - there;
        Assert.Equal(5, up.X / u, 1);
        Assert.Equal(5 * MathF.Tan(40 * MathF.PI / 180), up.Y / u, 1);
        _input.SetKey(Key.D, false);
        _input.SetKey(Key.A, true);
        Run(play, 1);
        Assert.InRange(Vector3.Distance(there, me.Position) / u, 0, 0.05f);
        // Still on the ground all the way down, or it could not jump.
        _input.SetKey(Key.Space, true);
        Run(play, 0.1f);
        _input.SetKey(Key.Space, false);
        _input.SetKey(Key.A, false);
        Assert.True(me.Position.Y > there.Y);
    }

    [Fact]
    public void WalkingOnTheSpotStillStands()
    {
        var scene = NewScene();
        With(scene, "floor", new(0, -10, 0), Box(1000, 20));
        var me = With(scene, "me", new(0, 11, 0), Box(20, 20));
        Assert.Equal(Blocked.None, me.Walk(default)); // a little above it
        Assert.Equal(Blocked.Below, me.Walk(new Vector3(0, -5, 0)));
        for (var i = 0; i < 10; i++) Assert.Equal(Blocked.Below, me.Walk(default));
        Assert.Equal(10, me.Position.Y, 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItSlidesOffASlopeThatIsTooSteep(bool is3D)
    {
        var (play, me) = OnASlope(60, is3D, box: false);
        var there = me.Position;
        _input.SetKey(Key.D, true);
        Run(play, 0.5f);
        _input.SetKey(Key.D, false);
        Assert.True(me.Position.Y < there.Y - (is3D ? 1 : 64), $"{there} to {me.Position}");
    }

    [Fact]
    public void ItStandsInAGapBetweenTwoSteepSlopes()
    {
        var scene = NewScene();
        With(scene, "left", new(-100, 0, 0), Box(400, 20)).Rotation = new(0, 0, -60);
        With(scene, "right", new(100, 0, 0), Box(400, 20)).Rotation = new(0, 0, 60);
        var me = With(scene, "me", new(0, 200, 0), new BallCollider { Radius = 20 }, new PlayerControl { Style = ControlStyle.Platformer, Gravity = 1800, JumpHeight = 100 });
        var play = Play(scene);
        Run(play, 2);
        var there = me.Position.Y;
        _input.SetKey(Key.Space, true);
        Run(play, 0.15f);
        _input.SetKey(Key.Space, false);
        Assert.True(me.Position.Y > there + 30);
    }

    // ---- looking ----

    [Fact]
    public void LookingFindsTheNearestSolidThingAndWhereItIsMet()
    {
        var scene = NewScene();
        var me = With(scene, "me", default, Box(20, 20));
        With(scene, "coin", new(50, 0, 0), Box(20, 20, solid: false));
        With(scene, "far", new(400, 0, 0), Box(20, 200));
        var ball = With(scene, "ball", new(200, 0, 7), new BallCollider { Radius = 30 });
        var seen = scene.Look(Vector2.Zero, new Vector2(5, 0), 1000, me);
        Assert.Same(ball, seen!.Value.Object);
        Assert.Equal(170, seen.Value.Distance, 1);
        Assert.Equal(170, seen.Value.Point.X, 1);
        Assert.Equal(-1, seen.Value.Normal.X, 2);
        Assert.Null(scene.Look(Vector2.Zero, new Vector2(1, 0), 160, me));
        Assert.Null(scene.Look(Vector2.Zero, new Vector2(-1, 0), 1e6f, me));
        // From inside its own collider it looks out.
        Assert.Same(ball, scene.Look(Vector2.Zero, Vector2.UnitX, 1000)!.Value.Object);
        Assert.Null(scene.Look(Vector2.Zero, default, 1000));
        Assert.Null(scene.Look(Vector2.Zero, new Vector2(float.NaN, 0), 1000));
    }

    // ---- touching ----

    private sealed class Log : Behaviour
    {
        public readonly List<string> Said = new();
        public override string DataTypeName => "Log";
        public override void OnTouch(SceneObject other) => Said.Add("+" + other.Name);
        public override void OnLeave(SceneObject other) => Said.Add("-" + other.Name);
    }

    [Fact]
    public void TouchingGoesByTheShapeAndLeavingIsToldToo()
    {
        var scene = NewScene();
        var log = new Log();
        With(scene, "plate", default, new BallCollider { Radius = 50, Solid = false }, log);
        var me = With(scene, "me", new(48, 48, 0), Box(10, 10));
        var play = Play(scene);
        Run(play, 0.1f);
        Assert.Empty(log.Said); // in the corner of its square, not in the circle
        me.Position = new(30, 30, 0);
        Run(play, 0.1f);
        me.Position = new(300, 30, 0);
        Run(play, 0.1f);
        me.Position = default;
        Run(play, 0.1f);
        me.Destroy();
        Run(play, 0.1f);
        Assert.Equal(["+me", "-me", "+me", "-me"], log.Said);
    }

    // ---- bodies ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APileOfCratesFallsAndComesToRest(bool is3D)
    {
        var scene = NewScene(is3D);
        var u = is3D ? 1f : 64f;
        With(scene, "floor", new(0, -0.5f * u, 0), Box(100 * u, u, 100 * u));
        var crates = Enumerable.Range(0, 5).Select(i => With(scene, "crate", new(0, (0.7f + i * 1.2f) * u, 3), Box(u, u, u), new Body())).ToList();
        var play = Play(scene);
        Run(play, 4);
        for (var i = 0; i < crates.Count; i++)
        {
            Assert.InRange(crates[i].Position.Y / u, i + 0.48f, i + 0.51f);
            Assert.InRange(MathF.Abs(crates[i].Position.X) / u, 0, 0.02f);
            Assert.Equal(3, crates[i].Position.Z, 1);
            Assert.Equal(default, crates[i].Get<Body>()!.Velocity);
        }
        // Take the lowest away: asleep or not, the rest comes down.
        crates[0].Destroy();
        Run(play, 2);
        Assert.InRange(crates[1].Position.Y / u, 0.48f, 0.51f);
        Assert.InRange(crates[4].Position.Y / u, 3.48f, 3.51f);
        Assert.NotNull(scene.Physics);
        play.Stop();
        Assert.Null(scene.Physics);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(4, 1.25f)]
    public void ThePlayerPushesACrateHeavyOnesSlower(float mass, float pace)
    {
        var scene = NewScene(is3D: true);
        With(scene, "floor", new(0, -0.5f, 0), Box(100, 1, 100));
        var crate = With(scene, "crate", new(2, 0.5f, 0), Box(1, 1, 1), new Body { Mass = mass });
        var me = With(scene, "me", new(0, 0.6f, 0), new CapsuleCollider { Radius = 0.3f, Height = 1 }, new PlayerControl { Speed = 5, JumpHeight = 1, Gravity = 20 });
        var play = Play(scene);
        Run(play, 1);
        _input.SetKey(Key.D, true);
        Run(play, 1);
        var from = crate.Position.X;
        Run(play, 1);
        _input.SetKey(Key.D, false);
        Assert.InRange(crate.Position.X - from, pace * 0.85f, pace * 1.05f);
        Assert.InRange(crate.Position.X - me.Position.X, 0.77f, 0.95f);
        Assert.InRange(crate.Position.Y, 0.48f, 0.55f);
        Run(play, 2);
        from = crate.Position.X;
        Run(play, 1);
        Assert.Equal(from, crate.Position.X, 3);
    }

    [Fact]
    public void SeenFromAboveAPushedThingGlidesToAStop()
    {
        var scene = NewScene();
        var puck = With(scene, "puck", default, new BallCollider { Radius = 20 }, new Body { Weight = 0, Drag = 5, Velocity = new(500, 0, 0) });
        var play = Play(scene);
        Run(play, 3);
        Assert.InRange(puck.Position.X, 80, 110);
        Assert.Equal(0, puck.Position.Y, 2);
    }

    [Fact]
    public void ABouncyBallBouncesAndEveryBounceIsATouch()
    {
        var scene = NewScene();
        var log = new Log();
        With(scene, "floor", new(0, -10, 0), Box(1000, 20));
        var ball = With(scene, "ball", new(0, 300, 0), new BallCollider { Radius = 20 }, new Body { Bounce = 0.8f, Friction = 0 }, log);
        var play = Play(scene);
        Run(play, 0.7f);
        var top = 0f;
        for (var i = 0; i < 60; i++) { Run(play, 1 / 60f); top = MathF.Max(top, ball.Position.Y); }
        Assert.InRange(top, 150, 230);
        Assert.Equal(["+floor", "-floor"], log.Said.Take(2));
    }

    [Fact]
    public void AThingWithPartsFallsAsOneAndABallRollsDownASlope()
    {
        var scene = NewScene(is3D: true);
        With(scene, "floor", new(0, -0.5f, 0), Box(100, 1, 100));
        // A hammer: the head hangs on the handle, and is heavier on one side.
        var hammer = With(scene, "hammer", new(0, 3, 0), Box(0.2f, 2, 0.2f), new Body());
        var head = With(scene, "head", new(0.6f, 0.9f, 0), Box(1, 0.4f, 0.4f));
        head.SetParent(hammer, stay: false);
        var slope = With(scene, "slope", new(20, 2, 0), Box(10, 0.2f, 10));
        slope.Rotation = new(0, 0, 20);
        var ball = With(scene, "ball", new(22, 5, 0), new BallCollider { Radius = 0.5f }, new Body());
        var play = Play(scene);
        Run(play, 3);
        Assert.True(MathF.Abs(hammer.World.M22) < 0.6f, "it fell over");
        Assert.InRange(hammer.Position.Y, 0.05f, 0.9f);
        Assert.Equal(new Vector3(0.6f, 0.9f, 0), head.Position);
        Assert.True(ball.Position.X < 18, $"{ball.Position}");
    }

    [Fact]
    public void ABulletDoesNotJumpThroughAThinWall()
    {
        var scene = NewScene();
        With(scene, "wall", new(2000, 0, 0), Box(4, 400));
        var bullet = With(scene, "bullet", default, new BallCollider { Radius = 4 }, new Body { Weight = 0, Velocity = new(9000, 0, 0) });
        Run(Play(scene), 1);
        Assert.True(bullet.Position.X < 2000, $"{bullet.Position}");
    }

    [Fact]
    public void AMovingPlatformCarriesACrateAndAScriptCanPutABodyElsewhere()
    {
        var scene = NewScene();
        var platform = With(scene, "platform", default, Box(200, 20));
        var crate = With(scene, "crate", new(0, 42, 0), Box(64, 64), new Body());
        var play = Play(scene);
        Run(play, 0.5f);
        for (var i = 0; i < 120; i++) { platform.Position += new Vector3(1, 0.5f, 0); Run(play, 1 / 60f); }
        Assert.InRange(crate.Position.X, 100, 125);
        Assert.InRange(crate.Position.Y, 100, 103);
        crate.Position = new(5, 500, 0);
        Run(play, 0.05f);
        Assert.InRange(crate.Position.Y, 480, 500);
        crate.Remove(crate.Get<Body>()!);
        var there = crate.Position;
        Run(play, 0.5f);
        Assert.Equal(there, crate.Position);
    }

    [Fact]
    public void SwitchedOffOrTakenAwayColliders()
    {
        var scene = NewScene();
        var floor = With(scene, "floor", new(0, -10, 0), Box(1000, 20));
        var crate = With(scene, "crate", new(0, 32, 0), Box(64, 64), new Body());
        var play = Play(scene);
        Run(play, 3);
        Assert.Equal(32, crate.Position.Y, 0);
        floor.Active = false;
        Run(play, 0.5f);
        Assert.True(crate.Position.Y < 0);
        crate.Remove(crate.Get<BoxCollider>()!);
        Run(play, 0.5f); // a body without a shape is left where it is
    }

    [Fact]
    public void WhatChangesBetweenTwoMovesCounts()
    {
        var scene = NewScene();
        var me = With(scene, "me", new(0, 0, 0), Box(10, 10));
        bool Stopped()
        {
            me.Position = default;
            return me.Move(new Vector3(100, 0, 0)) != Blocked.None;
        }
        Assert.False(Stopped());
        var wall = With(scene, "wall", new(50, 0, 0), Box(10, 10));
        Assert.True(Stopped());
        wall.Position = new(50, 40, 0);
        Assert.False(Stopped());
        wall.Get<BoxCollider>()!.Size = new(10, 100, 1);
        Assert.True(Stopped());
        wall.Get<BoxCollider>()!.Offset = new(0, 200, 0);
        Assert.False(Stopped());
        wall.Add(new BallCollider { Radius = 45 });
        Assert.True(Stopped());
        wall.Scale = new(0.5f);
        Assert.False(Stopped());
        wall.Scale = new(1);
        Assert.True(Stopped());
        wall.Remove(wall.Get<BallCollider>()!);
        Assert.False(Stopped());
        var post = scene.Add("post");
        post.Position = new(50, 0, 0);
        Assert.False(Stopped());
        post.Add(Box(10, 10));
        Assert.True(Stopped());
        post.Active = false;
        Assert.False(Stopped());
        post.Active = true;
        var parent = scene.Add("parent");
        post.ParentId = parent.Id;
        Assert.True(Stopped());
        parent.Position = new(0, 300, 0);
        Assert.False(Stopped());
        parent.Position = default;
        Assert.True(Stopped());
        parent.Destroy();
        Play(scene).Update(0.01f);
        Assert.False(Stopped());
    }
}
