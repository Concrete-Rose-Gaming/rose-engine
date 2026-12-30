using System.IO.Compression;
using System.Buffers.Binary;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Formats;
using Rose.Forge;

namespace Rose.Tests;

public sealed class ForgeRegressionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forge-bug-").FullName;
    private string Content => Path.Combine(_dir, "Content");
    private string Out => Path.Combine(_dir, "Built");
    public ForgeRegressionTests() => Directory.CreateDirectory(Content);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private void Write(string rel, string text)
    {
        var p = Path.Combine(Content, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    private BuildResult Build(IImporter imp, string? codegen = null) => new ContentBuilder([imp]).Build(new BuildOptions
    {
        Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out,
        CodegenMount = codegen is null ? null : "Game", CodegenPath = codegen, CodegenNamespace = "TestGame",
    });

    private static string[] CompileErrors(string code)
    {
        var refs = AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location != "")
            .Select(a => MetadataReference.CreateFromFile(a.Location));
        var comp = CSharpCompilation.Create("G", [CSharpSyntaxTree.ParseText(code)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error)); // TreatWarningsAsErrors
        return comp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();
    }

    private string Codegen(params string[] files)
    {
        foreach (var f in files) Write(f, "x");
        var cg = Path.Combine(_dir, "Assets.g.cs");
        Assert.True(Build(new FakeImporter(), cg).Succeeded);
        _ = typeof(AssetId);
        return File.ReadAllText(cg);
    }

    [Theory]
    [InlineData("Sprites/Sprites/a.txt")]   // nested class named like its enclosing class (CS0542)
    [InlineData("assets/a.txt")]            // folder named like the root class Assets
    [InlineData("Equals.txt")]              // field hides object.Equals (CS0108, error under TreatWarningsAsErrors)
    [InlineData("a\nb.txt")]                // newline in a file name breaks the /// comment line
    public void GeneratedAccessorsCompile(string file) => Assert.Empty(CompileErrors(Codegen(file)));

    /// <summary>A log that notices two threads writing at once, which breaks a StringWriter (the editor's log is one).</summary>
    private sealed class OneAtATime : StringWriter
    {
        private int _inside;
        public bool Clashed;
        public override void WriteLine(string? value)
        {
            if (Interlocked.Increment(ref _inside) > 1) Clashed = true;
            Thread.Sleep(2);
            lock (this) base.WriteLine(value);
            Interlocked.Decrement(ref _inside);
        }
    }

    [Fact] // it failed a build now and then with "Destination is too short" on an asset that was fine
    public void AssetsBuiltAtTheSameTimeWriteToTheLogOneByOne()
    {
        for (var i = 0; i < 64; i++) Write($"{i}.txt", "x");
        var log = new OneAtATime();
        var result = new ContentBuilder([new FakeImporter()]).Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out }, log);
        Assert.True(result.Succeeded);
        Assert.False(log.Clashed);
        Assert.Equal(64, log.ToString().Split('\n').Count(l => l.Contains("imported  ")));
    }

    [Fact]
    public void ShaderIncludeResolves()
    {
        Write("Shaders/common.hlsli", "float4 Tint() { return float4(1,0,0,1); }");
        Write("Shaders/a.frag.hlsl", "#include \"common.hlsli\"\nfloat4 main() : SV_Target0 { return Tint(); }");
        var r = Build(new ShaderImporter());
        Assert.True(r.Succeeded, string.Join("\n", r.Errors));
    }

    [Fact]
    public void EditingAnIncludeReimportsTheShader()
    {
        Write("Shaders/common.hlsli", "float4 Tint() { return float4(1,0,0,1); }");
        Write("Shaders/a.frag.hlsl", "#include \"common.hlsli\"\nfloat4 main() : SV_Target0 { return Tint(); }");
        Assert.True(Build(new ShaderImporter()).Succeeded);
        Assert.Equal(1, Build(new ShaderImporter()).Cached);
        Write("Shaders/common.hlsli", "float4 Tint() { return float4(0,1,0,1); }");
        Assert.Equal(1, Build(new ShaderImporter()).Imported);
    }

    [Fact]
    public void ShaderErrorNamesTheRealFile()
    {
        Write("Shaders/b.frag.hlsl", "float4 main() : SV_Target0 { return nope; }");
        var r = Build(new ShaderImporter());
        Assert.DoesNotContain("hlsl.hlsl:", r.Errors.Single());
        Assert.Contains("b.frag.hlsl:1:", r.Errors.Single());
    }

    [Fact]
    public void OversizedPngFailsAtBuildNotAtRuntime()
    {
        var p = Path.Combine(Content, "wide.png");
        File.WriteAllBytes(p, Png(16385, 1));
        var r = Build(new TextureImporter());
        Assert.False(r.Succeeded);
        Assert.Contains("16385x1", r.Errors.Single());
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void ReadersOnlyThrowInvalidData(int which)
    {
        // Header fields at int.MaxValue+1: checked((int)u32) throws OverflowException, not InvalidDataException.
        var b = new byte[64];
        uint magic = which switch { 0 => TextureFile.Magic, 1 => ShaderFile.Magic, _ => Manifest.Magic };
        BinaryPrimitives.WriteUInt32LittleEndian(b, magic);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 1);
        if (which == 0) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), 0x80000000);            // width
        if (which == 1) { BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(28), 1); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(36), 0x80000000); } // blob entry len
        if (which == 2) { BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), 1); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(29), 0x80000000); } // name len
        Action read = which switch { 0 => () => TextureFile.Read(b), 1 => () => ShaderFile.Read(b), _ => () => Manifest.Read(b) };
        Assert.Throws<InvalidDataException>(read);
    }

    [Fact]
    public void ConcurrentBuildsDoNotCrashOrForkGuids()
    {
        for (var round = 0; round < 20; round++)
        {
            var c = Path.Combine(Content, $"r{round}");
            Directory.CreateDirectory(c);
            for (var i = 0; i < 20; i++) File.WriteAllText(Path.Combine(c, $"{i}.txt"), "abc" + i);
            var results = new BuildResult?[2];
            Parallel.For(0, 2, k => results[k] = Build(new FakeImporter()));
            Assert.All(results, r => Assert.True(r!.Succeeded, string.Join("\n", r.Errors)));
            var ids = Manifest.Read(File.ReadAllBytes(Path.Combine(Out, Manifest.FileName))).Entries.Select(e => e.Id).ToHashSet();
            foreach (var meta in Directory.GetFiles(c, "*.meta"))
                Assert.Contains(MetaFile.Parse(File.ReadAllText(meta), meta).Id, ids);
        }
    }

    static uint Crc(byte[] d) { uint c = 0xFFFFFFFF; foreach (var b in d) { c ^= b; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; } return ~c; }
    internal static byte[] Png(int w, int h) => Png(w, h, new byte[w * h * 4]);
    /// <summary>One row of white pixels, as see-through as given.</summary>
    internal static byte[] Png(byte[] alphas) => Png(alphas.Length, 1, alphas.SelectMany(a => new byte[] { 255, 255, 255, a }).ToArray());
    private static byte[] Png(int w, int h, byte[] rgba)
    {
        static void Chunk(Stream s, string type, byte[] data)
        {
            Span<byte> u = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(u, (uint)data.Length); s.Write(u);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); s.Write(td);
            BinaryPrimitives.WriteUInt32BigEndian(u, Crc(td)); s.Write(u);
        }
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)w); BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)h);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk(ms, "IHDR", ihdr);
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (var y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
        Chunk(ms, "IDAT", raw.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }
}
