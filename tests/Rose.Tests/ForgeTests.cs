using Rose.Formats;
using Rose.Forge;

namespace Rose.Tests;

/// <summary>Fake importer: no native code, counts invocations, output = source bytes reversed.</summary>
internal sealed class FakeImporter : IImporter
{
    public int Calls;
    public int Version { get; set; } = 1;
    public string Name => "fake";
    public AssetKind Kind => AssetKind.Texture;
    public bool Handles(string path) => path.EndsWith(".txt", StringComparison.Ordinal);
    public ImportOutput Import(ImportInput input)
    {
        Interlocked.Increment(ref Calls);
        if (input.Source.Length > 0 && input.Source[0] == (byte)'!') throw new InvalidDataException("bad asset");
        return new ImportOutput(input.Source.Reverse().ToArray(), ".rtex");
    }
}

public sealed class ForgeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forge-test-").FullName;
    private string Content => Path.Combine(_dir, "Content");
    private string Out => Path.Combine(_dir, "Built");

    public ForgeTests() => Directory.CreateDirectory(Path.Combine(Content, "Sprites"));
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private BuildResult Build(FakeImporter importer, string? codegen = null) =>
        new ContentBuilder([importer]).Build(new BuildOptions
        {
            Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out,
            CodegenMount = codegen is null ? null : "Game", CodegenPath = codegen, CodegenNamespace = "TestGame",
        });

    private void Write(string rel, string text) => File.WriteAllText(Path.Combine(Content, rel), text);
    private Manifest ReadManifest() => Manifest.Read(File.ReadAllBytes(Path.Combine(Out, Manifest.FileName)));

    [Fact]
    public void SecondBuildIsFullyCached()
    {
        Write("Sprites/hero.txt", "abc");
        var imp = new FakeImporter();
        Assert.True(Build(imp).Succeeded);
        var r = Build(imp);
        Assert.Equal(1, imp.Calls);
        Assert.Equal((0, 1), (r.Imported, r.Cached));
    }

    [Fact]
    public void ChangingContentSettingsOrImporterVersionReimports()
    {
        Write("Sprites/hero.txt", "abc");
        var imp = new FakeImporter();
        Build(imp);
        Write("Sprites/hero.txt", "abcd");
        Build(imp);
        Assert.Equal(2, imp.Calls);

        File.AppendAllText(Path.Combine(Content, "Sprites/hero.txt.meta"), "filter = linear\n");
        Build(imp);
        Assert.Equal(3, imp.Calls);

        imp.Version = 2;
        Build(imp);
        Assert.Equal(4, imp.Calls);
    }

    [Fact]
    public void MetaGuidSurvivesRename()
    {
        Write("Sprites/hero.txt", "abc");
        Build(new FakeImporter());
        var id = ReadManifest().Entries.Single().Id;

        File.Move(Path.Combine(Content, "Sprites/hero.txt"), Path.Combine(Content, "Sprites/player.txt"));
        File.Move(Path.Combine(Content, "Sprites/hero.txt.meta"), Path.Combine(Content, "Sprites/player.txt.meta"));
        var imp = new FakeImporter();
        Build(imp);
        var entry = ReadManifest().Entries.Single();
        Assert.Equal(id, entry.Id);
        Assert.Equal("Game/Sprites/player", entry.Name);
        Assert.Equal(0, imp.Calls); // same bytes, same settings: still cached under the same id
    }

    [Fact]
    public void DuplicateGuidIsAnError()
    {
        Write("Sprites/a.txt", "abc");
        Build(new FakeImporter());
        Write("Sprites/b.txt", "xyz");
        File.Copy(Path.Combine(Content, "Sprites/a.txt.meta"), Path.Combine(Content, "Sprites/b.txt.meta"));
        var r = Build(new FakeImporter());
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Contains("duplicate guid"));
    }

    [Fact]
    public void FailedAssetDoesNotWriteManifestButKeepsOthersCached()
    {
        Write("Sprites/good.txt", "abc");
        Write("Sprites/bad.txt", "!oops");
        var imp = new FakeImporter();
        var r = Build(imp);
        Assert.False(r.Succeeded);
        Assert.False(File.Exists(Path.Combine(Out, Manifest.FileName)));

        Write("Sprites/bad.txt", "fixed");
        imp.Calls = 0;
        Assert.True(Build(imp).Succeeded);
        Assert.Equal(1, imp.Calls); // only the fixed asset reimported
    }

    [Fact]
    public void DeletedSourceRemovesOutput()
    {
        Write("Sprites/a.txt", "abc");
        Build(new FakeImporter());
        var file = ReadManifest().Entries.Single().File;
        File.Delete(Path.Combine(Content, "Sprites/a.txt"));
        Build(new FakeImporter());
        Assert.Empty(ReadManifest().Entries);
        Assert.False(File.Exists(Path.Combine(Out, file)));
    }

    [Fact]
    public void GeneratesTypedAccessors()
    {
        Write("Sprites/hero-idle.txt", "abc");
        var cs = Path.Combine(_dir, "Assets.g.cs");
        Build(new FakeImporter(), cs);
        var text = File.ReadAllText(cs);
        var id = ReadManifest().Entries.Single().Id;
        Assert.Contains("namespace TestGame;", text);
        Assert.Contains("public static partial class Sprites", text);
        Assert.Contains($"HeroIdle = new(new global::System.Guid(\"{id}\"))", text);
    }

    [Fact]
    public void BudgetIsEnforced()
    {
        Write("Sprites/a.txt", new string('x', 4096));
        var r = new ContentBuilder([new FakeImporter()]).Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out, BudgetBytes = 1024 });
        Assert.False(r.Succeeded);
        Assert.Contains(r.Errors, e => e.Contains("budget"));
    }

    [Theory]
    [InlineData("hero", "Hero")]
    [InlineData("hero-idle_2", "HeroIdle2")]
    [InlineData("2d", "_2d")]
    [InlineData("---", "_")]
    public void Identifiers(string raw, string expected) => Assert.Equal(expected, AccessorGenerator.Identifier(raw));

    [Fact]
    public void MetaParseRejectsGarbage()
    {
        Assert.Throws<FormatException>(() => MetaFile.Parse("nonsense", "x"));
        Assert.Throws<FormatException>(() => MetaFile.Parse("filter = linear", "x"));
        Assert.Throws<FormatException>(() => MetaFile.Parse($"guid = {Guid.Empty}", "x"));
        var m = MetaFile.Parse($"# c\nguid = {Guid.NewGuid()}\nb = 2\na = 1\n", "x");
        Assert.Equal("a=1\nb=2", m.CanonicalSettings);
    }

    [Fact]
    public void PremultiplyRoundsCorrectly()
    {
        byte[] px = [255, 128, 0, 128, 10, 20, 30, 255, 200, 200, 200, 0];
        TextureImporter.Premultiply(px);
        Assert.Equal(new byte[] { 128, 64, 0, 128, 10, 20, 30, 255, 0, 0, 0, 0 }, px);
    }
}
