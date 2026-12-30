using System.Numerics;
using System.Text.Json;
using Rose.Animation;
using Rose.Formats;
using Rose.Forge;

namespace Rose.Tests;

/// <summary>A tiny skinned glTF written in code: a triangle bound to two joints, with a clip.</summary>
internal static class TinyGltf
{
    // Triangle facing +z in glTF (counter-clockwise seen from +z). v0 on joint 0, v1 shared, v2 on joint 1.
    private static readonly float[] Positions = [0, 0, 0, 1, 0, 0, 0, 1, 0];
    private static readonly float[] Normals = [0, 0, 1, 0, 0, 1, 0, 0, 1];
    private static readonly byte[] Joints = [0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0];
    private static readonly float[] Weights = [1, 0, 0, 0, 0.5f, 0.5f, 0, 0, 1, 0, 0, 0];
    private static readonly ushort[] Indices = [0, 1, 2];
    // Rest worlds: root at (1,0,0), bone at (1,1,0); inverse binds undo them (column-major, translation last).
    private static readonly float[] InverseBinds = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -1, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -1, -1, 0, 1];
    private static readonly float[] Times = [0, 1];
    private static readonly float[] Moves = [0, 1, 0, 0, 3, 0];
    private static readonly float S45 = MathF.Sqrt(0.5f);
    private static readonly float[] Turns = [0, 0, 0, 1, 0, S45, 0, S45];

    public static (byte[] Bin, string Json) Build(bool normals = true, string? bufferUri = null)
    {
        var bin = new MemoryStream();
        var views = new List<object>();
        var accessors = new List<object>();
        int Add(byte[] bytes, int componentType, int count, string type, float[]? min = null, float[]? max = null)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            views.Add(new { buffer = 0, byteOffset = (int)bin.Length, byteLength = bytes.Length });
            bin.Write(bytes);
            accessors.Add(min is null ? new { bufferView = views.Count - 1, componentType, count, type } : new { bufferView = views.Count - 1, componentType, count, type, min, max });
            return accessors.Count - 1;
        }
        static byte[] B(float[] f) => f.SelectMany(BitConverter.GetBytes).ToArray();
        var pos = Add(B(Positions), 5126, 3, "VEC3", [0, 0, 0], [1, 1, 0]);
        var nrm = Add(B(Normals), 5126, 3, "VEC3");
        var jnt = Add(Joints, 5121, 3, "VEC4");
        var wgt = Add(B(Weights), 5126, 3, "VEC4");
        var idx = Add(Indices.SelectMany(BitConverter.GetBytes).ToArray(), 5123, 3, "SCALAR");
        var ibm = Add(B(InverseBinds), 5126, 2, "MAT4");
        var time = Add(B(Times), 5126, 2, "SCALAR", [0], [1]);
        var move = Add(B(Moves), 5126, 2, "VEC3");
        var turn = Add(B(Turns), 5126, 2, "VEC4");
        var bytes = bin.ToArray();
        var attributes = new Dictionary<string, int> { ["POSITION"] = pos, ["JOINTS_0"] = jnt, ["WEIGHTS_0"] = wgt };
        if (normals) attributes["NORMAL"] = nrm;
        object buffer = bufferUri is null ? new { byteLength = bytes.Length } : new { byteLength = bytes.Length, uri = bufferUri == "data" ? "data:application/octet-stream;base64," + Convert.ToBase64String(bytes) : bufferUri };
        var doc = new
        {
            asset = new { version = "2.0" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0, 2 } } },
            nodes = new object[]
            {
                new { name = "root", translation = new[] { 1f, 0, 0 }, children = new[] { 1 } },
                new { name = "bone", translation = new[] { 0f, 1, 0 } },
                new { name = "body", mesh = 0, skin = 0 },
            },
            meshes = new[] { new { primitives = new[] { new { attributes, indices = idx, material = 0 } } } },
            materials = new[] { new { name = "grey", pbrMetallicRoughness = new { baseColorFactor = new[] { 0.5f, 0.5f, 0.5f, 1f } } } },
            skins = new[] { new { joints = new[] { 0, 1 }, inverseBindMatrices = ibm } },
            animations = new[]
            {
                new
                {
                    name = "wave",
                    samplers = new[] { new { input = time, output = move, interpolation = "LINEAR" }, new { input = time, output = turn, interpolation = "LINEAR" } },
                    channels = new object[] { new { sampler = 0, target = new { node = 1, path = "translation" } }, new { sampler = 1, target = new { node = 0, path = "rotation" } } },
                },
            },
            buffers = new[] { buffer },
            bufferViews = views,
            accessors,
        };
        return (bytes, JsonSerializer.Serialize(doc));
    }

    public static byte[] Glb(bool normals = true)
    {
        var (bin, json) = Build(normals);
        var jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
        var jsonPad = (4 - jsonBytes.Length % 4) % 4;
        var binPad = (4 - bin.Length % 4) % 4;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x46546C67); w.Write(2); w.Write(12 + 8 + jsonBytes.Length + jsonPad + 8 + bin.Length + binPad);
        w.Write(jsonBytes.Length + jsonPad); w.Write(0x4E4F534A); w.Write(jsonBytes); w.Write(Enumerable.Repeat((byte)' ', jsonPad).ToArray());
        w.Write(bin.Length + binPad); w.Write(0x004E4942); w.Write(bin); w.Write(new byte[binPad]);
        return ms.ToArray();
    }

    public static ModelFile Read(bool normals = true) =>
        GltfReader.Read(System.Text.Encoding.UTF8.GetBytes(Build(normals, "data").Json), "/virtual/tiny.gltf");
}

public sealed class GltfImportTests
{
    /// <summary>Exporters say BLEND for a lot that is solid or only has holes: only what is really see-through is drawn as such.</summary>
    [Theory]
    [InlineData("BLEND", 0.25f, null, true, 0f)]
    [InlineData("BLEND", 1f, null, false, 0f)]
    [InlineData("BLEND", 1f, new byte[] { 255, 255, 252 }, false, 0f)]
    [InlineData("BLEND", 1f, new byte[] { 255, 0, 255 }, false, 0.5f)]
    [InlineData("BLEND", 1f, new byte[] { 0, 120, 255 }, true, 0f)]
    [InlineData("OPAQUE", 0.25f, new byte[] { 0, 120, 255 }, false, 0f)]
    [InlineData("MASK", 0.25f, new byte[] { 0, 120, 255 }, false, 0.5f)]
    public void OnlyWhatIsSeeThroughIsDrawnSo(string mode, float opacity, byte[]? alphas, bool seeThrough, float cutoff)
    {
        var doc = System.Text.Json.Nodes.JsonNode.Parse(TinyGltf.Build(true, "data").Json)!;
        var material = doc["materials"]![0]!;
        material["alphaMode"] = mode;
        material["pbrMetallicRoughness"]!["baseColorFactor"]![3] = opacity;
        if (alphas is not null)
        {
            material["pbrMetallicRoughness"]!["baseColorTexture"] = new System.Text.Json.Nodes.JsonObject { ["index"] = 0 };
            doc["textures"] = System.Text.Json.Nodes.JsonNode.Parse("""[ { "source": 0 } ]""");
            var png = Convert.ToBase64String(ForgeRegressionTests.Png(alphas));
            doc["images"] = System.Text.Json.Nodes.JsonNode.Parse($$"""[ { "uri": "data:image/png;base64,{{png}}" } ]""");
        }
        var file = GltfReader.Read(System.Text.Encoding.UTF8.GetBytes(doc.ToJsonString()), "/virtual/tiny.gltf");
        using var stream = new MemoryStream();
        file.Write(stream);
        foreach (var read in new[] { file.Materials[0], ModelFile.Read(stream.ToArray()).Materials[0] })
            Assert.Equal((seeThrough, seeThrough ? opacity : 1f, cutoff), (read.SeeThrough, read.Opacity, read.AlphaCutoff));
    }

    /// <summary>See-through things are drawn in the order of how far they are, by their middle and not by where they stand.</summary>
    [Fact]
    public void DepthIsThatOfTheMiddle()
    {
        var file = Rose.Scenes.Shapes.BuildModel(Rose.Scenes.ShapeKind.Box);
        var camera = new Rose.Render.Camera { Orthographic = false, Position = new(0, 0, -10), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) };
        Assert.Equal(5, Depth(Matrix4x4.CreateTranslation(5, 3, 20)), 3);
        file = new ModelFile
        {
            Nodes = file.Nodes, Bones = file.Bones, Materials = file.Materials, Textures = file.Textures, Primitives = file.Primitives, Clips = file.Clips,
            BoundsMin = file.BoundsMin, BoundsMax = new(3.5f, 0.5f, 0.5f),
        };
        Assert.Equal(5 + 1.5f * 2, Depth(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(5, 3, 20)), 3);

        float Depth(Matrix4x4 world)
        {
            var axes = Rose.Render.MeshInstance.From(world, Vector4.One, 0);
            return Rose.Render.ModelRenderer.Depth(new Rose.Render.ModelInstance { AxisX = axes.AxisX, AxisY = axes.AxisY, AxisZ = axes.AxisZ }, file, camera);
        }
    }

    private static void Near(Vector3 expected, Vector3 actual, float tol = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) < tol, $"expected {expected}, got {actual}");

    /// <summary>Where a vertex lands after skinning with the pose.</summary>
    private static Vector3 Skin(ModelPose pose, ModelVertex v)
    {
        var p = Vector3.Zero;
        for (var k = 0; k < 4; k++)
            if (v.Weight(k) > 0) p += Vector3.Transform(v.Position, pose.BoneMatrix(v.Bone(k))) * (v.Weight(k) / 255f);
        return p;
    }

    [Fact]
    public void NodesComeOverMirroredInX()
    {
        var m = TinyGltf.Read();
        Assert.Equal(["root", "bone", "body"], m.Nodes.Select(n => n.Name));
        Assert.Equal([-1, 0, -1], m.Nodes.Select(n => n.Parent));
        Near(new Vector3(-1, 0, 0), m.Nodes[0].Translation);
        Near(new Vector3(0, 1, 0), m.Nodes[1].Translation);
        Assert.Equal(2, m.Bones.Count);
    }

    [Fact]
    public void FrontFacesStayFrontFacesAndNothingIsMirrored()
    {
        var m = TinyGltf.Read();
        var p = Assert.Single(m.Primitives);
        var (a, b, c) = (p.Vertices[p.Indices[0]], p.Vertices[p.Indices[1]], p.Vertices[p.Indices[2]]);
        // The engine's front faces are clockwise: their normal is (b - a) x (c - a). It must agree with the file's normals.
        var front = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
        Near(new Vector3(0, 0, 1), front);
        foreach (var v in p.Vertices) Near(new Vector3(0, 0, 1), v.Normal);
        Near(new Vector3(-1, 0, 0), p.Vertices[1].Position); // glTF +x (the model's left) is engine -x, seen from the front alike
    }

    [Fact]
    public void MissingNormalsBecomeFlatNormalsOnTheFrontSide()
    {
        var p = Assert.Single(TinyGltf.Read(normals: false).Primitives);
        foreach (var v in p.Vertices) Near(new Vector3(0, 0, 1), v.Normal);
    }

    [Fact]
    public void RestPoseSkinsBackToTheBindShape()
    {
        var m = TinyGltf.Read();
        var pose = new ModelPose(m);
        foreach (var v in m.Primitives[0].Vertices) Near(v.Position, Skin(pose, v));
        Near(m.BoundsMin, new Vector3(-1, 0, 0));
        Near(m.BoundsMax, new Vector3(0, 1, 0));
    }

    [Fact]
    public void WeightsAreBytesThatSumTo255()
    {
        var v = TinyGltf.Read().Primitives[0].Vertices;
        Assert.Equal(255, v[0].Weight(0));
        Assert.Equal(255, Enumerable.Range(0, 4).Sum(v[1].Weight));
        Assert.Equal(128, v[1].Weight(0) + 1); // 0.5/0.5 rounds to 128/127, the first takes the rounding
        Span<(float, int)> eight = [(0.1f, 7), (0.5f, 1), (0.05f, 9), (0.3f, 2), (0.2f, 3), (0, 4), (0, 5), (0, 6)];
        var (bones, weights) = GltfReader.PackInfluences(eight);
        Assert.Equal(1u | 2u << 8 | 3u << 16 | 7u << 24, bones);
        var w = Enumerable.Range(0, 4).Select(i => (int)(weights >> (8 * i)) & 0xFF).ToArray();
        Assert.Equal(255, w.Sum());
        Assert.True(w[0] > w[1] && w[1] > w[2] && w[2] > w[3]);
    }

    [Fact]
    public void ColourFactorsAreConvertedFromLinear()
    {
        var c = TinyGltf.Read().Primitives[0].Vertices[0].Color;
        Assert.InRange((int)(c & 0xFF), 186, 189); // linear 0.5 is about sRGB 0.735
        Assert.Equal(255u, c >> 24);
    }

    [Fact]
    public void ClipsPlayInEngineSpace()
    {
        var m = TinyGltf.Read();
        var clip = Assert.Single(m.Clips);
        Assert.Equal("wave", clip.Name);
        Assert.Equal(1f, clip.Duration);
        var pose = new ModelPose(m);
        pose.Sample(clip, 0.5f, loop: false);
        Near(new Vector3(0, 2, 0), pose.GetTranslation(1));
        pose.Sample(clip, 1f, loop: false);
        // A quarter turn about +y takes glTF +x to -z; mirrored, engine -x must go to -z too.
        Near(new Vector3(0, 0, -1), Vector3.Transform(new Vector3(-1, 0, 0), pose.GetRotation(0)));
        // The bone hangs off the turned root: world (−1,0,0) + turn·(0,3,0).
        Near(new Vector3(-1, 3, 0), pose.NodeMatrix(1).Translation);
    }

    [Fact]
    public void GlbAndGltfGiveTheSameModel()
    {
        var a = TinyGltf.Read();
        var b = GltfReader.Read(TinyGltf.Glb(), "/virtual/tiny.glb");
        Assert.Equal(a.Primitives[0].Vertices, b.Primitives[0].Vertices);
        Assert.Equal(a.Primitives[0].Indices, b.Primitives[0].Indices);
    }

    [Fact]
    public void ExternalBuffersMustStayInTheModelsFolder()
    {
        var dir = Directory.CreateTempSubdirectory("gltf-test-").FullName;
        try
        {
            var (bin, json) = TinyGltf.Build(bufferUri: "tiny.bin");
            File.WriteAllBytes(Path.Combine(dir, "tiny.bin"), bin);
            var path = Path.Combine(dir, "tiny.gltf");
            Assert.Single(GltfReader.Read(System.Text.Encoding.UTF8.GetBytes(json), path).Primitives);
            var deps = new GltfImporter().Dependencies(new ImportInput(path, System.Text.Encoding.UTF8.GetBytes(json), MetaFile.LoadOrCreate(path, out _)));
            Assert.Equal([Path.Combine(dir, "tiny.bin")], deps);
            var (_, escape) = TinyGltf.Build(bufferUri: "../secret.bin");
            var ex = Assert.Throws<InvalidDataException>(() => GltfReader.Read(System.Text.Encoding.UTF8.GetBytes(escape), path));
            Assert.Contains("outside the model's folder", ex.Message);
            Assert.Null(GltfReader.ResolveUri(dir, "/etc/passwd"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void BrokenFilesFailWithAMessage()
    {
        Assert.ThrowsAny<Exception>(() => GltfReader.Read("{ not json"u8.ToArray(), "x.gltf"));
        var ex = Assert.Throws<InvalidDataException>(() => GltfReader.Read("""{"asset":{"version":"2.0"},"extensionsRequired":["KHR_draco_mesh_compression"]}"""u8.ToArray(), "x.gltf"));
        Assert.Contains("Draco", ex.Message);
        ex = Assert.Throws<InvalidDataException>(() => GltfReader.Read("""{"asset":{"version":"2.0"},"nodes":[{}]}"""u8.ToArray(), "x.gltf"));
        Assert.Contains("no triangles", ex.Message);
    }

    [Fact]
    public void ModelFilesRoundTripAndRejectDamage()
    {
        var m = TinyGltf.Read();
        var ms = new MemoryStream();
        m.Write(ms);
        var bytes = ms.ToArray();
        var back = ModelFile.Read(bytes);
        Assert.Equal(m.Primitives[0].Vertices, back.Primitives[0].Vertices);
        Assert.Equal(m.Nodes, back.Nodes);
        Assert.Equal(m.Bones, back.Bones);
        Assert.Equal(m.Clips[0].Channels[1].Values, back.Clips[0].Channels[1].Values);
        Assert.Equal(m.BoundsMax, back.BoundsMax);
        for (var cut = 0; cut < bytes.Length; cut += 37)
            Assert.Throws<InvalidDataException>(() => ModelFile.Read(bytes.AsSpan(0, cut)));
    }

    [Fact]
    public void ForgeBuildsTheBundledKenneyCharacter()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "RoseEngine.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var source = Path.Combine(root!, "games/ModelViewer/Content/Models");
        var dir = Directory.CreateTempSubdirectory("gltf-forge-").FullName;
        try
        {
            // Copy, so the test never writes .meta files into the repository.
            foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".meta")))
            {
                var to = Path.Combine(dir, "Content", Path.GetRelativePath(source, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
            var result = new ContentBuilder().Build(new BuildOptions { Roots = [new ContentRoot("Game", Path.Combine(dir, "Content"))], OutputDirectory = Path.Combine(dir, "Built") });
            Assert.True(result.Succeeded, string.Join("\n", result.Errors));
            var manifest = Manifest.Read(File.ReadAllBytes(Path.Combine(dir, "Built", Manifest.FileName)));
            var entry = Assert.Single(manifest.Entries, e => e.Kind == AssetKind.Model);
            var model = ModelFile.Read(File.ReadAllBytes(Path.Combine(dir, "Built", entry.File)));
            Assert.Equal(["static", "idle", "walk", "jump"], model.Clips.Select(c => c.Name));
            Assert.Equal(512, Assert.Single(model.Textures).Width);
            Assert.Equal(ModelImageFormat.Png, model.Textures[0].Format);
            Assert.Equal(10, model.Textures[0].Decode().Mips.Length);
            Assert.True(model.Materials[0].DoubleSided);
            Assert.InRange(model.BoundsMax.Y - model.BoundsMin.Y, 1.0f, 1.2f);
            // Every part rides on its node: the arms swing in the walk.
            var arm = model.FindNode("arm-left");
            Assert.True(arm >= 0);
            var pose = new ModelPose(model);
            var rest = pose.NodeMatrix(arm);
            pose.Sample(model.FindClip("walk")!, 0.1f);
            Assert.NotEqual(rest, pose.NodeMatrix(arm));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class ModelPoseTests
{
    private static ModelFile OneNode(ModelInterpolation interpolation) => new()
    {
        Nodes = [new ModelNode("n", -1, Vector3.Zero, Quaternion.Identity, Vector3.One)],
        Bones = [new ModelBone(0, Matrix4x4.Identity)],
        Materials = [new ModelMaterial("m", -1, false, 0)],
        Textures = [],
        Primitives = [new ModelPrimitive([new ModelVertex(Vector3.Zero, Vector3.UnitY, new Vector4(1, 0, 0, 1), Vector2.Zero, ~0u, 0, 255)], [0, 0, 0], 0)],
        Clips = [new ModelClip("slide", 2f, [new ModelChannel(0, ModelChannelPath.Translation, interpolation, [0f, 1f, 2f], [0, 0, 0, 10, 0, 0, 20, 0, 0])])],
    };

    [Fact]
    public void SamplingInterpolatesLoopsAndHolds()
    {
        var m = OneNode(ModelInterpolation.Linear);
        var pose = new ModelPose(m);
        pose.Sample(m.Clips[0], 0.25f);
        Assert.Equal(2.5f, pose.GetTranslation(0).X, 4);
        pose.Sample(m.Clips[0], 2.5f); // loops round to 0.5
        Assert.Equal(5f, pose.GetTranslation(0).X, 4);
        pose.Sample(m.Clips[0], -0.5f); // and backwards to 1.5
        Assert.Equal(15f, pose.GetTranslation(0).X, 4);
        pose.Sample(m.Clips[0], 9f, loop: false);
        Assert.Equal(20f, pose.GetTranslation(0).X, 4);
        var step = OneNode(ModelInterpolation.Step);
        var stepped = new ModelPose(step);
        stepped.Sample(step.Clips[0], 1.9f);
        Assert.Equal(10f, stepped.GetTranslation(0).X, 4);
    }

    [Fact]
    public void BlendingMovesPartWayAndCountsChanges()
    {
        var m = OneNode(ModelInterpolation.Linear);
        var pose = new ModelPose(m);
        var v = pose.Version;
        pose.Blend(m.Clips[0], 1f, 0.25f);
        Assert.Equal(2.5f, pose.GetTranslation(0).X, 4);
        Assert.True(pose.Version > v);
        pose.Reset();
        Assert.Equal(0f, pose.GetTranslation(0).X);
        var rows = new Vector4[3];
        pose.Sample(m.Clips[0], 1f);
        pose.WritePalette(rows);
        Assert.Equal(new Vector4(1, 0, 0, 10), rows[0]); // row 0 moves x: dot(row, (p,1)) = p.x + 10
    }
}

public sealed class JpegTests
{
    private const string Baseline = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAIBAQEBAQIBAQECAgICAgQDAgICAgUEBAMEBgUGBgYFBgYGBwkIBgcJBwYGCAsICQoKCgoKBggLDAsKDAkKCgr/2wBDAQICAgICAgUDAwUKBwYHCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgr/wAARCAAQABgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD5br1j9l//AJjn/bt/7Vr5nr9Uv+DZr/mtn/ct/wDuUr6zj76KX+rvCWJzD+2Ofk5Pd+r8t+apGO/t3a177H6V4u+P3/EbvDzG8Ff2b9U+t+z/AH3tva8nsq1Ov/D9lT5ub2fL8cbc3Nraz8dor9tKK/m3/iEf/Ub/AOU//uh/Ev8AxL5/1Mv/ACj/APdT/9k=";
    private const string Progressive = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAIBAQEBAQIBAQECAgICAgQDAgICAgUEBAMEBgUGBgYFBgYGBwkIBgcJBwYGCAsICQoKCgoKBggLDAsKDAkKCgr/2wBDAQICAgICAgUDAwUKBwYHCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgr/wgARCAAQABgDAREAAhEBAxEB/8QAFgAAAwAAAAAAAAAAAAAAAAAABgcI/8QAFwEAAwEAAAAAAAAAAAAAAAAABQcICf/aAAwDAQACEAMQAAABVq/r4sGSwWDJYQ+gTkqlYlqpWJb/xAAXEAADAQAAAAAAAAAAAAAAAAAABhAI/9oACAEBAAEFAhXuZp//xAAdEQABAgcAAAAAAAAAAAAAAAAQAAUIQkWBg8HD/9oACAEDAQE/AVEvSs/Etc9tj//EABwRAAEDBQAAAAAAAAAAAAAAABAABQdCRIGCwv/aAAgBAgEBPwFONOTI1rvwP//EABsQAAEEAwAAAAAAAAAAAAAAABAAAwWChMHD/9oACAEBAAY/Ak/XZm8bqP/EABQQAQAAAAAAAAAAAAAAAAAAACD/2gAIAQEAAT8hQB//2gAMAwEAAgADAAAAEAAAP//EABQRAQAAAAAAAAAAAAAAAAAAACD/2gAIAQMBAT8QWB//xAAXEQADAQAAAAAAAAAAAAAAAAAAIIHw/9oACAECAQE/EDKLX//EABQQAQAAAAAAAAAAAAAAAAAAACD/2gAIAQEAAT8QRx//2Q==";
    private const string Gray = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAIBAQEBAQIBAQECAgICAgQDAgICAgUEBAMEBgUGBgYFBgYGBwkIBgcJBwYGCAsICQoKCgoKBggLDAsKDAkKCgr/wAALCAAQABgBAREA/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/9oACAEBAAA/APluvWP2X/8AmOf9u3/tWvWK+D6/VL/g2a/5rZ/3Lf8A7lK/VKv/2Q==";
    private const string ProgressiveRestarts = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wgARCAAQABgDASEAAhEBAxEB/8QAGQAAAgMBAAAAAAAAAAAAAAAAAAcDBQYI/8QAFwEBAQEBAAAAAAAAAAAAAAAABwAFBv/dAAQAAf/aAAwDAQACEAMQAAABxF7xyP8A/9CQOx//0Vm8E7J//9LpUr//xAAWEAEBAQAAAAAAAAAAAAAAAAAABQf/2gAIAQEAAQUCf//Qlv/Rf//Sf//TzN//1H//xAAdEQABAgcAAAAAAAAAAAAAAAAAAQIDBAYzNYKy/9oACAEDAQE/Aa1wExr20//QP//RgXEP/9I//8QAGxEAAgEFAAAAAAAAAAAAAAAAAAEDBTI0gbH/2gAIAQIBAT8BmsZ//9A//9Gs4Mmuo//SP//EABkQAQACAwAAAAAAAAAAAAAAAAADBYGDwv/aAAgBAQAGPwJ//9CTD//Rf//Sf//TstfT/9R//8QAFhABAQEAAAAAAAAAAAAAAAAAAIHw/9oACAEBAAE/IX//0Mq//9F//9J//9Nf/9R//9oADAMBAAIAAwAAABDP/9AP/9FP/9LP/8QAFhEBAQEAAAAAAAAAAAAAAAAAALEB/9oACAEDAQE/EFn/0H//0aJr/9J//8QAFREBAQAAAAAAAAAAAAAAAAAAALH/2gAIAQIBAT8Qir//0H//0SX/0n//xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAE/EH//0D//0X//0n//0wf/1H//2Q==";


    [Theory]
    [InlineData(nameof(Baseline))]
    [InlineData(nameof(Progressive))]
    [InlineData(nameof(ProgressiveRestarts))]
    public void ColourJpegsDecode(string name)
    {
        var data = Convert.FromBase64String((string)typeof(JpegTests).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!);
        var (w, h, rgba) = Jpeg.Decode(data, name);
        Assert.Equal((24, 16), (w, h));
        void At(int x, int y, int r, int g, int b)
        {
            var o = (y * w + x) * 4;
            Assert.True(Math.Abs(rgba[o] - r) < 28 && Math.Abs(rgba[o + 1] - g) < 28 && Math.Abs(rgba[o + 2] - b) < 28,
                $"{name} at {x},{y}: {rgba[o]},{rgba[o + 1]},{rgba[o + 2]} not near {r},{g},{b}");
            Assert.Equal(255, rgba[o + 3]);
        }
        At(3, 3, 220, 30, 30);
        At(20, 3, 30, 200, 40);
        At(3, 12, 40, 60, 210);
        At(20, 12, 240, 240, 240);
    }

    [Fact]
    public void GreyJpegsDecode()
    {
        var (w, _, rgba) = Jpeg.Decode(Convert.FromBase64String(Gray), "grey");
        var o = (12 * w + 20) * 4;
        Assert.InRange((int)rgba[o], 225, 255);
        Assert.Equal(rgba[o], rgba[o + 1]);
    }

    [Fact]
    public void DamagedJpegsFailWithAMessage()
    {
        var data = Convert.FromBase64String(Baseline);
        Assert.Throws<InvalidDataException>(() => Jpeg.Decode(data[..200], "cut"));
        Assert.Throws<InvalidDataException>(() => Jpeg.Decode([1, 2, 3, 4], "junk"));
    }
}
