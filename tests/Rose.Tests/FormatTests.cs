using Rose.Formats;

namespace Rose.Tests;

public class FormatTests
{
    private static byte[] Bytes(Action<Stream> write)
    {
        using var ms = new MemoryStream();
        write(ms);
        return ms.ToArray();
    }

    [Fact]
    public void TextureRoundTrip()
    {
        var t = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 2, Height = 1, Mips = [[1, 2, 3, 4, 5, 6, 7, 8]] };
        var r = TextureFile.Read(Bytes(t.Write));
        Assert.Equal((2, 1), (r.Width, r.Height));
        Assert.Equal(t.Mips[0], r.Mips[0]);
    }

    [Fact]
    public void TextureRejectsSizeMismatch()
    {
        var t = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 4, Height = 4, Mips = [[1, 2, 3, 4]] };
        Assert.Throws<InvalidDataException>(() => TextureFile.Read(Bytes(t.Write)));
    }

    [Fact]
    public void ShaderRoundTrip()
    {
        var s = new ShaderFile
        {
            Stage = ShaderStageKind.Fragment, NumSamplers = 1, NumStorageTextures = 0, NumStorageBuffers = 2, NumUniformBuffers = 1,
            Blobs = [new(ShaderBlobFormat.Spirv, "main", [1, 2, 3]), new(ShaderBlobFormat.Msl, "main0", [4])],
        };
        var r = ShaderFile.Read(Bytes(s.Write));
        Assert.Equal(ShaderStageKind.Fragment, r.Stage);
        Assert.Equal(2u, r.NumStorageBuffers);
        Assert.Equal("main0", r.Find(ShaderBlobFormat.Msl)!.EntryPoint);
        Assert.Null(r.Find(ShaderBlobFormat.Dxil));
    }

    [Fact]
    public void ManifestRoundTrip()
    {
        var m = new Manifest();
        var id = new AssetId(Guid.NewGuid());
        m.Entries.Add(new ManifestEntry(id, AssetKind.Texture, "Game/Sprites/a", "x.rtex", "abc", 5_000_000_000));
        var r = Manifest.Read(Bytes(m.Write));
        Assert.Equal(m.Entries[0], r.Find(id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(10)]
    public void TruncatedFilesThrowInvalidData(int length)
    {
        var t = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = 1, Height = 1, Mips = [[1, 2, 3, 4]] };
        var bytes = Bytes(t.Write)[..length];
        Assert.Throws<InvalidDataException>(() => TextureFile.Read(bytes));
        Assert.Throws<InvalidDataException>(() => ShaderFile.Read(bytes));
        Assert.Throws<InvalidDataException>(() => Manifest.Read(bytes));
    }
}
