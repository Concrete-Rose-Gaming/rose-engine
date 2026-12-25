using System.Numerics;
using Rose.Render;

namespace Rose.Tests;

public class Camera3DTests
{
    [Fact]
    public void AnUnturnedCameraIsExactlyTheOldOne()
    {
        var c = new Camera { Position = new Vector3(3, 4, 5) };
        Assert.Equal(Matrix4x4.CreateTranslation(-3, -4, -5), c.View);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RayThroughAProjectedPointHitsThatPoint(bool orthographic)
    {
        var c = new Camera
        {
            Orthographic = orthographic, Position = new Vector3(10, 80, -60), Near = 0.5f, Far = 1000,
            Rotation = Quaternion.CreateFromYawPitchRoll(0.3f, 0.8f, 0),
        };
        var point = new Vector3(22, 3, 14);
        Assert.True(c.IsInFront(point));
        var ray = c.ScreenToRay(c.WorldToScreen(point, 800, 600), 800, 600);
        Assert.True(ray.TryHitHeight(point.Y, out var distance));
        Assert.True(Vector3.Distance(ray.At(distance), point) < 0.05f);
    }

    [Fact]
    public void StrategyCameraLooksDownAtItsFocusWithNorthUp()
    {
        var rig = new StrategyCamera { MinDistance = 10, MaxDistance = 500 };
        rig.Snap(new Vector2(50, -20), 200, 0);
        var c = new Camera();
        rig.Apply(c);
        Assert.True(Vector2.Distance(c.WorldToScreen(new Vector3(50, 0, -20), 800, 600), new Vector2(400, 300)) < 0.5f);
        Assert.True(c.WorldToScreen(new Vector3(50, 0, 0), 800, 600).Y < 300, "north is up the screen");
        Assert.True(c.WorldToScreen(new Vector3(60, 0, -20), 800, 600).X > 400, "east is right");
    }

    [Fact]
    public void DraggingKeepsTheGroundUnderThePointer()
    {
        var rig = new StrategyCamera { MinDistance = 10, MaxDistance = 500 };
        rig.Snap(Vector2.Zero, 200, 0.4f);
        var c = new Camera();
        rig.Apply(c);
        var from = new Vector2(300, 350);
        var to = new Vector2(420, 310);
        var held = StrategyCamera.Ground(c, from, 800, 600)!.Value;
        rig.Drag(from, to, 800, 600);
        rig.Apply(c);
        Assert.True(Vector2.Distance(StrategyCamera.Ground(c, to, 800, 600)!.Value, held) < 0.05f);
    }

    [Fact]
    public void ZoomAndBoundsHold()
    {
        var rig = new StrategyCamera { MinDistance = 10, MaxDistance = 500, Bounds = (new(-5, -5), new(5, 5)) };
        rig.Snap(new Vector2(100, 0), 100, 0);
        Assert.Equal(new Vector2(5, 0), rig.Focus);
        rig.Zoom(1000);
        rig.Pan(new Vector2(0, 1), 100);
        for (var i = 0; i < 200; i++) rig.Update(0.1f);
        Assert.InRange(rig.Distance, 9.99f, 10.01f);
        Assert.InRange(rig.Focus.Y, 4.99f, 5.001f);
    }

    [Fact]
    public void MouseButtonsWheelAndPointer()
    {
        var input = new Input();
        var select = input.Button("Select").Bind(MouseButton.Left).Bind(Key.Enter);
        Assert.False(input.HasPointer);
        input.SetPointer(new Vector2(10, 20));
        input.SetMouseButton(MouseButton.Left, true);
        input.SetPointer(new Vector2(90, 20));
        Assert.True(select.IsDown);
        Assert.Equal(new Vector2(10, 20), select.PressedAt);
        Assert.True(select.TakePress());
        Assert.False(select.TakePress());
        input.AddWheel(1);
        input.AddWheel(2);
        Assert.Equal(3f, input.TakeWheel());
        Assert.Equal(0f, input.TakeWheel());
        input.ReleaseAll();
        Assert.False(select.IsDown);
        Assert.False(input.IsDown(MouseButton.Left));
    }

    [Fact]
    public void TheSunsShadowMapHoldsStillAsTheCameraMoves()
    {
        Camera At(Vector3 position, float yaw, float near) => new()
        {
            Orthographic = false, Position = position, Rotation = Quaternion.CreateFromYawPitchRoll(yaw, 0.6f, 0), Near = near, Far = 4000,
        };
        var sun = new Vector3(-0.72f, 0.58f, 0.38f);
        var spot = new Vector4(3.3f, 0.7f, -5.1f, 1);
        Vector3 Where(Camera c, float distance)
        {
            var (m, texel) = MeshRenderer.SunView(c, 16 / 9f, sun, distance, 4096);
            var p = Vector4.Transform(spot, m);
            return new Vector3(p.X, p.Y, p.Z);
        }
        // A little zoom (the near plane and shadow distance follow the camera) keeps the texel size.
        var (_, t1) = MeshRenderer.SunView(At(new(0, 20, -30), 0.3f, 0.7f), 16 / 9f, sun, 77f, 4096);
        var (_, t2) = MeshRenderer.SunView(At(new(0, 20, -30), 0.3f, 0.72f), 16 / 9f, sun, 78.5f, 4096);
        Assert.Equal(t1, t2);
        // Panning and turning move the map by whole texels and keep depths from drifting by fractions of one.
        var a = Where(At(new(0, 20, -30), 0.3f, 0.7f), 77f);
        var b = Where(At(new(0.37f, 20, -29.1f), 0.33f, 0.7f), 77f);
        var texelsX = (b.X - a.X) * 4096 / 2;
        var texelsY = (b.Y - a.Y) * 4096 / 2;
        Assert.InRange(Math.Abs(texelsX - MathF.Round(texelsX)), 0, 0.02f);
        Assert.InRange(Math.Abs(texelsY - MathF.Round(texelsY)), 0, 0.02f);
    }
}
