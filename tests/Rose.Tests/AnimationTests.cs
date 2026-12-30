using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class AnimationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-animations-").FullName;
    private readonly SceneHost _host;

    public AnimationTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), new Input());
        _host.Prefabs.Folder = _folder;
        _host.Saves.Folder = _folder;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Scene NewScene(bool is3D = false) => new(_host) { Name = "test", Is3D = is3D };

    private ScenePlayer Play(Scene scene) => new(scene, name => new Scene(_host) { Name = name }, e => throw new Xunit.Sdk.XunitException(e));

    private static AnimationKey Key(float at, float x, float y = 0, float z = 0, float w = 0, Ease ease = Ease.Even) => new() { At = at, Value = new(x, y, z, w), Ease = ease };

    private static AnimationClip Clip(string name, bool loop, params AnimationTrack[] tracks) => new() { Name = name, Length = 1, Loop = loop, Tracks = [.. tracks] };

    private static AnimationTrack Track(string on, string what, params AnimationKey[] keys) => new() { Object = on, What = what, Keys = [.. keys] };

    private static void Near(Vector3 expected, Vector3 actual, float within = 0.01f) =>
        Assert.True(Vector3.Distance(expected, actual) < within, $"{actual} is not {expected}");

    [Theory]
    [InlineData(Ease.Even, 2.5f)]
    [InlineData(Ease.Smooth, 1.5625f)]
    [InlineData(Ease.SpeedUp, 0.625f)]
    [InlineData(Ease.SlowDown, 4.375f)]
    [InlineData(Ease.Jump, 0)]
    public void GoesFromKeyToKey(Ease ease, float quarter)
    {
        var track = Track("", "Position", Key(1, 0, ease: ease), Key(3, 10), Key(4, 20));
        Assert.Equal(0, track.At(0).Value.X);
        Assert.Equal(quarter, track.At(1.5f).Value.X, 4);
        Assert.Equal(10, track.At(3).Value.X);
        Assert.Equal(15, track.At(3.5f).Value.X, 4);
        Assert.Equal(20, track.At(9).Value.X);
        Assert.Equal(10, track.At(3.5f, steps: true).Value.X);
        // Two at the same moment, and none.
        Assert.Equal(7, Track("", "Position", Key(1, 3), Key(1, 7)).At(1).Value.X);
        Assert.Equal(default, new AnimationTrack().At(1));
    }

    [Fact]
    public void MovementComesOnTopOfTheObjectsOwnPlace()
    {
        foreach (var is3D in new[] { false, true })
        {
            var scene = NewScene(is3D);
            var platform = scene.Add("platform");
            (platform.Position, platform.Rotation, platform.Scale) = (new(100, 50, 0), new(0, 0, 30), new(2, 2, 2));
            var lamp = scene.Add("lamp");
            lamp.SetParent(platform, stay: false);
            lamp.Position = new(10, 0, 0);
            platform.Add(new Animations { StartWith = "go", Clips = [Clip("go", loop: false,
                Track("", "Position", Key(0, 0), Key(1, 20)), Track("", "Rotation", Key(0, 0), Key(1, 0, 0, 60)), Track("", "Scale", Key(0, 1, 1, 1), Key(1, 2, 2, 2)))] });
            var play = Play(scene);
            play.Update(0.5f);
            Near(new(110, 50, 0), platform.WorldPosition);
            Near(new(3, 3, 3), platform.WorldScale);
            // A script moves it meanwhile.
            platform.Position.Y += 5;
            play.Update(0.75f);
            Near(new(120, 55, 0), platform.WorldPosition);
            Near(new(100, 55, 0), platform.Position);
            Near(new(120, 95, 0), lamp.WorldPosition); // 10 long, 4 times as big, turned to 90
            Assert.Null(platform.Get<Animations>()!.Playing);
            // Over, and it stays there. Being put somewhere is about where it is seen.
            play.Update(1);
            platform.WorldPosition = new(1, 2, 3);
            Near(new(1, 2, 3), platform.WorldPosition);
            lamp.SetParent(null);
            Near(new(4, 4, 4), lamp.WorldScale);
            platform.SetParent(lamp);
            Near(new(1, 2, 3), platform.WorldPosition);
            Near(new(4, 4, 4), platform.WorldScale);
            Assert.Equal(90, is3D ? SceneObject.Degrees(platform.WorldOrientation).Z : platform.WorldTurn, 1f);
        }
    }

    [Fact]
    public void ChangesFieldsOfComponents()
    {
        var scene = NewScene();
        var picture = new AssetId(Guid.NewGuid());
        var root = scene.Add("root");
        var lamp = scene.Add("lamp");
        lamp.SetParent(root, stay: false);
        var sprite = lamp.Add(new Sprite());
        var gone = scene.Add("gone");
        gone.SetParent(root, stay: false);
        var elsewhere = scene.Add("elsewhere").Add(new Sprite());
        root.Add(new Animations { Clips = [Clip("on", loop: false,
            Track("lamp", "Sprite.Color", Key(0, 1, 1, 1, 0), Key(1, 1, 0, 0, 1)),
            Track("lamp", "Sprite.Layer", Key(0, 0), Key(1, 3)),
            Track("lamp", "Sprite.FlipX", Key(0, 0), Key(0.9f, 1)),
            Track("lamp", "Sprite.Picture", Key(0, 0), Key(0.4f, 0) with { Asset = picture }),
            Track("lamp", "Sprite.Size", Key(0, 0, 0), Key(1, 10, 20)),
            Track("gone", "Active", Key(0, 1), Key(0.3f, 0)),
            Track("", "Active", Key(0, 0)),
            // What is not there, is not there.
            Track("elsewhere", "Sprite.Layer", Key(0, 9)), Track("lamp", "Sprite.Nothing", Key(0, 9)), Track("lamp", "Nothing.Color", Key(0, 9)), Track("lamp", "Color", Key(0, 9)))] });
        var play = Play(scene);
        play.Update(0.1f);
        Assert.Equal(Vector4.One, sprite.Color);
        root.Get<Animations>()!.Play("on");
        Assert.Equal(new(1, 1, 1, 0), sprite.Color);
        play.Update(0.5f);
        Assert.Equal(new(1, 0.5f, 0.5f, 0.5f), sprite.Color);
        Assert.Equal((2, false, picture, new Vector2(5, 10)), (sprite.Layer, sprite.FlipX, sprite.Picture, sprite.Size));
        Assert.False(gone.Active);
        Assert.True(root.Active); // or nothing would ever play again
        Assert.Equal(0, elsewhere.Layer);
        play.Update(0.5f);
        Assert.Equal((3, true), (sprite.Layer, sprite.FlipX));
    }

    [Fact]
    public void ClipsLoopEndAndFollowEachOther()
    {
        var scene = NewScene();
        var door = scene.Add("door");
        var a = door.Add(new Animations { StartWith = "swing", Clips = [
            Clip("swing", loop: true, Track("", "Position", Key(0, 0), Key(1, 10))),
            Clip("open", loop: false, Track("", "Rotation", Key(0, 0), Key(1, 0, 0, 90)))] });
        var play = Play(scene);
        play.Update(0.75f);
        play.Update(0.5f);
        Assert.Equal(("swing", 0.25f), (a.Playing, a.Time));
        Assert.Equal(2.5f, door.WorldPosition.X, 3);
        a.Play("open");
        play.Update(2);
        Assert.Equal((null, 1f), (a.Playing, a.Time));
        // What the second does not move stays as the first left it.
        Assert.Equal((2.5f, 90f), (door.WorldPosition.X, door.WorldTurn));
        a.Play("open");
        play.Update(0.5f);
        a.Stop();
        play.Update(0.5f);
        Assert.Equal(45, door.WorldTurn, 3);
        a.Play("no such clip");
        Assert.Null(a.Playing);
        // Clips without a length or without tracks do nothing, and no harm.
        a.Clips.Add(new AnimationClip { Name = "empty", Loop = true });
        a.Play("empty");
        play.Update(0.5f);
        Assert.Null(a.Playing);
    }

    [Fact]
    public void StandsStillWithTheGameUnlessToldNotTo()
    {
        var scene = NewScene();
        Animations Bob(string name, bool always) => scene.Add(name).Add(new Animations { StartWith = "bob", WhilePaused = always, Clips = [Clip("bob", loop: true, Track("", "Position", Key(0, 0), Key(1, 10)))] });
        var (world, menu) = (Bob("world", false), Bob("menu", true));
        var play = Play(scene);
        play.Update(0.25f);
        scene.Paused = true;
        play.Update(0.25f);
        Assert.Equal((2.5f, 5f), (world.Object.WorldPosition.X, menu.Object.WorldPosition.X));
    }

    [Fact]
    public void CollidersGoAlong()
    {
        var scene = NewScene();
        var gate = scene.Add("gate");
        gate.Add(new BoxCollider { Size = new(10, 10, 1) });
        var a = gate.Add(new Animations { Clips = [Clip("up", loop: false, Track("", "Position", Key(0, 0), Key(1, 0, 100)))] });
        var play = Play(scene);
        play.Update(0.01f);
        Assert.NotNull(scene.Look(new Vector2(-50, 0), Vector2.UnitX, 100));
        a.Play("up");
        play.Update(1);
        Assert.Null(scene.Look(new Vector2(-50, 0), Vector2.UnitX, 100));
        Assert.NotNull(scene.Look(new Vector2(-50, 100), Vector2.UnitX, 100));
    }

    [Fact]
    public void ASavedGameGoesOnInTheMiddle()
    {
        var scene = NewScene();
        var door = scene.Add("door");
        door.Position = new(5, 0, 0);
        door.Add(new Animations { StartWith = "go", Clips = [Clip("go", loop: false, Track("", "Position", Key(0, 0), Key(1, 10)), Track("", "Scale", Key(0, 2, 2, 2)))] });
        var play = Play(scene);
        play.Update(0.5f);
        Assert.True(scene.SaveGame());
        play.Update(0.25f);
        scene.LoadGame();
        play.Update(0); // it is loaded after this one
        door = play.Scene.Find("door")!;
        Near(new(10, 0, 0), door.WorldPosition);
        Near(new(5, 0, 0), door.Position);
        Near(new(2, 2, 2), door.WorldScale);
        play.Update(0.25f);
        Near(new(12.5f, 0, 0), door.WorldPosition);
    }

    [Fact]
    public void IsKeptInScenesAndPrefabsWithoutTheMomentItIsAt()
    {
        var scene = NewScene();
        var coin = scene.Add("Coin");
        var a = coin.Add(new Animations { StartWith = "bob", Clips = [Clip("bob", loop: true, Track("", "Position", Key(0, 0), Key(1, 10, ease: Ease.Jump)))] });
        var text = SceneFile.Write(scene);
        a.Clips[0].Apply(coin, 1);
        Assert.Equal(10, coin.WorldPosition.X);
        Assert.Equal(text, SceneFile.Write(scene));
        Assert.Equal(text, SceneFile.Write(SceneFile.Read(text, _host, "test")));

        File.WriteAllText(Path.Combine(_folder, "Coin" + Prefabs.Extension), SceneFile.WritePrefab(coin));
        var game = NewScene();
        SceneObject one = game.Spawn("Coin", new Vector3(100, 0, 0)), two = game.Spawn("Coin", new Vector3(200, 0, 0));
        two.Get<Animations>()!.Clips[0].Tracks[0].Keys[1] = Key(1, 50); // each has its own
        Play(game).Update(0.99f);
        Near(new(109.9f, 0, 0), one.WorldPosition, 0.2f);
        Near(new(249.5f, 0, 0), two.WorldPosition, 0.2f);
    }

    [Fact]
    public void TheEditorShowsAMomentAndPutsTheColoursBack()
    {
        var scene = NewScene();
        var o = scene.Add("o");
        var sprite = o.Add(new Sprite { Color = new(0.1f, 0.2f, 0.3f, 0.4f), Layer = 7, FlipX = true });
        var before = SceneFile.Write(scene);
        var clip = Clip("c", loop: false, Track("", "Sprite.Color", Key(0, 1, 1, 1, 1)), Track("", "Sprite.Layer", Key(0, 2)), Track("", "Sprite.FlipX", Key(0, 0)), Track("", "Sprite.Layer", Key(0, 4)), Track("", "Position", Key(0, 3)));
        var replaced = new List<(Behaviour On, string Field, Vector4 Value, AssetId Asset)>();
        clip.Apply(o, 0, fields: false);
        Assert.Equal((3, 7), (o.WorldPosition.X, sprite.Layer));
        clip.Apply(o, 0, replaced);
        Assert.Equal((Vector4.One, 4, false), (sprite.Color, sprite.Layer, sprite.FlipX));
        replaced.Reverse();
        foreach (var (on, field, value, asset) in replaced) FieldReach.Set(on, field, value, asset);
        Assert.Equal(before, SceneFile.Write(scene));
        Assert.Equal([("Picture", FieldKind.Asset), ("Size", FieldKind.Two), ("Color", FieldKind.Four), ("Layer", FieldKind.Whole), ("FlipX", FieldKind.Switch), ("FastSpeed", FieldKind.Number)], FieldReach.All(sprite));
    }
}
