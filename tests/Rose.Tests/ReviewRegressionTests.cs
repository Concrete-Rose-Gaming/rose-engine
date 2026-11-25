using Rose.Assets;
using Rose.Formats;

namespace Rose.Tests;

public class ReviewRegressionTests
{
    [Fact]
    public void EachFixedStepSeesItsOwnTick()
    {
        var clock = new FixedClock(fixedStep: 0.01);
        var steps = clock.Advance(0.035);
        Assert.Equal(3, steps);
        var ticks = Enumerable.Range(0, steps).Select(i => clock.StepSnapshot(i, steps).Tick).ToArray();
        Assert.Equal(new long[] { 1, 2, 3 }, ticks);
        Assert.All(Enumerable.Range(0, steps), i => Assert.Equal(0f, clock.StepSnapshot(i, steps).Alpha));
    }

    [Theory]
    [InlineData("/content/Built/")]
    [InlineData("/content/Built")]
    public void ContentRootWithOrWithoutTrailingSlashResolves(string root)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(root);
        Assert.Equal("/content/Built/a.rtex", AssetStore.ResolveInside(trimmed, "a.rtex"));
        Assert.Null(AssetStore.ResolveInside(trimmed, "../secret"));
        Assert.Null(AssetStore.ResolveInside(trimmed, "/etc/passwd"));
        Assert.Null(AssetStore.ResolveInside(trimmed, "."));
    }

    private static byte[] Write(TextureFile t) { using var ms = new MemoryStream(); t.Write(ms); return ms.ToArray(); }

    [Fact]
    public void ShortLowerMipIsRejected()
    {
        var t = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 4, Height = 4, Mips = [new byte[64], new byte[8]] };
        Assert.Throws<InvalidDataException>(() => TextureFile.Read(Write(t)));
    }

    [Fact]
    public void MipChainLongerThanFullChainIsRejected()
    {
        var mips = new[] { new byte[16], new byte[4] }; // 2x2 then 1x1 is full; add a third
        var t = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 2, Height = 2, Mips = [.. mips, new byte[4]] };
        Assert.Throws<InvalidDataException>(() => TextureFile.Read(Write(t)));
        var ok = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 2, Height = 2, Mips = mips };
        Assert.Equal(2, TextureFile.Read(Write(ok)).Mips.Length);
    }
}
