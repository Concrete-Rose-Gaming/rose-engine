using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class ParentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-parents-").FullName;
    private readonly SceneHost _host;
    private readonly Scene _scene;
    private readonly Scene _scene3D;

    public ParentTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), new Input());
        (_scene, _scene3D) = (new Scene(_host) { Name = "test" }, new Scene(_host) { Name = "test", Is3D = true });
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SceneObject Put(Scene scene, string name, Vector3 at, SceneObject? on = null)
    {
        var o = scene.Add(name);
        o.SetParent(on, stay: false);
        o.Position = at;
        return o;
    }

    private static void Near(Vector3 expected, Vector3 actual, float within = 0.01f) =>
        Assert.True(Vector3.Distance(expected, actual) < within, $"{actual} is not {expected}");

    [Fact]
    public void MovesTurnsAndGrowsWithItsParent()
    {
        var car = Put(_scene, "car", new(100, 50, 1));
        var lamp = Put(_scene, "lamp", new(10, 0, -0.5f), car);
        Near(new(110, 50, 0.5f), lamp.WorldPosition);
        car.Rotation.Z = 90;
        Near(new(100, 60, 0.5f), lamp.WorldPosition);
        Assert.Equal(90, lamp.WorldTurn);
        car.Scale = new(2, 2, 1);
        Near(new(100, 70, 0.5f), lamp.WorldPosition);
        // Mirrored: it is on the other side, and turns the other way.
        (car.Rotation.Z, car.Scale, lamp.Rotation.Z) = (0, new(-1, 1, 1), 30);
        Near(new(90, 50, 0.5f), lamp.WorldPosition);
        Assert.Equal(-30, lamp.WorldTurn);
        Near(lamp.WorldPosition, lamp.World.Translation);
        lamp.WorldPosition = new(5, 6, 7);
        Near(new(5, 6, 7), lamp.WorldPosition);
    }

    [Fact]
    public void StaysWhereItIsWhenHungOnSomething()
    {
        foreach (var scene in new[] { _scene, _scene3D })
        {
            var a = Put(scene, "a", new(3, 4, 5));
            (a.Rotation, a.Scale) = (scene.Is3D ? new(20, 130, -40) : new(0, 0, 130), new(2, 2, 2));
            var b = Put(scene, "b", new(-7, 1, 2));
            (b.Rotation, b.Scale) = (scene.Is3D ? new(-35, 10, 60) : new(0, 0, -20), new(1, 3, 1));
            var before = b.World;
            b.SetParent(a);
            Compare(before, b.World);
            Assert.NotEqual(new(-7, 1, 2), b.Position);
            b.SetParent(null);
            Compare(before, b.World);
            Near(new(-7, 1, 2), b.Position);
        }

        static void Compare(Matrix4x4 x, Matrix4x4 y)
        {
            for (var i = 0; i < 4; i++)
                for (var k = 0; k < 4; k++) Assert.Equal(x[i, k], y[i, k], 0.01f);
        }
    }

    [Fact]
    public void AnglesSurviveTheTripThroughAQuaternion()
    {
        foreach (var angles in new Vector3[] { new(0, 0, 0), new(10, 170, -80), new(-89, 20, 30), new(90, 40, 0), new(-90, -120, 0) })
        {
            var back = SceneObject.FromDegrees(SceneObject.Degrees(SceneObject.FromDegrees(angles)));
            Assert.True(MathF.Abs(Quaternion.Dot(back, SceneObject.FromDegrees(angles))) > 0.9999f, angles.ToString());
        }
    }

    [Fact]
    public void CannotHangOnItself()
    {
        var a = Put(_scene, "a", default);
        var b = Put(_scene, "b", default, a);
        var c = Put(_scene, "c", default, b);
        Assert.Throws<InvalidOperationException>(() => a.SetParent(c));
        Assert.Throws<InvalidOperationException>(() => a.SetParent(a));
        Assert.Equal([b, c], a.Descendants);
        Assert.Equal([b], a.Children);
    }

    [Fact]
    public void SwitchesOffAndGoesAwayWithItsParent()
    {
        var a = Put(_scene, "a", default);
        var b = Put(_scene, "b", default, a);
        b.Add(new TouchLog());
        a.Active = false;
        Assert.True(b.Active);
        Assert.False(b.ActiveInScene);
        Assert.Empty(_scene.All<TouchLog>());
        Assert.Null(_scene.Find("b"));
        a.Active = true;
        a.Destroy();
        Assert.True(b.Destroyed);
        _scene.Sweep();
        Assert.Empty(_scene.Objects);
    }

    [Fact]
    public void ACopyBringsWhatHangsOnIt()
    {
        var on = Put(_scene, "level", new(1000, 0, 0));
        var ship = Put(_scene, "ship", new(1, 1, 0), on);
        ship.Active = false;
        var gun = Put(_scene, "gun", new(5, 0, 0), ship);
        gun.Add(new TouchLog { Touches = 3 });
        Put(_scene, "tip", new(2, 0, 0), gun).Active = false;
        var copy = _scene.Spawn(ship, new Vector2(50, 60));
        Assert.Null(copy.Parent);
        Assert.True(copy.Active);
        Assert.Equal(["gun", "tip"], copy.Descendants.Select(o => o.Name));
        var other = copy.Children.Single();
        Assert.Equal(3, other.Get<TouchLog>()!.Touches);
        Near(new(55, 60, 0), other.WorldPosition);
        Assert.False(other.Children.Single().Active);
        Assert.Equal(2, ship.Descendants.Count());
    }

    [Fact]
    public void WhatHangsOnAMoverNeitherBlocksNorTouchesIt()
    {
        var player = Put(_scene, "player", default);
        player.Add(new BoxCollider { Size = new(10, 10, 1) });
        var touched = player.Add(new TouchLog());
        var shield = Put(_scene, "shield", new(8, 0, 0), player);
        shield.Add(new BoxCollider { Size = new(4, 10, 1) });
        var shieldTouched = shield.Add(new TouchLog());
        var wall = Put(_scene, "wall", new(100, 0, 0));
        wall.Add(new BoxCollider { Size = new(10, 100, 1), Solid = false });
        Assert.Equal(Blocked.None, player.Move(new Vector2(82, 0)));
        Near(new(90, 0, 0), shield.WorldPosition);
        new ScenePlayer(_scene, _ => null!).FixedUpdate(0.02f);
        Assert.Equal((0, 0), (touched.Touches, shieldTouched.Touches));
        player.Move(new Vector2(4, 0));
        new ScenePlayer(_scene, _ => null!).FixedUpdate(0.02f);
        Assert.Equal("wall", shieldTouched.Last);
        // Moving a part of something bigger is moving in the scene, whatever way that is turned.
        player.Rotation.Z = 90;
        var from = shield.WorldPosition;
        shield.Move(new Vector2(-3, 0));
        Near(from + new Vector3(-3, 0, 0), shield.WorldPosition);
    }

    [Fact]
    public void FilesKeepParentsAndMendBrokenOnes()
    {
        var a = Put(_scene, "a", new(1, 2, 3));
        var b = Put(_scene, "b", new(4, 5, 6), a);
        var text = SceneFile.Write(_scene);
        var back = SceneFile.Read(text, _host, "test");
        Assert.Equal("a", back.Find("b")!.Parent!.Name);
        Assert.Equal(new(4, 5, 6), back.Find("b")!.Position);

        var warnings = new List<string>();
        back = SceneFile.Read(text.Replace($"\"parent\": {a.Id}", "\"parent\": 99"), _host, "test", warnings.Add);
        Assert.Null(back.Find("b")!.Parent);
        Assert.Single(warnings);
        // In a circle.
        back = SceneFile.Read(text.Replace("\"name\": \"a\",", $"\"name\": \"a\", \"parent\": {b.Id},"), _host, "test", warnings.Add);
        Assert.Equal(2, warnings.Count);
        Assert.Equal(2, back.Tree.Length);
        Assert.Single(back.Objects, o => o.Parent is not null);
    }

    [Fact]
    public void UndoPutsAWholeFamilyBack()
    {
        var a = Put(_scene, "a", new(1, 0, 0));
        var b = Put(_scene, "b", new(2, 0, 0), a);
        var history = new History(() => _scene, _ => { });
        history.Do("Delete", [a, b], () => { _scene.RemoveNow(a); _scene.RemoveNow(b); });
        Assert.Empty(_scene.Objects);
        history.Undo();
        Assert.Equal(_scene.Find("a"), _scene.Find("b")!.Parent);
        Near(new(3, 0, 0), _scene.Find("b")!.WorldPosition);
        history.Do("Take off", [_scene.Find("b")!], () => _scene.Find("b")!.SetParent(null));
        Assert.Null(_scene.Find("b")!.Parent);
        history.Undo();
        Assert.Equal("a", _scene.Find("b")!.Parent!.Name);
        // The parent alone goes back and forth: what hangs on it finds the new one.
        history.Do("Move", [_scene.Find("a")!], () => _scene.Find("a")!.Position.X = 100);
        history.Undo();
        Near(new(3, 0, 0), _scene.Find("b")!.WorldPosition);
        Assert.Equal(_scene.Find("a"), _scene.Find("b")!.Parent);
    }

    [Fact]
    public void WhatHangsOnSomethingIsDrawnAndUpdatedAfterIt()
    {
        var b = Put(_scene, "b", default);
        var a = Put(_scene, "a", default);
        var c = Put(_scene, "c", default);
        b.SetParent(a);
        Assert.Equal([(a, 0), (b, 1), (c, 0)], _scene.Tree);
    }
}
