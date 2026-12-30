using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Formats;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class MaterialTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-materials-").FullName;
    private readonly SceneHost _host;
    private readonly DataStore _data;

    public MaterialTests()
    {
        var content = Directory.CreateDirectory(Path.Combine(_folder, "Source")).FullName;
        File.WriteAllText(Path.Combine(content, "gold.asset"), DataJson.Write(new Material { Color = new(1, 0.8f, 0.2f), Metallic = 1, Roughness = 0.2f }));
        File.WriteAllText(Path.Combine(content, "stone.asset"), DataJson.Write(new Material { PictureSize = new(2, 3), Stretch = true, Holes = true }));
        _host = new SceneHost(_data = DataStore.FromDirectory(content), new Input());
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    public static TheoryData<ShapeKind> Kinds => new(Enum.GetValues<ShapeKind>());

    /// <summary>The same surface as the plain shape, facing outward, with a picture that lies the right way round and nowhere stretched.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ShapesHaveRoomForAPicture(ShapeKind kind)
    {
        var model = Shapes.BuildModel(kind);
        var plain = Shapes.Build(kind);
        Assert.Equal(Area(plain.Indices.Select(i => plain.Vertices[(int)i].Position).ToArray()), model.Primitives.Sum(p => Area(p.Indices.Select(i => p.Vertices[(int)i].Position).ToArray())), 3);
        var middle = kind == ShapeKind.Ground ? new Vector3(0, -1, 0) : kind == ShapeKind.Ramp ? new Vector3(0, -0.2f, 0.2f) : default;
        var most = new[] { Vector2.Zero, Vector2.Zero };
        foreach (var part in model.Primitives)
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var (a, b, c) = (part.Vertices[(int)part.Indices[i]], part.Vertices[(int)part.Indices[i + 1]], part.Vertices[(int)part.Indices[i + 2]]);
                var facing = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
                Assert.True(facing.Length() > 1e-4f, "a triangle is only a line");
                facing = Vector3.Normalize(facing);
                if (Vector3.Dot(facing, a.Position - middle) < 0) facing = -facing; // which way round is checked against the plain shape below
                foreach (var v in new[] { a, b, c })
                {
                    Assert.Equal(1, v.Normal.Length(), 3);
                    Assert.Equal(1, new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z).Length(), 3);
                    Assert.True(Vector3.Dot(facing, v.Normal) > 0.9f, $"{v.Normal} is not on the outside, {facing}");
                    Assert.InRange(v.Uv.X, 0, 100);
                    most[part.Material] = Vector2.Max(most[part.Material], v.Uv);
                }
                // The picture's right is the tangent's way and its bottom is away from up: how far one goes is how far the other does.
                foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
                {
                    var (step, along) = (to.Position - from.Position, new Vector3(from.Tangent.X, from.Tangent.Y, from.Tangent.Z));
                    var up = Vector3.Cross(from.Normal, along) * from.Tangent.W;
                    var uv = to.Uv - from.Uv;
                    if (part.Material == 0 || kind == ShapeKind.Ramp)
                    {
                        Assert.Equal(Vector3.Dot(step, along), uv.X, 3);
                        Assert.Equal(Vector3.Dot(step, up), -uv.Y, 3);
                    }
                    else if (MathF.Abs(uv.X) > 0.01f && step.Length() > 0.05f) Assert.True(Vector3.Dot(step, along) * uv.X > 0, "the picture is mirrored");
                }
            }
        // Winding, as the plain shape has it, which has been drawn the right way round all along.
        var p = plain.Indices.Take(3).Select(i => plain.Vertices[(int)i]).ToArray();
        var sign = MathF.Sign(Vector3.Dot(Vector3.Cross(p[1].Position - p[0].Position, p[2].Position - p[0].Position), p[0].Normal));
        foreach (var part in model.Primitives)
            for (var i = 0; i < part.Indices.Length; i += 3)
            {
                var q = part.Indices.Skip(i).Take(3).Select(n => part.Vertices[(int)n]).ToArray();
                Assert.Equal(sign, MathF.Sign(Vector3.Dot(Vector3.Cross(q[1].Position - q[0].Position, q[2].Position - q[0].Position), q[0].Normal + q[1].Normal + q[2].Normal)));
            }
        foreach (var part in model.Primitives)
        {
            Assert.Equal(Shapes.Sides(kind)[part.Material].X, most[part.Material].X, 3);
            Assert.Equal(Shapes.Sides(kind)[part.Material].Y, most[part.Material].Y, 3);
        }

        static float Area(Vector3[] corners) => Enumerable.Range(0, corners.Length / 3).Sum(i => Vector3.Cross(corners[i * 3 + 1] - corners[i * 3], corners[i * 3 + 2] - corners[i * 3]).Length() / 2);
    }

    [Fact]
    public void ScenesNameTheMaterialAndShareIt()
    {
        var gold = _data.Load<Material>("Game/gold");
        var stone = _data.Load<Material>("Game/stone");
        Assert.Equal((new Vector2(2, 3), true, true), (stone.PictureSize, stone.Stretch, stone.Holes));
        var scene = new Scene(_host) { Name = "test", Is3D = true };
        scene.Add("a").Add(new Shape3D { Material = gold });
        scene.Add("b").Add(new Model3D { Material = stone, Parts = [new ModelPart { Part = "roof", Material = gold }] });

        var back = SceneFile.Read(SceneFile.Write(scene), _host, "test", w => Assert.Fail(w));
        Assert.Same(gold, back.Objects[0].Get<Shape3D>()!.Material);
        var model = back.Objects[1].Get<Model3D>()!;
        Assert.Same(stone, model.Material);
        Assert.Equal("roof", Assert.Single(model.Parts).Part);
        Assert.Same(gold, model.Parts[0].Material);
    }

    /// <summary>Scenes from before there were materials.</summary>
    [Fact]
    public void AModelWithoutPartsReads()
    {
        const string text = """
            { "version": 1, "scene": { "3d": true }, "objects": [
              { "id": 1, "name": "a", "components": [ { "$type": "Rose.Scenes.Model3D" }, { "$type": "Rose.Scenes.Shape3D", "Metallic": 1 } ] } ] }
            """;
        var o = SceneFile.Read(text, _host, "test", w => Assert.Fail(w)).Objects[0];
        Assert.Empty(o.Get<Model3D>()!.Parts);
        Assert.Null(o.Get<Shape3D>()!.Material);
        Assert.Equal(1, o.Get<Shape3D>()!.Metallic);
    }

    [Fact]
    public void ChangingAMaterialIsUndoneInOrderWithTheScene()
    {
        var scene = new Scene(_host) { Name = "test", Is3D = true };
        var gold = _data.Load<Material>("Game/gold");
        var o = scene.Add("a");
        var history = new History(() => scene, m => Assert.Fail(m), Restore);

        history.Do("Move", [o], () => o.Position.X = 5);
        var before = _data.ToJson(gold);
        gold.Metallic = 0.25f;
        history.DataChanged("Change gold", gold.Id, before, _data.ToJson(gold));
        history.DataChanged("Nothing", gold.Id, before, before);

        history.Undo();
        Assert.Equal(1, gold.Metallic);
        Assert.Equal(5, scene.Objects[0].Position.X);
        history.Undo();
        Assert.Equal(0, scene.Objects[0].Position.X);
        history.Redo();
        history.Redo();
        Assert.Equal(0.25f, gold.Metallic);
        Assert.Equal(5, scene.Objects[0].Position.X);

        void Restore(AssetId id, string json)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            DataJson.Read(_data.Load(id), doc.RootElement, (other, _) => _data.Load(other));
        }
    }

    [Fact]
    public void MakesANewMaterialAndNeverOverAnother()
    {
        var project = EditorProject.Create(Path.Combine(_folder, "Game One"), "Game One", Path.Combine(AppContext.BaseDirectory, "Built", "Editor", "Templates", "Empty"));
        Assert.Equal("Game/Materials/Old Brick", project.CreateMaterial("Old Brick"));
        var file = Path.Combine(project.Content, "Materials", "Old Brick.asset");
        File.AppendAllText(file, " ");
        var text = File.ReadAllText(file);
        Assert.Throws<IOException>(() => project.CreateMaterial("Old Brick"));
        Assert.Equal(text, File.ReadAllText(file));
        foreach (var bad in new[] { "../x", "a/b", "a.b", "" }) Assert.Throws<InvalidDataException>(() => project.CreateMaterial(bad));
    }
}

/// <summary>What the editor's inspector and previews go by.</summary>
public sealed class PreviewTests
{
    private sealed class Hints : IDataVisitor
    {
        public readonly Dictionary<string, DataHint?> All = new();
        private DataHint? _hint;
        private void Note(string label) => (All[label], _hint) = (_hint, null);
        public void Hint(in DataHint hint) => _hint = hint;
        public void Field(string label, ref bool value) => Note(label);
        public void Field(string label, ref int value) => Note(label);
        public void Field(string label, ref long value) => Note(label);
        public void Field(string label, ref float value) => Note(label);
        public void Field(string label, ref double value) => Note(label);
        public void Field(string label, ref string value) => Note(label);
        public void Field(string label, ref Vector2 value) => Note(label);
        public void Field(string label, ref Vector3 value) => Note(label);
        public void Field(string label, ref Vector4 value) => Note(label);
        public void Field(string label, ref AssetId value) => Note(label);
        public void Enum(string label, ref long value, DataEnum info) => Note(label);
        public void Reference<T>(string label, ref T? value) where T : DataAsset => Note(label);
        public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => Note(label);
        public void List<T>(string label, ref List<T> list, ItemVisitor<T> item) => Note(label);
    }

    private static Dictionary<string, DataHint?> Of(DataAsset asset)
    {
        var hints = new Hints();
        asset.VisitData(hints);
        return hints.All;
    }

    [Fact]
    public void FieldsSayWhatTheyAreFor()
    {
        var material = Of(new Material());
        Assert.True(material["Color"] is { Color: true, Tip: not null, Lines: false, Kind: AssetKind.Unknown });
        Assert.True(material["Picture"] is { Color: false, Kind: AssetKind.Texture });
        Assert.True(material["Roughness"] is { HasRange: true, Min: 0, Max: 1, Kind: AssetKind.Unknown });
        Assert.Equal(AssetKind.Model, Of(new Model3D())["Model"]!.Value.Kind);
        Assert.Equal(AssetKind.Sound, Of(new SoundSource())["Sound"]!.Value.Kind);
        Assert.True(Of(new Label())["Text"] is { Lines: true, Color: false });
        Assert.Null(Of(new Shape3D())["Color"]);
    }

    /// <summary>A picture drawn aside gives the frame its camera and light back, also what is added to them later.</summary>
    [Fact]
    public void TheCameraAndLightComeBackWhole()
    {
        Check(new Render.Camera(), c => c.Copy(), (c, from) => c.Set(from));
        Check(new Render.SceneLighting(), l => l.Copy(), (l, from) => l.Set(from));

        static void Check<T>(T thing, Func<T, T> copy, Action<T, T> set)
        {
            var kept = copy(thing);
            var properties = typeof(T).GetProperties().Where(p => p.CanWrite).ToList();
            Assert.NotEmpty(properties);
            foreach (var p in properties)
                p.SetValue(thing, p.GetValue(thing) switch
                {
                    float f => f + 1, int i => i + 1, bool b => !b, Vector3 v => v + Vector3.One, Quaternion => new Quaternion(0, 1, 0, 0),
                    Render.LightingStyle => Render.LightingStyle.Realistic, var other => throw new Xunit.Sdk.XunitException($"{p.Name}: {other}"),
                });
            set(thing, kept);
            foreach (var p in properties) Assert.Equal(p.GetValue(kept), p.GetValue(thing));
        }
    }
}
