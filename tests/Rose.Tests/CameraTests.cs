using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Which camera fills the window, and what others show.</summary>
public sealed class CameraTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-cameras-").FullName;
    private readonly SceneHost _host;

    public CameraTests() => _host = new SceneHost(DataStore.FromDirectory(_folder), new Input());

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static GameCamera Camera(Scene scene, string name, Vector4? part = null, CameraShowsOn on = CameraShowsOn.Window)
    {
        var camera = scene.Add(name).Add<GameCamera>();
        (camera.Part, camera.ShowsOn) = (part ?? camera.Part, on);
        return camera;
    }

    [Fact]
    public void TheFirstThatFillsTheWindowIsUsed()
    {
        var scene = new Scene(_host) { Is3D = true };
        Assert.Null(scene.MainCamera);
        Camera(scene, "television", on: CameraShowsOn.Pictures);
        Assert.Null(scene.MainCamera);
        var map = Camera(scene, "map", new(0.7f, 0.7f, 0.3f, 0.3f));
        Assert.Same(map, scene.MainCamera);
        var (first, second) = (Camera(scene, "first"), Camera(scene, "second"));
        Assert.Same(first, scene.MainCamera);
        first.Object.Active = false;
        Assert.Same(second, scene.MainCamera);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1279, 719)]
    [InlineData(3, 1)]
    public void PartsLieSideBySideWithoutAGap(int width, int height)
    {
        var left = CameraViews.Place(new(0, 0, 1 / 3f, 1), width, height);
        var middle = CameraViews.Place(new(1 / 3f, 0, 1 / 3f, 1), width, height);
        var right = CameraViews.Place(new(2 / 3f, 0, 1, 1), width, height);
        Assert.Equal((0, 0, height, height, height), (left.X, left.Y, left.Height, middle.Height, right.Height));
        Assert.Equal((middle.X, right.X, width), (left.X + left.Width, middle.X + middle.Width, right.X + right.Width));
    }

    [Fact]
    public void APictureHasTheProportionsOfItsCamera()
    {
        var scene = new Scene(_host) { Is3D = true };
        var camera = Camera(scene, "door", on: CameraShowsOn.Pictures);
        camera.PictureSize = new(300, 100);
        var picture = scene.Add("screen").Add<CameraPicture>();
        Assert.Null(picture.Source);
        picture.Camera = "door";
        Assert.Same(camera, picture.Source);
        Assert.Equal((new Vector3(-1.5f, -0.5f, 0), new Vector3(1.5f, 0.5f, 0)), picture.Bounds);
        scene.Is3D = false;
        Assert.Equal((new Vector3(-150, -50, 0), new Vector3(150, 50, 0)), picture.Bounds);
        camera.Object.Active = false;
        Assert.Null(picture.Source);
        camera.PictureSize = new(float.NaN, 1e9f);
        Assert.InRange(camera.Pixels.Width, 16, 2048);
        Assert.InRange(camera.Pixels.Height, 16, 2048);
    }

    /// <summary>Scenes from before a camera could fill a part of the window.</summary>
    [Fact]
    public void OldCamerasFillTheWindow()
    {
        const string text = """{ "version": 1, "scene": { "3d": true }, "objects": [ { "id": 1, "name": "a", "components": [ { "$type": "Rose.Scenes.GameCamera", "FieldOfView": 40 } ] } ] }""";
        var scene = SceneFile.Read(text, _host, "test", w => Assert.Fail(w));
        Assert.True(scene.MainCamera is { FillsWindow: true, ShowsOn: CameraShowsOn.Window, FieldOfView: 40 });
    }

    /// <summary>Without effects the world is drawn right into the frame, which costs less.</summary>
    [Fact]
    public void EffectsThatChangeNothingAreNotDrawn()
    {
        Assert.True(new Render.PictureEffects().DoNothing);
        var camera = new Scene(_host) { Is3D = true }.Add("camera");
        var effects = camera.Add<CameraEffects>();
        Assert.False(effects.Now.DoNothing); // it glows a little, so that adding it shows
        effects.Glow = 0;
        Assert.True(effects.Now.DoNothing);
        foreach (var change in new Action[] { () => effects.Saturation = 0, () => effects.Tint = new(1, 0.9f, 1), () => effects.Corners = 0.1f, () => effects.Contrast = 1.5f, () => effects.Brightness = 0.5f })
        {
            change();
            Assert.False(effects.Now.DoNothing);
            (effects.Saturation, effects.Tint, effects.Corners, effects.Contrast, effects.Brightness) = (1, Vector3.One, 0, 1, 1);
            Assert.True(effects.Now.DoNothing);
        }
    }

    [Fact]
    public void DaylightChangesTheLightOfItsSceneOnly()
    {
        var light = new Render.SceneLighting();
        var usual = light.Copy();
        var scene = new Scene(_host) { Is3D = true };
        var evening = scene.Add("evening").Add(new Daylight { SunColor = new(1, 0.5f, 0.2f), SunStrength = 0.5f, SkyStrength = 0.1f, FogFrom = 30, FogTo = 50 });
        Daylight.Apply(scene, light);
        Assert.Equal((new Vector3(1, 0.5f, 0.2f), usual.SunIntensity * 0.5f, usual.AmbientIntensity * 0.1f), (light.SunColor, light.SunIntensity, light.AmbientIntensity));
        Assert.Equal((30, 50), (light.HazeStart, light.HazeEnd));
        // Fog that ends before it begins is a wall of fog there, not none at all.
        evening.FogTo = 10;
        Daylight.Apply(scene, light);
        Assert.True(light.HazeEnd == 10 && light.HazeStart < 10);
        evening.Object.Active = false;
        Daylight.Apply(scene, light);
        Assert.Equal((usual.SunColor, usual.SunIntensity, usual.SkyColor, usual.GroundColor, usual.AmbientIntensity), (light.SunColor, light.SunIntensity, light.SkyColor, light.GroundColor, light.AmbientIntensity));
        Assert.True(light.HazeEnd <= light.HazeStart);
    }
}
