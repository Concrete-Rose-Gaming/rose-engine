using System.Numerics;
using Rose.Render;

namespace Rose.Tests;

public class HandlePoolTests
{
    private sealed class Item(string name) { public string Name { get; } = name; }

    [Fact]
    public void DefaultHandleIsInvalid()
    {
        var pool = new HandlePool<Item>();
        Assert.False(default(Handle<Item>).IsValid);
        Assert.False(pool.TryGet(default, out _));
    }

    [Fact]
    public void RemovedHandleGoesStaleAndSlotIsReusedWithNewGeneration()
    {
        var pool = new HandlePool<Item>();
        var a = pool.Add(new Item("a"));
        pool.Remove(a);
        var b = pool.Add(new Item("b"));
        Assert.Equal(a.Index, b.Index);
        Assert.NotEqual(a.Generation, b.Generation);
        Assert.False(pool.Contains(a));
        Assert.Equal("b", pool.Get(b).Name);
        Assert.Throws<InvalidOperationException>(() => pool.Get(a));
    }

    [Fact]
    public void ReplaceKeepsHandleValid()
    {
        var pool = new HandlePool<Item>();
        var h = pool.Add(new Item("old"));
        pool.Replace(h, new Item("new"));
        Assert.Equal("new", pool.Get(h).Name);
    }

    [Fact]
    public void GrowsPastInitialCapacity()
    {
        var pool = new HandlePool<Item>();
        var handles = Enumerable.Range(0, 100).Select(i => pool.Add(new Item(i.ToString()))).ToList();
        Assert.Equal(100, pool.Count);
        Assert.Equal("57", pool.Get(handles[57]).Name);
        Assert.Equal(100, pool.Entries().Count());
    }

    [Fact]
    public void HandleFromOutOfRangeIndexDoesNotResolve()
    {
        var pool = new HandlePool<Item>();
        Assert.False(pool.TryGet(new Handle<Item>(999, 1), out _));
    }
}

public class FixedClockTests
{
    [Fact]
    public void AccumulatesPartialFrames()
    {
        var clock = new FixedClock(fixedStep: 0.01);
        Assert.Equal(0, clock.Advance(0.005));
        Assert.Equal(1, clock.Advance(0.006));
        Assert.InRange(clock.Alpha, 0.09f, 0.11f);
    }

    [Fact]
    public void ClampsLongStallsAndDropsBacklog()
    {
        var clock = new FixedClock(fixedStep: 0.01, maxStepsPerFrame: 4);
        Assert.Equal(4, clock.Advance(1.0));
        Assert.InRange(clock.Alpha, 0f, 1f);
        Assert.True(clock.Advance(0.0) <= 1);
    }

    [Fact]
    public void NegativeOrNaNElapsedIsIgnored()
    {
        var clock = new FixedClock();
        Assert.Equal(0, clock.Advance(-5));
        Assert.Equal(0, clock.Advance(double.NaN));
        Assert.Equal(0, clock.Total);
    }

    [Fact]
    public void TimeScaleSlowsSimulation()
    {
        var clock = new FixedClock(fixedStep: 0.01) { TimeScale = 0.5f };
        Assert.Equal(1, clock.Advance(0.02));
        Assert.Equal(1, clock.Tick);
    }

    [Fact]
    public void SnapshotSeparatesFixedAndDelta()
    {
        var clock = new FixedClock(fixedStep: 1.0 / 60);
        clock.Advance(0.05);
        var t = clock.Snapshot();
        Assert.Equal(1f / 60, t.Fixed, 5);
        Assert.Equal(0.05f, t.Delta, 5);
        Assert.Equal(3, t.Tick);
    }
}

public class ProjectionTests
{
    private static Vector3 Clip(Matrix4x4 m, Vector3 p)
    {
        var v = Vector4.Transform(new Vector4(p, 1), m);
        return new Vector3(v.X, v.Y, v.Z) / v.W;
    }

    [Fact]
    public void OrthoMapsRectToSdlClipSpace()
    {
        var m = Projection.OrthoOffCenter(-640, 640, -360, 360, 0, 100);
        Assert.Equal(new Vector3(1, 1, 0), Clip(m, new Vector3(640, 360, 0)));
        Assert.Equal(new Vector3(-1, -1, 1), Clip(m, new Vector3(-640, -360, 100)));
    }

    [Fact]
    public void LeftHandedPerspectivePutsPositiveZInFront()
    {
        var m = Projection.PerspectiveFov(MathF.PI / 2, 1, 1, 100);
        var near = Clip(m, new Vector3(0, 0, 1));
        var far = Clip(m, new Vector3(0, 0, 100));
        Assert.Equal(0f, near.Z, 4);
        Assert.Equal(1f, far.Z, 4);
    }

    [Fact]
    public void CameraScreenWorldRoundTrip()
    {
        var cam = new Camera { Position = new Vector3(100, 50, 0), Zoom = 2 };
        var world = cam.ScreenToWorld(new Vector2(0, 0), 1280, 720);
        // Top-left of a 1280x720 view at zoom 2, centred on (100, 50).
        Assert.Equal(100 - 320, world.X, 3);
        Assert.Equal(50 + 180, world.Y, 3);
        var screen = cam.WorldToScreen(new Vector3(world, 0), 1280, 720);
        Assert.Equal(0, screen.X, 2);
        Assert.Equal(0, screen.Y, 2);
    }
}

public class SpriteBatchTests
{
    private static Handle<Rose.Gpu.Texture> Tex(uint i) => new(i, 1);

    [Fact]
    public void InstanceIs64BytesToMatchTheShader()
    {
        Assert.Equal(64, System.Runtime.CompilerServices.Unsafe.SizeOf<SpriteInstance>());
    }

    [Fact]
    public void SortsByLayerThenFarToNearThenTexture()
    {
        var b = new SpriteBatch();
        b.Draw(Tex(1), new Vector3(0, 0, 0), Vector2.One, layer: 1);
        b.Draw(Tex(2), new Vector3(1, 0, 5), Vector2.One);
        b.Draw(Tex(1), new Vector3(2, 0, -5), Vector2.One);
        b.Draw(Tex(1), new Vector3(3, 0, 5), Vector2.One);
        b.Build();
        var xs = b.Instances.ToArray().Select(i => i.Position.X).ToArray();
        Assert.Equal(new float[] { 3, 1, 2, 0 }, xs);
    }

    [Fact]
    public void BatchesBreakOnlyOnTextureChange()
    {
        var b = new SpriteBatch();
        for (var i = 0; i < 10; i++) b.Draw(Tex(1), Vector2.Zero, Vector2.One);
        for (var i = 0; i < 5; i++) b.Draw(Tex(2), Vector2.Zero, Vector2.One);
        b.Build();
        Assert.Equal(2, b.Batches.Count);
        Assert.Equal(new SpriteBatch.Batch(Tex(1), 0, 10), b.Batches[0]);
        Assert.Equal(new SpriteBatch.Batch(Tex(2), 10, 5), b.Batches[1]);
    }

    [Fact]
    public void EqualKeysKeepSubmissionOrder()
    {
        var b = new SpriteBatch();
        for (var i = 0; i < 300; i++) b.Draw(Tex(1), new Vector2(i, 0), Vector2.One);
        b.Build();
        var xs = b.Instances.ToArray().Select(i => (int)i.Position.X);
        Assert.Equal(Enumerable.Range(0, 300), xs);
    }

    [Fact]
    public void ClearResets()
    {
        var b = new SpriteBatch();
        b.Draw(Tex(1), Vector2.Zero, Vector2.One);
        b.Build();
        b.Clear();
        b.Build();
        Assert.Equal(0, b.Count);
        Assert.Empty(b.Batches);
    }

    [Fact]
    public void RejectsInvalidTexture()
    {
        Assert.Throws<ArgumentException>(() => new SpriteBatch().Draw(default, Vector2.Zero, Vector2.One));
    }
}

public class EngineOptionsTests
{
    [Fact]
    public void ParsesKnownFlagsAndIgnoresOthers()
    {
        var o = EngineOptions.Parse(["--game", "x.dll", "--frames", "12", "--capture", "a.png", "--size", "640x360", "--hidden", "--fixed-delta", "0.5"]);
        Assert.Equal(12, o.MaxFrames);
        Assert.Equal("a.png", o.CapturePath);
        Assert.Equal((640, 360), (o.Width, o.Height));
        Assert.True(o.HiddenWindow);
        Assert.Equal(0.5, o.FixedFrameDelta);
    }
}
