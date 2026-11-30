using Rose.Formats;
using Rose.Forge;

namespace Rose.Tests;

public class AsepriteTests
{
    private static List<byte[]> Flatten(byte[] file) => Aseprite.Flatten(Aseprite.Parse(file));
    private static (byte R, byte G, byte B, byte A) Px(byte[] rgba, int w, int x, int y) =>
        (rgba[(y * w + x) * 4], rgba[(y * w + x) * 4 + 1], rgba[(y * w + x) * 4 + 2], rgba[(y * w + x) * 4 + 3]);

    [Fact]
    public void ReadsFramesCelPositionsAndDurations()
    {
        var file = new AsepriteWriter(8, 6)
            .Frame(120).Layer("body").Cel(0, 2, 3, 2, 2, AsepriteWriter.Solid(2, 2, 255, 0, 0))
            .Frame(80).Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 255, 0), compressed: false)
            .ToArray();
        var doc = Aseprite.Parse(file);
        Assert.Equal((8, 6, 2), (doc.Width, doc.Height, doc.Frames.Count));
        Assert.Equal([120, 80], doc.Frames.Select(f => f.DurationMs));
        var frames = Aseprite.Flatten(doc);
        Assert.Equal((255, 0, 0, 255), Px(frames[0], 8, 3, 4));
        Assert.Equal((0, 0, 0, 0), Px(frames[0], 8, 1, 3));
        Assert.Equal((0, 255, 0, 255), Px(frames[1], 8, 0, 0));
        Assert.Equal(1, frames[1].Chunk(4).Count(p => p[3] != 0));
    }

    [Fact]
    public void IsolatedGroupsApplyOpacityToTheWholeGroup()
    {
        // Two overlapping opaque children in a 50% group: composited as a group, the result is the top child at 50%,
        // not the bottom one showing through.
        byte[] Make(uint flags)
        {
            var w = new AsepriteWriter(1, 1) { HeaderFlags = flags };
            return w.Frame().Layer("g", type: 1, opacity: 128).Layer("red", level: 1).Layer("blue", level: 1)
                .Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 0, 0))
                .Cel(2, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 0, 255)).ToArray();
        }
        var isolated = Px(Flatten(Make(1 | 2))[0], 1, 0, 0);
        Assert.Equal((0, 0, 255, 128), isolated);
        // Without flag 2 group opacity is ignored and children draw straight onto the canvas.
        Assert.Equal((0, 0, 255, 255), Px(Flatten(Make(1))[0], 1, 0, 0));
    }

    [Fact]
    public void IsolatedGroupsUseTheirBlendModeAndRejectUnsupportedOnes()
    {
        byte[] Make(int blend) => new AsepriteWriter(1, 1) { HeaderFlags = 3 }
            .Frame().Layer("base").Layer("g", type: 1, blend: blend).Layer("c", level: 1)
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 200, 100, 50))
            .Cel(2, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 128, 128, 128)).ToArray();
        // Multiply (1): 200*128/255 etc.
        var (r, g, b, a) = Px(Flatten(Make(1))[0], 1, 0, 0);
        Assert.Equal((100, 50, 25, 255), (r, g, b, a));
        Assert.Contains("Hue", Assert.Throws<InvalidDataException>(() => Flatten(Make(12))).Message);
    }

    [Fact]
    public void LinkedCelsKeepTheirOwnZIndex()
    {
        // Frame 1 links both layers to frame 0 but pushes the bottom layer above the top one with z.
        var w = new AsepriteWriter(1, 1).Frame().Layer("bottom").Layer("top")
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 0, 0))
            .Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 255, 0));
        w.Frame().LinkedCel(1, 0).RawChunk(0x2005, LinkedWithZ(0, 0, 2));
        var frames = Flatten(w.ToArray());
        Assert.Equal((0, 255, 0, 255), Px(frames[0], 1, 0, 0));
        Assert.Equal((255, 0, 0, 255), Px(frames[1], 1, 0, 0));

        static byte[] LinkedWithZ(int layer, int frame, short z)
        {
            var b = new byte[2 + 2 + 2 + 1 + 2 + 2 + 5 + 2];
            BitConverter.TryWriteBytes(b.AsSpan(0), (ushort)layer);
            b[6] = 255;
            BitConverter.TryWriteBytes(b.AsSpan(7), (ushort)1);
            BitConverter.TryWriteBytes(b.AsSpan(9), z);
            BitConverter.TryWriteBytes(b.AsSpan(16), (ushort)frame);
            return b;
        }
    }

    [Fact]
    public void CompressedCelBombIsRefused()
    {
        // A 1x1 canvas with a few cels that each inflate to 4096x4096: tiny file, gigabytes if decoded.
        var big = new byte[4096 * 4096 * 4];
        var w = new AsepriteWriter(1, 1).Frame().Layer("a");
        for (var i = 0; i < 3; i++) w.Cel(0, 0, 0, 4096, 4096, big);
        var ex = Assert.Throws<InvalidDataException>(() => Aseprite.Parse(w.ToArray()));
        Assert.Contains("corrupt", ex.Message);
    }

    [Fact]
    public void HugeCanvasAndTooManyTagsAreRefused()
    {
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(new AsepriteWriter(8192, 8192).Frame().Layer("a").ToArray()));
        var tags = Enumerable.Range(0, SpriteFile.MaxTags + 1).Select(i => ($"t{i}", 0, 0, 0, 0)).ToArray();
        var ex = Assert.Throws<InvalidDataException>(() => Aseprite.Parse(new AsepriteWriter(1, 1).Frame().Layer("a").Tags(tags).ToArray()));
        Assert.Contains("tags", ex.Message);
    }

    [Fact]
    public void TruncatedZlibIsInvalidData()
    {
        var w = new AsepriteWriter(2, 2).Frame().Layer("a");
        // zlib header then garbage deflate data
        var body = new List<byte>();
        body.AddRange(BitConverter.GetBytes((ushort)0)); body.AddRange(BitConverter.GetBytes((short)0)); body.AddRange(BitConverter.GetBytes((short)0));
        body.Add(255); body.AddRange(BitConverter.GetBytes((ushort)2)); body.AddRange(BitConverter.GetBytes((short)0)); body.AddRange(new byte[5]);
        body.AddRange(BitConverter.GetBytes((ushort)2)); body.AddRange(BitConverter.GetBytes((ushort)2));
        body.AddRange(new byte[] { 0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0x12, 0x34 });
        w.RawChunk(0x2005, body.ToArray());
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(w.ToArray()));
    }

    [Fact]
    public void HiddenLayersGroupsAndReferenceLayersAreSkipped()
    {
        var file = new AsepriteWriter(4, 1)
            .Frame().Layer("shown").Layer("hidden", visible: false).Layer("group", visible: false, type: 1).Layer("child", level: 1)
            .Layer("ref", reference: true)
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 255, 255))
            .Cel(1, 1, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 0, 0))
            .Cel(3, 2, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 255, 0))
            .Cel(4, 3, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 0, 255))
            .ToArray();
        var f = Flatten(file)[0];
        Assert.Equal(255, f[3]);
        Assert.Equal([0, 0, 0], new[] { f[7], f[11], f[15] }.Select(b => (int)b));
    }

    [Fact]
    public void GroupOpacityCountsOnlyWhenTheFileSaysSo()
    {
        AsepriteWriter Make(uint flags)
        {
            var w = new AsepriteWriter(1, 1) { HeaderFlags = flags };
            return w.Frame().Layer("group", type: 1, opacity: 0).Layer("child", level: 1).Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 255, 255));
        }
        Assert.Equal(255, Flatten(Make(1).ToArray())[0][3]); // old files store 0 for groups: ignored
        Assert.Equal(0, Flatten(Make(3).ToArray())[0][3]);   // flag 2: group opacity is real
    }

    [Fact]
    public void OpacityAndBlendModesComposite()
    {
        var half = new AsepriteWriter(1, 1)
            .Frame().Layer("blue").Layer("red", opacity: 128)
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 0, 255))
            .Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 0, 0))
            .ToArray();
        var p = Flatten(half)[0];
        Assert.InRange(p[0], 126, 130);
        Assert.InRange(p[2], 125, 129);
        Assert.Equal(255, p[3]);

        var multiply = new AsepriteWriter(1, 1)
            .Frame().Layer("base").Layer("mul", blend: 1)
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 200, 100, 50))
            .Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 128, 255, 0))
            .ToArray();
        p = Flatten(multiply)[0];
        Assert.InRange(p[0], 99, 101);
        Assert.Equal(100, p[1]);
        Assert.Equal(0, p[2]);
    }

    [Fact]
    public void CelOpacityMultipliesLayerOpacity()
    {
        var file = new AsepriteWriter(1, 1)
            .Frame().Layer("a", opacity: 128).Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 255, 255), opacity: 128).ToArray();
        Assert.InRange(Flatten(file)[0][3], 63, 65);
    }

    [Fact]
    public void UnsupportedBlendModeFailsWithItsName()
    {
        var file = new AsepriteWriter(1, 1).Frame().Layer("hue", blend: 12).Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 1, 2, 3)).ToArray();
        var ex = Assert.Throws<InvalidDataException>(() => Flatten(file));
        Assert.Contains("Hue", ex.Message);
    }

    [Fact]
    public void LinkedCelsReuseTheSourceCel()
    {
        var file = new AsepriteWriter(3, 1)
            .Frame().Layer("a").Cel(0, 2, 0, 1, 1, AsepriteWriter.Solid(1, 1, 9, 8, 7))
            .Frame().LinkedCel(0, 0)
            .ToArray();
        var frames = Flatten(file);
        Assert.Equal(frames[0], frames[1]);
        Assert.Equal(255, frames[1][11]);
    }

    [Fact]
    public void LinkToALaterOrMissingFrameIsRejected()
    {
        var forward = new AsepriteWriter(1, 1).Frame().Layer("a").LinkedCel(0, 0).ToArray();
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(forward));
        var missing = new AsepriteWriter(1, 1).Frame().Layer("a").Layer("b").Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 1, 1, 1)).Frame().LinkedCel(0, 0).ToArray();
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(missing));
    }

    [Fact]
    public void IndexedUsesThePaletteAndTransparentIndex()
    {
        var w = new AsepriteWriter(3, 1, depth: 8) { TransparentIndex = 0 };
        var file = w.Frame().Palette(0xFF000000, 0xFF0000FF, 0x80FF0000).Layer("a").Cel(0, 0, 0, 3, 1, [0, 1, 2]).ToArray();
        var f = Flatten(file)[0];
        Assert.Equal((0, 0, 0, 0), Px(f, 3, 0, 0));
        Assert.Equal((255, 0, 0, 255), Px(f, 3, 1, 0));
        Assert.Equal((0, 0, 255, 128), Px(f, 3, 2, 0));

        var bg = new AsepriteWriter(1, 1, depth: 8) { TransparentIndex = 0 }
            .Frame().Palette(0xFF102030).Layer("bg", background: true).Cel(0, 0, 0, 1, 1, [0]).ToArray();
        Assert.Equal((0x30, 0x20, 0x10, 255), Px(Flatten(bg)[0], 1, 0, 0));
    }

    [Fact]
    public void GrayscaleExpandsToRgb()
    {
        var file = new AsepriteWriter(1, 1, depth: 16).Frame().Layer("a").Cel(0, 0, 0, 1, 1, [77, 255]).ToArray();
        Assert.Equal((77, 77, 77, 255), Px(Flatten(file)[0], 1, 0, 0));
    }

    [Fact]
    public void ZIndexReordersCels()
    {
        var file = new AsepriteWriter(1, 1)
            .Frame().Layer("bottom").Layer("top")
            .Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 255, 0, 0), z: 2) // lifted above "top"
            .Cel(1, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 0, 255, 0))
            .ToArray();
        Assert.Equal((255, 0, 0, 255), Px(Flatten(file)[0], 1, 0, 0));
    }

    [Fact]
    public void CelsHangingOffTheCanvasAreClipped()
    {
        var file = new AsepriteWriter(2, 2).Frame().Layer("a").Cel(0, -1, 1, 3, 3, AsepriteWriter.Solid(3, 3, 5, 6, 7)).ToArray();
        var f = Flatten(file)[0];
        Assert.Equal(0, Px(f, 2, 0, 0).A);
        Assert.Equal(255, Px(f, 2, 1, 1).A);
    }

    [Fact]
    public void TagsAndPivotSliceAreRead()
    {
        var file = new AsepriteWriter(10, 20)
            .Frame().Layer("a").Tags(("walk", 0, 1, 2, 3), ("idle", 1, 1, 1, 0)).PivotSlice("pivot", 2, 4, 6, 8, (1, 8))
            .Frame()
            .ToArray();
        var doc = Aseprite.Parse(file);
        Assert.Equal(new SpriteTag("walk", 0, 1, AnimationDirection.PingPong, 3), doc.Tags[0]);
        Assert.Equal(AnimationDirection.Reverse, doc.Tags[1].Direction);
        Assert.Equal((0.3f, 0.6f), doc.Pivot);

        var centre = new AsepriteWriter(10, 10).Frame().Layer("a").PivotSlice("other", 0, 0, 1, 1, null).PivotSlice("Pivot", 0, 0, 4, 10, null).ToArray();
        Assert.Equal((0.2f, 0.5f), Aseprite.Parse(centre).Pivot);
    }

    [Fact]
    public void TagOutsideTheFramesIsRejected()
    {
        var file = new AsepriteWriter(1, 1).Frame().Layer("a").Tags(("x", 0, 3, 0, 0)).ToArray();
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(file));
    }

    [Fact]
    public void TilemapLayersAreRejectedClearly()
    {
        var file = new AsepriteWriter(1, 1).Frame().Layer("tiles", type: 2).Cel(0, 0, 0, 1, 1, AsepriteWriter.Solid(1, 1, 1, 1, 1)).ToArray();
        Assert.Contains("tilemap", Assert.Throws<InvalidDataException>(() => Aseprite.Parse(file)).Message);
    }

    [Fact]
    public void CompressedCelMustInflateToExactlyItsSize()
    {
        var shortData = new AsepriteWriter(4, 4).Frame().Layer("a").Cel(0, 0, 0, 4, 4, new byte[10]).ToArray();
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(shortData));
        // More data than the cel needs is ignored rather than allocated.
        var longData = new AsepriteWriter(1, 1).Frame().Layer("a").Cel(0, 0, 0, 1, 1, new byte[1 << 20]).ToArray();
        Assert.Single(Aseprite.Parse(longData).Frames[0].Cels[0].Pixels.Chunk(4));
    }

    [Fact]
    public void HugeCanvasesAreRefusedBeforeDecoding()
    {
        var w = new AsepriteWriter(16384, 16384);
        for (var i = 0; i < 2; i++) w.Frame();
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(w.ToArray()));
        Assert.Throws<InvalidDataException>(() => Aseprite.Parse(new AsepriteWriter(16385, 1).Frame().ToArray()));
    }

    [Fact]
    public void GarbageNeverThrowsAnythingButInvalidData()
    {
        var good = new AsepriteWriter(4, 4)
            .Frame().Layer("a").Layer("g", type: 1).Layer("b", level: 1).Tags(("t", 0, 1, 0, 0)).Palette(1, 2, 3)
            .Cel(0, 0, 0, 2, 2, AsepriteWriter.Solid(2, 2, 1, 2, 3)).PivotSlice("pivot", 0, 0, 4, 4, (1, 1))
            .Frame().LinkedCel(0, 0).Cel(2, 1, 1, 1, 1, AsepriteWriter.Solid(1, 1, 4, 5, 6), compressed: false)
            .ToArray();
        Assert.Equal(2, Flatten(good).Count);
        var rng = new Random(7);
        for (var len = 0; len < good.Length; len++)
            Expect(good.AsSpan(0, len).ToArray());
        for (var i = 0; i < 2000; i++)
        {
            var bad = (byte[])good.Clone();
            for (var k = 0; k < 1 + rng.Next(4); k++) bad[rng.Next(bad.Length)] = (byte)rng.Next(256);
            Expect(bad);
        }

        static void Expect(byte[] data)
        {
            try { Aseprite.Flatten(Aseprite.Parse(data)); }
            catch (InvalidDataException) { }
        }
    }
}

public class AtlasTests
{
    private static SpriteSource Source(int w, int h, params byte[][] frames) =>
        new(w, h, frames, frames.Select(_ => 100).ToList(), [], null);

    private static byte[] Canvas(int w, int h, params (int X, int Y, byte V)[] pixels)
    {
        var px = new byte[w * h * 4];
        foreach (var (x, y, v) in pixels) { var i = (y * w + x) * 4; px[i] = v; px[i + 1] = v; px[i + 2] = v; px[i + 3] = 255; }
        return px;
    }

    private static AtlasMember Member(string name, SpriteSource s) => new(new AssetId(Guid.NewGuid()), name, s, (0.5f, 0.5f));

    [Fact]
    public void FramesAreTrimmedAndKeepTheirCanvasOffset()
    {
        var src = Source(10, 10, Canvas(10, 10, (5, 6, 200), (7, 7, 100)));
        var result = AtlasBuilder.Build("g", [Member("a", src)]);
        var f = result.Sprites[0].Sprite.Frames[0];
        Assert.Equal((3, 2, 5, 6), (f.Width, f.Height, f.OffsetX, f.OffsetY));
        var page = result.Pages[0].Texture;
        Assert.Equal(200, page.Mips[0][(f.Y * page.Width + f.X) * 4]);
        Assert.Equal(100, page.Mips[0][((f.Y + 1) * page.Width + f.X + 2) * 4]);
    }

    [Fact]
    public void IdenticalFramesShareOneRectangleAcrossSprites()
    {
        var img = Canvas(4, 4, (1, 1, 50), (2, 2, 60));
        var shifted = Canvas(4, 4, (0, 0, 50), (1, 1, 60)); // same pixels after trimming
        var result = AtlasBuilder.Build("g", [Member("a", Source(4, 4, img, img)), Member("b", Source(4, 4, shifted))]);
        var a = result.Sprites[0].Sprite.Frames;
        var b = result.Sprites[1].Sprite.Frames[0];
        Assert.Equal((a[0].X, a[0].Y), (a[1].X, a[1].Y));
        Assert.Equal((a[0].X, a[0].Y), (b.X, b.Y));
        Assert.Equal((1, 1), (a[0].OffsetX, a[0].OffsetY));
        Assert.Equal((0, 0), (b.OffsetX, b.OffsetY));
    }

    [Fact]
    public void EmptyFramesHaveNoRectangle()
    {
        var result = AtlasBuilder.Build("g", [Member("a", Source(4, 4, new byte[64], Canvas(4, 4, (0, 0, 1))))]);
        Assert.True(result.Sprites[0].Sprite.Frames[0].IsEmpty);
        Assert.False(result.Sprites[0].Sprite.Frames[1].IsEmpty);
    }

    [Fact]
    public void EdgesAreExtrudedByOnePixel()
    {
        var result = AtlasBuilder.Build("g", [Member("a", Source(2, 1, Canvas(2, 1, (0, 0, 10), (1, 0, 20))))]);
        var f = result.Sprites[0].Sprite.Frames[0];
        var page = result.Pages[0].Texture;
        byte At(int x, int y) => page.Mips[0][(y * page.Width + x) * 4];
        Assert.Equal(10, At(f.X - 1, f.Y));
        Assert.Equal(20, At(f.X + 2, f.Y));
        Assert.Equal(10, At(f.X, f.Y - 1));
        Assert.Equal(20, At(f.X + 1, f.Y + 1));
    }

    [Fact]
    public void OverflowStartsNewPagesWithoutOverlap()
    {
        var members = Enumerable.Range(0, 12).Select(i =>
        {
            var px = Canvas(30, 30);
            for (var y = 0; y < 30; y++) for (var x = 0; x < 30; x++) { var k = (y * 30 + x) * 4; px[k] = (byte)i; px[k + 1] = (byte)x; px[k + 2] = (byte)y; px[k + 3] = 255; }
            return Member("s" + i, Source(30, 30, px));
        }).ToList();
        var result = AtlasBuilder.Build("g", members, maxSize: 64);
        Assert.True(result.Pages.Count >= 3);
        Assert.All(result.Pages, p => Assert.True(p.Texture.Width <= 64 && p.Texture.Height <= 64));
        var rects = result.Sprites.Select(s => (Page: s.Sprite.Pages[s.Sprite.Frames[0].Page], F: s.Sprite.Frames[0])).ToList();
        foreach (var (page, f) in rects)
        {
            var tex = result.Pages.Single(p => p.Id == page).Texture;
            Assert.True(f.X >= 1 && f.Y >= 1 && f.X + f.Width + 1 <= tex.Width && f.Y + f.Height + 1 <= tex.Height);
        }
        for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
                if (rects[i].Page == rects[j].Page)
                {
                    var (a, b) = (rects[i].F, rects[j].F);
                    Assert.False(a.X - 1 < b.X + b.Width + 1 && b.X - 1 < a.X + a.Width + 1 && a.Y - 1 < b.Y + b.Height + 1 && b.Y - 1 < a.Y + a.Height + 1,
                        $"frames {i} and {j} overlap");
                }
    }

    [Fact]
    public void FrameTooBigForThePageFails()
    {
        var px = new byte[20 * 20 * 4];
        Array.Fill(px, (byte)255);
        Assert.Throws<InvalidDataException>(() => AtlasBuilder.Build("g", [Member("a", Source(20, 20, px))], maxSize: 16));
    }

    [Fact]
    public void PackingIsDeterministic()
    {
        var rng = new Random(3);
        AtlasMember[] Members() => Enumerable.Range(0, 20).Select(i =>
        {
            var r = new Random(i);
            var w = 3 + r.Next(40); var h = 3 + r.Next(40);
            var px = new byte[w * h * 4];
            r.NextBytes(px);
            for (var k = 3; k < px.Length; k += 4) px[k] = 255;
            return new AtlasMember(new AssetId(new Guid(i, 0, 0, new byte[8])), "s" + i, Source(w, h, px), (0.5f, 1f));
        }).ToArray();
        byte[] Bytes(AtlasResult r)
        {
            using var ms = new MemoryStream();
            foreach (var p in r.Pages) p.Texture.Write(ms);
            foreach (var s in r.Sprites) s.Sprite.Write(ms);
            return ms.ToArray();
        }
        Assert.Equal(Bytes(AtlasBuilder.Build("g", Members())), Bytes(AtlasBuilder.Build("g", Members())));
        _ = rng;
    }

    [Fact]
    public void PageIdsDependOnlyOnGroupAndIndex()
    {
        Assert.Equal(AtlasBuilder.PageId("creatures", 0), AtlasBuilder.PageId("creatures", 0));
        Assert.NotEqual(AtlasBuilder.PageId("creatures", 0), AtlasBuilder.PageId("creatures", 1));
        Assert.NotEqual(AtlasBuilder.PageId("creatures", 0), AtlasBuilder.PageId("items", 0));
    }

    [Fact]
    public void MaxRectsNeverOverlapsOrLeavesTheBin()
    {
        var rng = new Random(11);
        var packer = new MaxRectsPacker(256, 256);
        var placed = new List<MaxRectsPacker.Rect>();
        for (var i = 0; i < 400; i++)
            if (packer.Insert(1 + rng.Next(40), 1 + rng.Next(40)) is { } r) placed.Add(r);
        Assert.True(placed.Count > 50);
        foreach (var r in placed) Assert.True(r.X >= 0 && r.Y >= 0 && r.Right <= 256 && r.Bottom <= 256);
        for (var i = 0; i < placed.Count; i++)
            for (var j = i + 1; j < placed.Count; j++)
                Assert.False(placed[i].Overlaps(placed[j]));
    }
}

public class SpriteFileTests
{
    private static SpriteFile Sample() => new()
    {
        CanvasWidth = 32, CanvasHeight = 16, PivotX = 0.5f, PivotY = 1f,
        Pages = [new AssetId(Guid.NewGuid())],
        Frames = [new SpriteFrame(0, 1, 1, 4, 4, 2, 3, 100), new SpriteFrame(0, 0, 0, 0, 0, 0, 0, 50)],
        Tags = [new SpriteTag("idle", 0, 1, AnimationDirection.PingPong, 2)],
    };

    private static byte[] Bytes(SpriteFile f)
    {
        using var ms = new MemoryStream();
        f.Write(ms);
        return ms.ToArray();
    }

    [Fact]
    public void RoundTrips()
    {
        var a = Sample();
        var b = SpriteFile.Read(Bytes(a));
        Assert.Equal((a.CanvasWidth, a.CanvasHeight, a.PivotX, a.PivotY), (b.CanvasWidth, b.CanvasHeight, b.PivotX, b.PivotY));
        Assert.Equal(a.Pages, b.Pages);
        Assert.Equal(a.Frames, b.Frames);
        Assert.Equal(a.Tags, b.Tags);
    }

    [Fact]
    public void RejectsInconsistentData()
    {
        var s = Sample();
        Assert.Throws<InvalidDataException>(() => SpriteFile.Read(Bytes(new SpriteFile { CanvasWidth = 4, CanvasHeight = 4, PivotX = 0, PivotY = 0, Pages = s.Pages, Frames = s.Frames, Tags = [] })));
        Assert.Throws<InvalidDataException>(() => SpriteFile.Read(Bytes(new SpriteFile { CanvasWidth = 32, CanvasHeight = 16, PivotX = 0, PivotY = 0, Pages = [], Frames = s.Frames, Tags = [] })));
        Assert.Throws<InvalidDataException>(() => SpriteFile.Read(Bytes(new SpriteFile { CanvasWidth = 32, CanvasHeight = 16, PivotX = 0, PivotY = 0, Pages = s.Pages, Frames = s.Frames, Tags = [new SpriteTag("x", 1, 2, 0, 0)] })));
        Assert.Throws<InvalidDataException>(() => SpriteFile.Read(Bytes(new SpriteFile { CanvasWidth = 32, CanvasHeight = 16, PivotX = float.NaN, PivotY = 0, Pages = s.Pages, Frames = s.Frames, Tags = [] })));
        Assert.Throws<InvalidDataException>(() => SpriteFile.Read(Bytes(new SpriteFile { CanvasWidth = 32, CanvasHeight = 16, PivotX = 0, PivotY = 0, Pages = s.Pages, Frames = [], Tags = [] })));
    }

    [Fact]
    public void TruncatedOrCorruptDataOnlyThrowsInvalidData()
    {
        var good = Bytes(Sample());
        for (var len = 0; len < good.Length; len++)
            Assert.Throws<InvalidDataException>(() => SpriteFile.Read(good.AsSpan(0, len)));
        var rng = new Random(5);
        for (var i = 0; i < 2000; i++)
        {
            var bad = (byte[])good.Clone();
            bad[rng.Next(bad.Length)] = (byte)rng.Next(256);
            try { SpriteFile.Read(bad); } catch (InvalidDataException) { }
        }
    }
}

public class SpriteAnimationTests
{
    private static readonly SpriteFrame[] Frames = Enumerable.Range(0, 6).Select(i => new SpriteFrame(0, 0, 0, 1, 1, 0, 0, 100)).ToArray();

    private static int[] Sequence(SpriteTag tag, int steps) =>
        Enumerable.Range(0, steps).Select(i => SpriteAnimation.FrameAt(Frames, tag, i * 0.1 + 0.05)).ToArray();

    [Fact]
    public void ForwardAndReverseLoop()
    {
        Assert.Equal([1, 2, 3, 1, 2, 3, 1], Sequence(new SpriteTag("f", 1, 3, AnimationDirection.Forward, 0), 7));
        Assert.Equal([3, 2, 1, 3, 2, 1], Sequence(new SpriteTag("r", 1, 3, AnimationDirection.Reverse, 0), 6));
    }

    [Fact]
    public void PingPongDoesNotRepeatTheEnds()
    {
        Assert.Equal([0, 1, 2, 1, 0, 1, 2, 1], Sequence(new SpriteTag("p", 0, 2, AnimationDirection.PingPong, 0), 8));
        Assert.Equal([2, 1, 0, 1, 2, 1], Sequence(new SpriteTag("p", 0, 2, AnimationDirection.PingPongReverse, 0), 6));
        Assert.Equal([4, 4, 4], Sequence(new SpriteTag("one", 4, 4, AnimationDirection.PingPong, 0), 3));
    }

    [Fact]
    public void RepeatCountStopsOnTheLastFrame()
    {
        var tag = new SpriteTag("twice", 0, 2, AnimationDirection.Forward, 2);
        Assert.Equal([0, 1, 2, 0, 1, 2, 2, 2], Sequence(tag, 8));
        SpriteAnimation.FrameAt(Frames, tag, 0.55, out var done);
        Assert.False(done);
        SpriteAnimation.FrameAt(Frames, tag, 0.65, out done);
        Assert.True(done);
        Assert.Equal(0.6, SpriteAnimation.Length(Frames, tag), 6);
        Assert.Equal(2, SpriteAnimation.FrameAt(Frames, tag, 1e9));

        // Ping-pong repeats count passes: 2 = there and back.
        var pp = new SpriteTag("pp", 0, 2, AnimationDirection.PingPong, 2);
        Assert.Equal([0, 1, 2, 1, 0, 0, 0], Sequence(pp, 7));
        Assert.Equal(0.5, SpriteAnimation.Length(Frames, pp), 6);
    }

    [Fact]
    public void BadTimesAndZeroDurationsAreSafe()
    {
        var zero = new[] { new SpriteFrame(0, 0, 0, 1, 1, 0, 0, 0), new SpriteFrame(0, 0, 0, 1, 1, 0, 0, 0) };
        var tag = new SpriteTag("z", 0, 1, AnimationDirection.Forward, 0);
        Assert.InRange(SpriteAnimation.FrameAt(zero, tag, 123.456), 0, 1);
        Assert.Equal(0, SpriteAnimation.FrameAt(Frames, tag, double.NaN));
        Assert.Equal(0, SpriteAnimation.FrameAt(Frames, tag, -5));
        Assert.InRange(SpriteAnimation.FrameAt(Frames, tag, double.PositiveInfinity), 0, 1);
        var once = new SpriteTag("once", 0, 2, AnimationDirection.Forward, 1);
        Assert.Equal(2, SpriteAnimation.FrameAt(Frames, once, double.PositiveInfinity, out var finished));
        Assert.True(finished);
        var negative = new SpriteTag("neg", 0, 2, AnimationDirection.Forward, -3); // treated as looping
        Assert.Equal(0, SpriteAnimation.FrameAt(Frames, negative, 0.35));
        Assert.Equal(0.3, SpriteAnimation.Length(Frames, negative), 6);
        var many = Enumerable.Range(0, 2000).Select(_ => new SpriteFrame(0, 0, 0, 1, 1, 0, 0, 10)).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(65535 * 20.0, SpriteAnimation.Length(many, new SpriteTag("long", 0, 1999, AnimationDirection.Forward, 65535)), 3);
        Assert.True(watch.ElapsedMilliseconds < 200);
        Assert.Throws<ArgumentOutOfRangeException>(() => SpriteAnimation.FrameAt(Frames, new SpriteTag("bad", 2, 9, 0, 0), 0));
    }

    [Fact]
    public void WholeSpriteLoopsEveryFrame() =>
        Assert.Equal([0, 1, 2, 3, 4, 5, 0], Sequence(SpriteAnimation.WholeSprite(6), 7));
}

public sealed class ForgeSpriteTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forge-sprite-").FullName;
    private string Content => Path.Combine(_dir, "Content");
    private string Out => Path.Combine(_dir, "Built");

    public ForgeSpriteTests() => Directory.CreateDirectory(Path.Combine(Content, "Creatures"));
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private BuildResult Build(string? codegen = null) =>
        new ContentBuilder([new FakeImporter()]).Build(new BuildOptions
        {
            Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out,
            CodegenMount = codegen is null ? null : "Game", CodegenPath = codegen, CodegenNamespace = "TestGame",
        });

    private Manifest ReadManifest() => Manifest.Read(File.ReadAllBytes(Path.Combine(Out, Manifest.FileName)));

    private void Sprite(string rel, byte shade, string? atlas = null, string? extraMeta = null, int frames = 1)
    {
        var w = new AsepriteWriter(8, 8);
        w.Frame().Layer("a").Tags(("idle", 0, frames - 1, 0, 0)).Cel(0, 1, 1, 3, 3, AsepriteWriter.Solid(3, 3, shade, shade, shade));
        for (var i = 1; i < frames; i++) w.Frame(50).Cel(0, i % 4, 2, 2, 2, AsepriteWriter.Solid(2, 2, shade, (byte)i, 0));
        var path = Path.Combine(Content, rel);
        File.WriteAllBytes(path, w.ToArray());
        var meta = Path.Combine(Content, rel + ".meta");
        if (!File.Exists(meta) && (atlas is not null || extraMeta is not null))
            File.WriteAllText(meta, $"guid = {Guid.NewGuid():N}\n" + (atlas is null ? "" : $"atlas = {atlas}\n") + (extraMeta ?? ""));
    }

    [Fact]
    public void FullyTransparentSpriteIsCached()
    {
        var w = new AsepriteWriter(4, 4).Frame().Layer("a");
        File.WriteAllBytes(Path.Combine(Content, "Creatures/ghost.aseprite"), w.ToArray());
        var first = Build();
        Assert.True(first.Succeeded, string.Join("\n", first.Errors));
        var again = Build();
        Assert.Equal((0, 1), (again.Imported, again.Cached));
    }

    [Fact]
    public void PngStripWithTooManyFramesFailsBeforeSlicing()
    {
        // 256x256 cut into 1x1 frames is 65536, one more than SpriteFile.MaxFrames.
        var png = Path.Combine(Content, "Creatures/strip.png");
        File.WriteAllBytes(png, ForgeRegressionTests.Png(256, 256));
        File.WriteAllText(png + ".meta", $"guid = {Guid.NewGuid():N}\nframe_width = 1\nframe_height = 1\n");
        var r = Build();
        Assert.Contains(r.Errors, e => e.Contains("more than 65535"));
    }

    [Fact]
    public void SpritesInOneAtlasShareAPageAndCache()
    {
        Sprite("Creatures/rose.aseprite", 200, "creatures", frames: 3);
        Sprite("Creatures/bud.aseprite", 100, "creatures");
        var r = Build();
        Assert.True(r.Succeeded, string.Join("\n", r.Errors));
        var m = ReadManifest();
        var sprites = m.Entries.Where(e => e.Kind == AssetKind.Sprite).ToList();
        var pages = m.Entries.Where(e => e.Kind == AssetKind.Texture).ToList();
        Assert.Equal(2, sprites.Count);
        Assert.Equal("Atlases/creatures/0", Assert.Single(pages).Name);
        foreach (var s in sprites)
        {
            var file = SpriteFile.Read(File.ReadAllBytes(Path.Combine(Out, s.File)));
            Assert.Equal(pages[0].Id, Assert.Single(file.Pages));
        }
        var rose = SpriteFile.Read(File.ReadAllBytes(Path.Combine(Out, sprites.Single(s => s.Name.EndsWith("rose")).File)));
        Assert.Equal(3, rose.Frames.Count);
        Assert.Equal("idle", Assert.Single(rose.Tags).Name);
        Assert.Equal([100, 50, 50], rose.Frames.Select(f => f.DurationMs));

        var again = Build();
        Assert.Equal((0, 2), (again.Imported, again.Cached));

        // Changing one member repacks the whole group (its rectangles may move).
        Sprite("Creatures/bud.aseprite", 101, "creatures");
        var third = Build();
        Assert.Equal((2, 0), (third.Imported, third.Cached));
    }

    [Fact]
    public void SpriteWithoutAtlasGetsItsOwnPage()
    {
        Sprite("Creatures/solo.aseprite", 50);
        Sprite("Creatures/other.aseprite", 60);
        Assert.True(Build().Succeeded);
        var pages = ReadManifest().Entries.Where(e => e.Kind == AssetKind.Texture).Select(e => e.Name).Order().ToList();
        Assert.Equal(["Atlases/@Game/Creatures/other/0", "Atlases/@Game/Creatures/solo/0"], pages);
    }

    [Fact]
    public void BrokenMemberFailsItsAtlasButNotOthers()
    {
        Sprite("Creatures/a.aseprite", 1, "x");
        Sprite("Creatures/b.aseprite", 2, "x");
        Sprite("Creatures/c.aseprite", 3, "y");
        File.WriteAllBytes(Path.Combine(Content, "Creatures/b.aseprite"), [1, 2, 3]);
        var r = Build();
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Contains("b.aseprite"));
        Assert.Contains(r.Errors, e => e.Contains("atlas 'x'"));
        Assert.False(File.Exists(Path.Combine(Out, Manifest.FileName)));

        // Fix it: y was built and cached the first time, x builds now.
        Sprite("Creatures/b.aseprite", 2, "x");
        var fixedBuild = Build();
        Assert.True(fixedBuild.Succeeded, string.Join("\n", fixedBuild.Errors));
        Assert.Equal((2, 1), (fixedBuild.Imported, fixedBuild.Cached));
    }

    [Fact]
    public void AtlasSizeMustAgree()
    {
        Sprite("Creatures/a.aseprite", 1, "x", "atlas_size = 512\n");
        Sprite("Creatures/b.aseprite", 2, "x", "atlas_size = 1024\n");
        var r = Build();
        Assert.Contains(r.Errors, e => e.Contains("atlas_size"));
    }

    [Theory]
    [InlineData("atlas = ../up\n")]
    [InlineData("atlas = a b\n")]
    [InlineData("pivot = 1\n")]
    [InlineData("pivot = x, 1\n")]
    [InlineData("atlas_size = 100\n")]
    public void BadSpriteSettingsAreReported(string meta)
    {
        Sprite("Creatures/a.aseprite", 1, extraMeta: meta);
        var r = Build();
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Contains("a.aseprite"));
    }

    [Fact]
    public void PivotSettingOverridesTheSlice()
    {
        Sprite("Creatures/a.aseprite", 1, extraMeta: "pivot = 0.25, 1\n");
        Assert.True(Build().Succeeded);
        var e = ReadManifest().Entries.Single(x => x.Kind == AssetKind.Sprite);
        var f = SpriteFile.Read(File.ReadAllBytes(Path.Combine(Out, e.File)));
        Assert.Equal((0.25f, 1f), (f.PivotX, f.PivotY));
    }

    [Fact]
    public void DeletingASpriteRemovesItsOutputs()
    {
        Sprite("Creatures/a.aseprite", 1);
        Assert.True(Build().Succeeded);
        Assert.Single(Directory.GetFiles(Out, "*.rsprite"));
        Assert.Single(Directory.GetFiles(Out, "*.rtex"));
        File.Delete(Path.Combine(Content, "Creatures/a.aseprite"));
        Assert.True(Build().Succeeded);
        Assert.Empty(Directory.GetFiles(Out, "*.rsprite"));
        Assert.Empty(Directory.GetFiles(Out, "*.rtex"));
    }

    [Fact]
    public void AccessorsListSpritesButNotAtlasPages()
    {
        Sprite("Creatures/rose.aseprite", 1, "creatures");
        var codegen = Path.Combine(_dir, "Assets.g.cs");
        Assert.True(Build(codegen).Succeeded);
        var text = File.ReadAllText(codegen);
        Assert.Contains("Sprite: Game/Creatures/rose", text);
        Assert.DoesNotContain("Atlases", text);
    }

    [Fact]
    public void PngWithAtlasOrFrameSizeBecomesASprite()
    {
        File.WriteAllBytes(Path.Combine(Content, "Creatures/strip.png"), ForgeRegressionTests.Png(8, 4));
        File.WriteAllText(Path.Combine(Content, "Creatures/strip.png.meta"), $"guid = {Guid.NewGuid():N}\nframe_width = 4\nframe_ms = 40\n");
        File.WriteAllBytes(Path.Combine(Content, "Creatures/plain.png"), ForgeRegressionTests.Png(4, 4));
        var r = new ContentBuilder().Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out });
        Assert.True(r.Succeeded, string.Join("\n", r.Errors));
        var m = ReadManifest();
        Assert.Equal(AssetKind.Texture, m.Entries.Single(e => e.Name == "Game/Creatures/plain").Kind);
        var strip = m.Entries.Single(e => e.Name == "Game/Creatures/strip");
        Assert.Equal(AssetKind.Sprite, strip.Kind);
        var f = SpriteFile.Read(File.ReadAllBytes(Path.Combine(Out, strip.File)));
        Assert.Equal(2, f.Frames.Count);
        Assert.All(f.Frames, x => Assert.Equal(40, x.DurationMs));
        Assert.All(f.Frames, x => Assert.True(x.IsEmpty)); // the test PNG is fully transparent
    }
}
