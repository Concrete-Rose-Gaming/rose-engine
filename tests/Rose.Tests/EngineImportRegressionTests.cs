using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rose.Animation;
using Rose.Data;
using Rose.Forge;
using Rose.Formats;
using Rose.Render;
using Rose.Tests.DataSamples;

namespace Rose.Tests;

/// <summary>Bugs found by the hunts through the 3D, model and data asset code.</summary>
public sealed class EngineImportRegressionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hunt-").FullName;
    private string Content => Path.Combine(_dir, "Content");
    private string Out => Path.Combine(_dir, "Built");

    public EngineImportRegressionTests() => Directory.CreateDirectory(Content);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string rel, string text)
    {
        var path = Path.Combine(Content, rel);
        File.WriteAllText(path, text);
        return path;
    }

    private BuildResult Build() => new ContentBuilder().Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out });
    private static string Unit(string rest) => "{ \"$type\": \"Rose.Tests.DataSamples.TestUnit\", " + rest + " }";

    [Fact]
    public void PuttingTheSourceBackAfterASaveRebuilds()
    {
        var source = Write("a.asset", Unit("\"Cost\": 1"));
        Assert.True(Build().Succeeded);
        var original = File.ReadAllBytes(source);
        var store = new DataStore(Out);
        var a = store.Load<TestUnit>("Game/a");
        a.Cost = 999;
        store.Save(a);
        File.WriteAllBytes(source, original);
        Assert.True(Build().Succeeded);
        Assert.Equal(1, new DataStore(Out).Load<TestUnit>("Game/a").Cost);
    }

    [Fact]
    public void TextThatLooksLikeANumberListIsKept()
    {
        Write("a.asset", Unit("\"DisplayName\": \"say \\\"[1,2] [ 5 ]\", \"Size\": [1,2]"));
        Assert.True(Build().Succeeded);
        var a = new DataStore(Out).Load<TestUnit>("Game/a");
        Assert.Equal("say \"[1,2] [ 5 ]", a.DisplayName);
        Assert.Contains("[1, 2]", new DataStore(Out).ToJson(a));
    }

    [Theory]
    [InlineData("[\n  1,\n  -2.5e+3\n]", "[1, -2.5e+3]")]
    [InlineData("{ \"a [1,2]\": [ [1,2],\n [3] ] }", "{ \"a [1,2]\": [ [1, 2],\n [3] ] }")]
    [InlineData("[ ]", "[ ]")]
    [InlineData("[ true, 1 ]", "[ true, 1 ]")]
    [InlineData("[ \"\\\\\", [4,5] ]", "[ \"\\\\\", [4, 5] ]")]
    [InlineData("[1,2", "[1,2")]
    public void ListsOfNumbersAreWrittenOnOneLine(string json, string tidy) => Assert.Equal(tidy, DataJson.Tidy(json));

    [Fact]
    public void AFileWithAByteOrderMarkLoads()
    {
        File.WriteAllText(Path.Combine(Content, "a.asset"), Unit("\"Cost\": 3"), new UTF8Encoding(true));
        Assert.True(Build().Succeeded);
        Assert.Equal(3, new DataStore(Out).Load<TestUnit>("Game/a").Cost);
        Assert.Equal(3, DataStore.FromDirectory(Content).Load<TestUnit>("Game/a").Cost);
    }

    [Fact]
    public void ACopyHasItsOwnListsAtEveryDepth()
    {
        var unit = new TestUnit { Grid = [[1]], Main = new Bonus { Notes = ["x"] }, Bonuses = [new Bonus { Notes = ["x"] }] };
        var copy = unit.Copy<TestUnit>();
        copy.Grid[0].Add(2);
        copy.Main.Notes.Add("y");
        copy.Bonuses[0].Notes.Add("y");
        Assert.Equal((1, 1, 1), (unit.Grid[0].Count, unit.Main.Notes.Count, unit.Bonuses[0].Notes.Count));
        Assert.Equal((2, 2, 2), (copy.Grid[0].Count, copy.Main.Notes.Count, copy.Bonuses[0].Notes.Count));
    }

    [Fact]
    public void AFailedLoadLeavesNoHalfReadAssetBehind()
    {
        Write("a.asset", Unit("\"UpgradesTo\": { \"asset\": \"Game/b\" }, \"Zost\": 5"));
        Write("b.asset", Unit("\"UpgradesTo\": { \"asset\": \"Game/a\" }"));
        var store = DataStore.FromDirectory(Content);
        Assert.Throws<DataException>(() => store.Load<TestUnit>("Game/a"));
        Assert.Empty(store.Loaded);
        Write("a.asset", Unit("\"UpgradesTo\": { \"asset\": \"Game/b\" }, \"Cost\": 5"));
        var a = store.Load<TestUnit>("Game/a");
        Assert.Same(a, store.Load<TestUnit>("Game/b").UpgradesTo);
    }

    [Theory]
    [InlineData("Small", 300)]
    [InlineData("Small", -1)]
    [InlineData("Unsigned", 5_000_000_000)]
    [InlineData("Rank", 5_000_000_000)]
    public void ANumberTooBigForItsFieldIsRefused(string field, long value)
    {
        using var doc = JsonDocument.Parse($"{{ \"{field}\": {value} }}");
        var ex = Assert.Throws<DataException>(() => DataJson.Read(new TestUnit(), doc.RootElement, (_, _) => null));
        Assert.Contains(field, ex.Message);
    }

    [Fact]
    public void AMirroredNodeKeepsItsFrontFaces()
    {
        var json = JsonNode.Parse(TinyGltf.Build(true, "data").Json)!.AsObject();
        var node = json["nodes"]![2]!.AsObject();
        node.Remove("skin");
        node["scale"] = new JsonArray(-1, 1, 1);
        var model = GltfReader.Read(Encoding.UTF8.GetBytes(json.ToJsonString()), "/virtual/t.gltf");
        var pose = new ModelPose(model);
        var p = model.Primitives[0];
        Vector3 At(int i) => Vector3.Transform(p.Vertices[p.Indices[i]].Position, pose.BoneMatrix(p.Vertices[p.Indices[i]].Bone(0)));
        var front = Vector3.Cross(At(1) - At(0), At(2) - At(0));
        Assert.True(Vector3.Dot(front, Vector3.TransformNormal(p.Vertices[0].Normal, pose.BoneMatrix(p.Vertices[0].Bone(0)))) > 0);
    }

    private static void FailsCheaply(Action decode)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(decode);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
    }

    [Fact]
    public void ATinyJpegClaimingToBeHugeFailsCheaply() =>
        FailsCheaply(() => Jpeg.Decode([0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0x40, 0, 0x40, 0, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 0xFF, 0xD9], "tiny"));

    [Theory]
    [InlineData(16384)]
    [InlineData(16383)]
    public void ATinyPngClaimingToBeHugeFailsCheaply(int width)
    {
        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]);
        png.Write("IHDR"u8);
        png.Write([0, 0, (byte)(width >> 8), (byte)width, 0, 0, 0x40, 0, 16, 6, 0, 0, 0, 0, 0, 0, 0]);
        FailsCheaply(() => Png.Decode(png.ToArray(), "tiny"));
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(0, 100)]
    public void AMapCameraWithNoZoomRangeStaysFinite(float min, float max)
    {
        var rig = new StrategyCamera { MinDistance = min, MaxDistance = max };
        rig.Snap(Vector2.Zero, min, 0);
        Assert.InRange(rig.Pitch, 0f, 2f);
    }

    [Fact]
    public void ShadowsSurviveANearPlanePastTheShadowDistance()
    {
        var camera = new Camera { Orthographic = false, Near = 70, Far = 9000, FieldOfViewY = 0.75f };
        var (m, texel) = MeshRenderer.SunView(camera, 16 / 9f, new Vector3(0.4f, 0.8f, -0.3f), 60, 2048);
        Assert.True(float.IsFinite(texel) && float.IsFinite(m.M41));
    }
}
