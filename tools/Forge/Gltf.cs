using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>
/// glTF 2.0 (.gltf with its .bin and images, or a single .glb) to the engine's model format (.rmodel).
/// Brings in meshes, vertex colours, base-colour textures (PNG or baseline JPEG), the node tree, skins and
/// animation clips, and turns glTF's right-handed space into the engine's left-handed one by mirroring x, so a
/// model that faces +z in Blender's export still faces +z (forward) here and nothing comes out mirrored.
/// Settings (.meta): scale = 1 (multiplies every length), clips = true (false drops the animations).
/// </summary>
public sealed class GltfImporter : IImporter
{
    public string Name => "gltf";
    public int Version => 4;
    public AssetKind Kind => AssetKind.Model;

    public bool Handles(string path) =>
        path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);

    public ImportOutput Import(ImportInput input)
    {
        var scaleText = input.Meta.Get("scale", "1");
        if (!float.TryParse(scaleText, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || !(scale > 0) || float.IsInfinity(scale))
            throw new FormatException($"scale must be a positive number, got '{scaleText}'");
        var clipsText = input.Meta.Get("clips", "true");
        if (!bool.TryParse(clipsText, out var clips)) throw new FormatException($"clips must be true or false, got '{clipsText}'");
        var model = GltfReader.Read(input.Source, input.SourcePath, scale, clips);
        using var ms = new MemoryStream();
        model.Write(ms);
        return new ImportOutput(ms.ToArray(), ".rmodel");
    }

    /// <summary>The .bin buffers and images a .gltf names: their bytes join the cache key.</summary>
    public IEnumerable<string> Dependencies(ImportInput input)
    {
        try
        {
            var doc = GltfReader.Parse(input.Source, out _);
            var dir = Path.GetDirectoryName(Path.GetFullPath(input.SourcePath))!;
            var found = new List<string>();
            foreach (var list in new[] { "buffers", "images" })
                if (doc.RootElement.TryGetProperty(list, out var items))
                    foreach (var item in items.EnumerateArray())
                        if (item.TryGetProperty("uri", out var uri) && uri.GetString() is { } u && !u.StartsWith("data:", StringComparison.Ordinal)
                            && GltfReader.ResolveUri(dir, u) is { } path && File.Exists(path))
                            found.Add(path);
            return found;
        }
        catch (Exception) { return []; } // Import reports the real problem
    }
}

/// <summary>The parsing half of <see cref="GltfImporter"/>, kept apart so tests can feed it bytes directly.</summary>
public static class GltfReader
{
    private const int GlbMagic = 0x46546C67; // "glTF"

    public static JsonDocument Parse(byte[] source, out byte[]? glbBinary)
    {
        glbBinary = null;
        if (source.Length >= 12 && BitConverter.ToInt32(source, 0) == GlbMagic)
        {
            var length = (int)Math.Min(BitConverter.ToUInt32(source, 8), (uint)source.Length);
            var pos = 12;
            JsonDocument? json = null;
            while (pos + 8 <= length)
            {
                var chunkLength = (int)BitConverter.ToUInt32(source, pos);
                var type = BitConverter.ToUInt32(source, pos + 4);
                if (chunkLength < 0 || pos + 8 + chunkLength > length) throw new InvalidDataException("a GLB chunk runs past the end of the file");
                var chunk = source.AsMemory(pos + 8, chunkLength);
                if (type == 0x4E4F534A) json = JsonDocument.Parse(chunk); // "JSON"
                else if (type == 0x004E4942 && glbBinary is null) glbBinary = chunk.ToArray(); // "BIN\0"
                pos += 8 + ((chunkLength + 3) & ~3);
            }
            return json ?? throw new InvalidDataException("the GLB has no JSON chunk");
        }
        return JsonDocument.Parse(source, new JsonDocumentOptions { AllowTrailingCommas = true });
    }

    /// <summary>A file a glTF names, only if it lies inside the glTF's own folder (a model file must not read anything else).</summary>
    internal static string? ResolveUri(string dir, string uri)
    {
        var relative = Uri.UnescapeDataString(uri);
        if (Path.IsPathRooted(relative)) return null;
        var full = Path.GetFullPath(Path.Combine(dir, relative));
        var rel = Path.GetRelativePath(dir, full);
        return rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? null : full;
    }

    public static ModelFile Read(byte[] source, string sourcePath, float scale = 1f, bool clips = true)
    {
        using var doc = Parse(source, out var glb);
        try
        {
            return new Builder(doc.RootElement, glb, Path.GetDirectoryName(Path.GetFullPath(sourcePath))!, scale, clips).Build();
        }
        catch (KeyNotFoundException ex) { throw new InvalidDataException($"missing glTF property ({ex.Message})"); }
        catch (InvalidOperationException ex) { throw new InvalidDataException($"unexpected glTF value ({ex.Message})"); }
    }

    /// <summary>The four strongest influences as bytes, weights rounded so they sum to exactly 255.</summary>
    internal static (uint Bones, uint Weights) PackInfluences(Span<(float W, int B)> influences)
    {
        influences.Sort((a, b) => b.W.CompareTo(a.W));
        var top = influences[..Math.Min(4, influences.Length)];
        var sum = 0f;
        foreach (var x in top) sum += Math.Max(0f, x.W);
        if (sum <= 0f) return ((uint)top[0].B, 255u);
        Span<int> w = stackalloc int[4];
        var total = 0;
        for (var k = 0; k < top.Length; k++) total += w[k] = (int)MathF.Round(Math.Max(0f, top[k].W) / sum * 255f);
        w[0] += 255 - total; // the strongest takes the rounding
        uint bones = 0, weights = 0;
        for (var k = 0; k < top.Length; k++)
        {
            if (w[k] <= 0) continue;
            bones |= (uint)top[k].B << (8 * k);
            weights |= (uint)w[k] << (8 * k);
        }
        return (bones, weights);
    }

    /// <summary>
    /// Tangents from the texture layout, for files that have UVs but no TANGENT. The tangent follows increasing u;
    /// w is chosen so cross(normal, tangent) * w points up the picture (decreasing v), the way glTF normal maps
    /// expect (+y green is up).
    /// </summary>
    internal static void ComputeTangents(ModelVertex[] vertices, uint[] indices)
    {
        var tan = new Vector3[vertices.Length];
        var bit = new Vector3[vertices.Length];
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            var (a, b, c) = (vertices[indices[t]], vertices[indices[t + 1]], vertices[indices[t + 2]]);
            var (e1, e2) = (b.Position - a.Position, c.Position - a.Position);
            var (d1, d2) = (b.Uv - a.Uv, c.Uv - a.Uv);
            var det = d1.X * d2.Y - d2.X * d1.Y;
            if (MathF.Abs(det) < 1e-12f) continue;
            var r = 1f / det;
            var tu = (e1 * d2.Y - e2 * d1.Y) * r;
            var tv = (e2 * d1.X - e1 * d2.X) * r;
            for (var k = 0; k < 3; k++)
            {
                tan[indices[t + k]] += tu;
                bit[indices[t + k]] += tv;
            }
        }
        for (var v = 0; v < vertices.Length; v++)
        {
            var n = vertices[v].Normal;
            var t = tan[v] - n * Vector3.Dot(n, tan[v]);
            if (t.LengthSquared() < 1e-16f)
            {
                // No usable layout: any direction across the normal will do.
                t = Vector3.Cross(MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, n);
            }
            t = Vector3.Normalize(t);
            var w = Vector3.Dot(Vector3.Cross(n, t), -bit[v]) < 0f ? -1f : 1f;
            vertices[v] = vertices[v] with { Tangent = new Vector4(t, w) };
        }
    }

    private sealed class Builder(JsonElement root, byte[]? glb, string dir, float scale, bool keepClips)
    {
        private readonly Dictionary<int, byte[]> _buffers = new();
        private readonly List<ModelNode> _nodes = new();
        private readonly Dictionary<int, int> _nodeOf = new(); // glTF node -> our node
        private readonly List<ModelBone> _bones = new();
        private readonly Dictionary<int, int> _rigidBone = new(); // our node -> bone that carries rigid meshes on it
        private readonly List<ModelPrimitive> _primitives = new();
        private Matrix4x4[] _worldRest = [];
        private readonly List<ModelMaterial> _materials = new();
        private readonly Dictionary<int, int> _materialOf = new();
        private readonly List<ModelImage> _textures = new();
        private readonly Dictionary<int, int> _textureOf = new(); // glTF image -> our texture

        private static JsonElement Arr(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v : default;

        private static int Len(JsonElement arr) => arr.ValueKind == JsonValueKind.Array ? arr.GetArrayLength() : 0;

        private JsonElement Item(string list, int index)
        {
            var arr = Arr(root, list);
            if ((uint)index >= (uint)Len(arr)) throw new InvalidDataException($"{list}[{index}] does not exist");
            return arr[index];
        }

        public ModelFile Build()
        {
            if (root.TryGetProperty("asset", out var asset) && asset.TryGetProperty("version", out var ver) && ver.GetString() is { } v && !v.StartsWith('2'))
                throw new InvalidDataException($"glTF {v} is not supported; export glTF 2.0");
            if (root.TryGetProperty("extensionsRequired", out var required))
                foreach (var ext in required.EnumerateArray())
                    if (ext.GetString() is { } name && name != "KHR_texture_transform" && name != "KHR_materials_unlit")
                        throw new InvalidDataException($"the file requires the {name} extension, which Forge can't read (e.g. Draco or meshopt compression: export without it)");

            // 1. The node tree of the scene, parents before children.
            foreach (var r in SceneRoots()) AddNode(r, -1, 0);
            if (_nodes.Count > ModelFile.MaxNodes) throw new InvalidDataException($"{_nodes.Count} nodes; at most {ModelFile.MaxNodes}");

            // 2. Meshes, skinned or riding on their node.
            var worldRest = _worldRest = RestWorld();
            foreach (var (gltfNode, node) in _nodeOf.OrderBy(kv => kv.Value))
            {
                var n = Item("nodes", gltfNode);
                if (!n.TryGetProperty("mesh", out var meshIndex)) continue;
                var mesh = Item("meshes", meshIndex.GetInt32());
                int[]? skinBones = null;
                if (n.TryGetProperty("skin", out var skinIndex)) skinBones = SkinBones(skinIndex.GetInt32());
                var lod = LodOf(_nodes[node].Name);
                foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
                    AddPrimitive(prim, node, skinBones, lod);
            }
            if (_bones.Count > ModelFile.MaxBones) throw new InvalidDataException($"{_bones.Count} bones; at most {ModelFile.MaxBones}");
            if (_primitives.Count == 0) throw new InvalidDataException("no triangles in the scene");

            // 3. Clips.
            var clips = new List<ModelClip>();
            if (keepClips)
            {
                var anims = Arr(root, "animations");
                for (var i = 0; i < Len(anims); i++)
                    if (ReadClip(anims[i], i) is { } clip) clips.Add(clip);
            }

            // Bounds of the rest pose, through the skinning so they match what draws.
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var boneMatrices = _bones.Select(b => b.InverseBind * worldRest[b.Node]).ToArray();
            var nearest = _primitives.Min(p => p.Lod);
            foreach (var p in _primitives.Where(p => p.Lod == nearest))
            foreach (var vert in p.Vertices)
            {
                var pos = Vector3.Zero;
                for (var k = 0; k < 4; k++)
                    if (vert.Weight(k) > 0) pos += Vector3.Transform(vert.Position, boneMatrices[vert.Bone(k)]) * (vert.Weight(k) / 255f);
                min = Vector3.Min(min, pos);
                max = Vector3.Max(max, pos);
            }
            return new ModelFile
            {
                Nodes = _nodes, Bones = _bones, Materials = _materials, Textures = _textures, Primitives = _primitives, Clips = clips,
                BoundsMin = min, BoundsMax = max,
            };
        }

        private IEnumerable<int> SceneRoots()
        {
            var scenes = Arr(root, "scenes");
            if (Len(scenes) > 0)
            {
                var index = root.TryGetProperty("scene", out var s) ? s.GetInt32() : 0;
                if ((uint)index >= (uint)Len(scenes)) throw new InvalidDataException($"scene {index} does not exist");
                return Arr(scenes[index], "nodes") is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Select(e => e.GetInt32()).ToList() : [];
            }
            // No scenes: every node nobody claims as a child is a root.
            var nodes = Arr(root, "nodes");
            var children = new HashSet<int>();
            for (var i = 0; i < Len(nodes); i++)
                if (Arr(nodes[i], "children") is { ValueKind: JsonValueKind.Array } c)
                    foreach (var x in c.EnumerateArray()) children.Add(x.GetInt32());
            return Enumerable.Range(0, Len(nodes)).Where(i => !children.Contains(i)).ToList();
        }

        private void AddNode(int gltfNode, int parent, int depth)
        {
            if (depth > 512) throw new InvalidDataException("the node tree is too deep (a loop?)");
            if (_nodeOf.ContainsKey(gltfNode)) throw new InvalidDataException($"node {gltfNode} appears twice in the tree");
            var n = Item("nodes", gltfNode);
            Vector3 t = Vector3.Zero, s = Vector3.One;
            var r = Quaternion.Identity;
            if (n.TryGetProperty("matrix", out var matrix))
            {
                if (!Matrix4x4.Decompose(ReadMatrix(matrix), out s, out r, out t)) (s, r) = (Vector3.One, Quaternion.Identity);
            }
            else
            {
                if (n.TryGetProperty("translation", out var tr)) t = V3(tr);
                if (n.TryGetProperty("rotation", out var ro)) r = Quaternion.Normalize(new Quaternion(F(ro[0]), F(ro[1]), F(ro[2]), F(ro[3])));
                if (n.TryGetProperty("scale", out var sc)) s = V3(sc);
            }
            var index = _nodes.Count;
            _nodeOf[gltfNode] = index;
            var name = n.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
            _nodes.Add(new ModelNode(name.Length > 0 ? name : $"node{gltfNode}", parent, Point(t), Rotation(r), s));
            if (Arr(n, "children") is { ValueKind: JsonValueKind.Array } children)
                foreach (var c in children.EnumerateArray()) AddNode(c.GetInt32(), index, depth + 1);
        }

        private Matrix4x4[] RestWorld()
        {
            var world = new Matrix4x4[_nodes.Count];
            for (var i = 0; i < world.Length; i++)
            {
                var n = _nodes[i];
                var local = Matrix4x4.CreateScale(n.Scale) * Matrix4x4.CreateFromQuaternion(n.Rotation) * Matrix4x4.CreateTranslation(n.Translation);
                world[i] = n.Parent >= 0 ? local * world[n.Parent] : local;
            }
            return world;
        }

        // ---- Space: glTF is right-handed; mirroring x makes it left-handed and keeps +z forward and +y up.

        private Vector3 Point(Vector3 p) => new(-p.X * scale, p.Y * scale, p.Z * scale);
        private static Vector3 Direction(Vector3 d) => new(-d.X, d.Y, d.Z);
        private static Quaternion Rotation(Quaternion q) => new(q.X, -q.Y, -q.Z, q.W);

        /// <summary>glTF stores column-major matrices for column vectors; read in order they are System.Numerics' row-vector form.</summary>
        private static Matrix4x4 ReadMatrix(JsonElement m)
        {
            var f = m.EnumerateArray().Select(F).ToArray();
            if (f.Length != 16) throw new InvalidDataException("a matrix needs 16 numbers");
            return new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
        }

        /// <summary>A matrix in the mirrored, scaled space: S·M·S with S = diag(-1, 1, 1), translation scaled.</summary>
        private Matrix4x4 Mirror(Matrix4x4 m)
        {
            m.M12 = -m.M12; m.M13 = -m.M13; m.M21 = -m.M21; m.M31 = -m.M31;
            m.M41 = -m.M41 * scale; m.M42 *= scale; m.M43 *= scale;
            m.M14 = -m.M14;
            return m;
        }

        private static float F(JsonElement e) => e.GetSingle();
        private static Vector3 V3(JsonElement e) => new(F(e[0]), F(e[1]), F(e[2]));

        // ---- Skins and bones.

        private readonly Dictionary<int, int[]> _skins = new();

        /// <summary>Bone indices for each joint of a skin.</summary>
        private int[] SkinBones(int skinIndex)
        {
            if (_skins.TryGetValue(skinIndex, out var known)) return known;
            var skin = Item("skins", skinIndex);
            var joints = skin.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray();
            Matrix4x4[]? inverse = null;
            if (skin.TryGetProperty("inverseBindMatrices", out var ibm))
            {
                var floats = ReadFloats(ibm.GetInt32(), out var width);
                if (width != 16 || floats.Length < joints.Length * 16) throw new InvalidDataException($"skin {skinIndex} has too few inverse bind matrices");
                inverse = new Matrix4x4[joints.Length];
                for (var i = 0; i < joints.Length; i++)
                {
                    var f = floats.AsSpan(i * 16, 16);
                    inverse[i] = Mirror(new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]));
                }
            }
            var bones = new int[joints.Length];
            for (var i = 0; i < joints.Length; i++)
            {
                if (!_nodeOf.TryGetValue(joints[i], out var node)) throw new InvalidDataException($"skin {skinIndex} uses node {joints[i]}, which is not in the scene");
                bones[i] = _bones.Count;
                _bones.Add(new ModelBone(node, inverse?[i] ?? Matrix4x4.Identity));
            }
            return _skins[skinIndex] = bones;
        }

        private int RigidBone(int node)
        {
            if (_rigidBone.TryGetValue(node, out var b)) return b;
            _bones.Add(new ModelBone(node, Matrix4x4.Identity));
            return _rigidBone[node] = _bones.Count - 1;
        }

        // ---- Primitives.

        /// <summary>Meshes on nodes named "..._lod1", "..._LOD2" are simpler copies for far away.</summary>
        private static int LodOf(string name)
        {
            var i = name.LastIndexOf("_lod", StringComparison.OrdinalIgnoreCase);
            return i >= 0 && int.TryParse(name.AsSpan(i + 4), out var lod) && lod is > 0 and < 8 ? lod : 0;
        }

        private void AddPrimitive(JsonElement prim, int node, int[]? skinBones, int lod)
        {
            var mode = prim.TryGetProperty("mode", out var m) ? m.GetInt32() : 4;
            if (mode is not (4 or 5 or 6)) return; // points and lines have no surface to draw
            var attrs = prim.GetProperty("attributes");
            var positions = ReadVec(attrs, "POSITION", 3) ?? throw new InvalidDataException("a primitive has no POSITION");
            var count = positions.Length / 3;
            var normals = ReadVec(attrs, "NORMAL", 3);
            var uvs = ReadVec(attrs, "TEXCOORD_0", 2);
            var tangents = normals is null ? null : ReadVec(attrs, "TANGENT", 4);
            var colors = ReadColors(attrs, count);
            var (material, factor, uvTransform) = Material(prim);

            uint[] indices;
            if (prim.TryGetProperty("indices", out var idx))
                indices = ReadFloats(idx.GetInt32(), out _).Select(f => (uint)f).ToArray();
            else
                indices = Enumerable.Range(0, count).Select(i => (uint)i).ToArray();
            indices = Triangles(indices, mode);
            foreach (var i in indices)
                if (i >= count) throw new InvalidDataException($"index {i} but only {count} vertices");

            // Bones and weights: up to 8 influences come in, the 4 strongest stay.
            var bones = new uint[count];
            var weights = new uint[count];
            if (skinBones is not null && attrs.TryGetProperty("JOINTS_0", out _) && attrs.TryGetProperty("WEIGHTS_0", out _))
            {
                var j0 = ReadVec(attrs, "JOINTS_0", 4, normalized: false)!;
                var w0 = ReadVec(attrs, "WEIGHTS_0", 4)!;
                var j1 = ReadVec(attrs, "JOINTS_1", 4, normalized: false);
                var w1 = ReadVec(attrs, "WEIGHTS_1", 4);
                Span<(float W, int B)> influences = stackalloc (float, int)[8];
                for (var v = 0; v < count; v++)
                {
                    var n = 0;
                    for (var k = 0; k < 4; k++) influences[n++] = (w0[v * 4 + k], Joint(skinBones, j0[v * 4 + k]));
                    if (j1 is not null && w1 is not null)
                        for (var k = 0; k < 4; k++) influences[n++] = (w1[v * 4 + k], Joint(skinBones, j1[v * 4 + k]));
                    (bones[v], weights[v]) = GltfReader.PackInfluences(influences[..n]);
                }
            }
            else
            {
                // A rigid part: every vertex follows its node. A skinned mesh without weights follows its first joint.
                var bone = skinBones is { Length: > 0 } ? skinBones[0] : RigidBone(node);
                for (var v = 0; v < count; v++) (bones[v], weights[v]) = ((uint)bone, 255u);
            }

            var vertices = new ModelVertex[count];
            for (var v = 0; v < count; v++)
            {
                var uv = uvs is null ? Vector2.Zero : Vector2.Transform(new Vector2(uvs[v * 2], uvs[v * 2 + 1]), uvTransform);
                var color = factor;
                if (colors is not null) color *= colors[v];
                // Mirroring flips the tangent basis's handedness, so w changes sign along with x.
                var tangent = tangents is null ? new Vector4(1, 0, 0, 1)
                    : new Vector4(Direction(new Vector3(tangents[v * 4], tangents[v * 4 + 1], tangents[v * 4 + 2])), tangents[v * 4 + 3] < 0 ? 1f : -1f);
                vertices[v] = new ModelVertex(
                    Point(new Vector3(positions[v * 3], positions[v * 3 + 1], positions[v * 3 + 2])),
                    normals is null ? Vector3.UnitY : SafeNormal(Direction(new Vector3(normals[v * 3], normals[v * 3 + 1], normals[v * 3 + 2]))),
                    tangent, uv, Rose.Geometry.MeshBuilder.Pack(ToSrgb(color)), bones[v], weights[v]);
            }
            // Mirroring keeps what the eye sees, so glTF's front faces still look counter-clockwise; the engine
            // draws faces that look clockwise, so each triangle is reversed.
            for (var t = 0; t < indices.Length; t += 3) (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);
            if (normals is null) (vertices, indices) = FlatNormals(vertices, indices);
            if (tangents is null && uvs is not null) GltfReader.ComputeTangents(vertices, indices);
            // glTF: a rigid part whose node mirrors it (a negative scale) has its front faces wound the other way.
            if (skinBones is not { Length: > 0 } && _worldRest[node].GetDeterminant() < 0)
                for (var t = 0; t < indices.Length; t += 3) (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);
            _primitives.Add(new ModelPrimitive(vertices, indices, material, lod));
        }

        private static int Joint(int[] skinBones, float joint)
        {
            var j = (int)joint;
            if ((uint)j >= (uint)skinBones.Length) throw new InvalidDataException($"a vertex uses joint {j} of a skin with {skinBones.Length}");
            return skinBones[j];
        }

        private static Vector3 SafeNormal(Vector3 n)
        {
            var l = n.Length();
            return l > 1e-12f ? n / l : Vector3.UnitY;
        }

        private static (ModelVertex[], uint[]) FlatNormals(ModelVertex[] vertices, uint[] indices)
        {
            // glTF: no normals means flat shading. Each triangle gets its own corners.
            var outV = new ModelVertex[indices.Length];
            var outI = new uint[indices.Length];
            for (var t = 0; t < indices.Length; t += 3)
            {
                var a = vertices[indices[t]];
                var b = vertices[indices[t + 1]];
                var c = vertices[indices[t + 2]];
                // Clockwise front faces in a left-handed space: the front normal is (b - a) x (c - a).
                var n = SafeNormal(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
                outV[t] = a with { Normal = n };
                outV[t + 1] = b with { Normal = n };
                outV[t + 2] = c with { Normal = n };
                (outI[t], outI[t + 1], outI[t + 2]) = ((uint)t, (uint)t + 1, (uint)t + 2);
            }
            return (outV, outI);
        }

        private static uint[] Triangles(uint[] i, int mode)
        {
            if (mode == 4) return i.Length % 3 == 0 ? i : i[..(i.Length - i.Length % 3)];
            var list = new List<uint>();
            for (var k = 2; k < i.Length; k++)
            {
                if (mode == 5) // strip: every other triangle is wound the other way
                {
                    if (k % 2 == 0) list.AddRange([i[k - 2], i[k - 1], i[k]]);
                    else list.AddRange([i[k - 1], i[k - 2], i[k]]);
                }
                else list.AddRange([i[0], i[k - 1], i[k]]); // fan
            }
            return list.ToArray();
        }

        // ---- Colour.

        private static float ToSrgb(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;

        /// <summary>glTF colour factors and vertex colours are linear; the engine's vertex colours are what the screen shows.</summary>
        private static Vector4 ToSrgb(Vector4 c) => new(ToSrgb(Math.Clamp(c.X, 0, 1)), ToSrgb(Math.Clamp(c.Y, 0, 1)), ToSrgb(Math.Clamp(c.Z, 0, 1)), Math.Clamp(c.W, 0, 1));

        private Vector4[]? ReadColors(JsonElement attrs, int count)
        {
            if (!attrs.TryGetProperty("COLOR_0", out var acc)) return null;
            var f = ReadFloats(acc.GetInt32(), out var width);
            if (width is not (3 or 4) || f.Length < count * width) throw new InvalidDataException("COLOR_0 must be VEC3 or VEC4");
            var colors = new Vector4[count];
            for (var v = 0; v < count; v++)
                colors[v] = new Vector4(f[v * width], f[v * width + 1], f[v * width + 2], width == 4 ? f[v * width + 3] : 1f);
            return colors;
        }

        // ---- Materials and textures.

        private (int Material, Vector4 Factor, Matrix3x2 UvTransform) Material(JsonElement prim)
        {
            var factor = Vector4.One;
            var uv = Matrix3x2.Identity;
            if (!prim.TryGetProperty("material", out var mi))
            {
                if (!_materialOf.TryGetValue(-1, out var plain))
                {
                    // glTF's default material is fully metallic; a plain matte surface is what anyone means by "no material".
                    _materials.Add(new ModelMaterial("default", -1, false, 0f) { Metallic = 0f, Roughness = 0.8f });
                    _materialOf[-1] = plain = _materials.Count - 1;
                }
                return (plain, factor, uv);
            }
            var index = mi.GetInt32();
            var mat = Item("materials", index);
            if (mat.TryGetProperty("pbrMetallicRoughness", out var pbr))
            {
                if (pbr.TryGetProperty("baseColorFactor", out var bcf)) factor = new Vector4(F(bcf[0]), F(bcf[1]), F(bcf[2]), F(bcf[3]));
                if (pbr.TryGetProperty("baseColorTexture", out var tex) && tex.TryGetProperty("extensions", out var ext)
                    && ext.TryGetProperty("KHR_texture_transform", out var tt))
                    uv = TextureTransform(tt);
            }
            if (_materialOf.TryGetValue(index, out var known)) return (known, factor, uv);
            // A map read from another UV set than TEXCOORD_0 is left out (occlusion often uses TEXCOORD_1).
            int Map(JsonElement owner, string name, out JsonElement info)
            {
                if (!owner.TryGetProperty(name, out info) || !info.TryGetProperty("index", out var ti)) return -1;
                if (info.TryGetProperty("texCoord", out var set) && set.GetInt32() != 0) return -1;
                return Texture(ti.GetInt32());
            }
            var hasPbr = mat.TryGetProperty("pbrMetallicRoughness", out pbr);
            var texture = hasPbr ? Map(pbr, "baseColorTexture", out _) : -1;
            var metalRough = hasPbr ? Map(pbr, "metallicRoughnessTexture", out _) : -1;
            var normal = Map(mat, "normalTexture", out var normalInfo);
            var occlusion = Map(mat, "occlusionTexture", out var occlusionInfo);
            var emissive = Map(mat, "emissiveTexture", out _);
            var alphaMode = mat.TryGetProperty("alphaMode", out var am) ? am.GetString() : "OPAQUE";
            var cutoff = alphaMode switch
            {
                "MASK" => mat.TryGetProperty("alphaCutoff", out var ac) ? F(ac) : 0.5f,
                _ => 0f,
            };
            var seeThrough = alphaMode == "BLEND" && factor.W < 1;
            if (alphaMode == "BLEND" && !seeThrough && texture >= 0)
            {
                // Exporters often say BLEND for what is solid all over, or only has holes. Drawn as such it is in the right order
                // with everything, and casts a shadow.
                var pixels = _textures[texture].Decode().Mips[0];
                for (var i = 3; i < pixels.Length && !seeThrough; i += 4)
                    if (pixels[i] == 0) cutoff = 0.5f;
                    else if (pixels[i] < 250) (seeThrough, cutoff) = (true, 0);
            }
            var doubleSided = mat.TryGetProperty("doubleSided", out var ds) && ds.GetBoolean();
            var name = mat.TryGetProperty("name", out var nm) ? nm.GetString() ?? $"material{index}" : $"material{index}";
            var emissiveFactor = mat.TryGetProperty("emissiveFactor", out var ef) ? V3(ef) : Vector3.Zero;
            if (mat.TryGetProperty("extensions", out var exts) && exts.TryGetProperty("KHR_materials_emissive_strength", out var es)
                && es.TryGetProperty("emissiveStrength", out var strength))
                emissiveFactor *= F(strength);
            _materials.Add(new ModelMaterial(name, texture, doubleSided, cutoff)
            {
                NormalTexture = normal,
                NormalScale = normal >= 0 && normalInfo.TryGetProperty("scale", out var ns) ? F(ns) : 1f,
                MetalRoughTexture = metalRough,
                Metallic = hasPbr && pbr.TryGetProperty("metallicFactor", out var mf) ? F(mf) : 1f,
                Roughness = hasPbr && pbr.TryGetProperty("roughnessFactor", out var rf) ? F(rf) : 1f,
                OcclusionTexture = occlusion,
                OcclusionStrength = occlusion >= 0 && occlusionInfo.TryGetProperty("strength", out var os) ? F(os) : 1f,
                EmissiveTexture = emissive,
                Emissive = emissiveFactor,
                SeeThrough = seeThrough,
                Opacity = seeThrough ? Math.Clamp(factor.W, 0, 1) : 1,
            });
            return (_materialOf[index] = _materials.Count - 1, factor, uv);
        }

        /// <summary>KHR_texture_transform: uv' = translate(offset) · rotate(rotation) · scale(scale) · uv.</summary>
        private static Matrix3x2 TextureTransform(JsonElement tt)
        {
            var offset = tt.TryGetProperty("offset", out var o) ? new Vector2(F(o[0]), F(o[1])) : Vector2.Zero;
            var rotation = tt.TryGetProperty("rotation", out var r) ? F(r) : 0f;
            var s = tt.TryGetProperty("scale", out var sc) ? new Vector2(F(sc[0]), F(sc[1])) : Vector2.One;
            var (sin, cos) = MathF.SinCos(rotation);
            // Row-vector form of the extension's matrix [cos sin; -sin cos] (column-vector).
            var rot = new Matrix3x2(cos, -sin, sin, cos, 0, 0);
            return Matrix3x2.CreateScale(s) * rot * Matrix3x2.CreateTranslation(offset);
        }

        private int Texture(int textureIndex)
        {
            var tex = Item("textures", textureIndex);
            if (!tex.TryGetProperty("source", out var src)) return -1; // e.g. a KTX2/WebP-only texture
            var image = src.GetInt32();
            if (_textureOf.TryGetValue(image, out var known)) return known;
            var img = Item("images", image);
            byte[] bytes;
            string label;
            if (img.TryGetProperty("bufferView", out var bv))
            {
                bytes = View(bv.GetInt32()).ToArray();
                label = $"image {image}";
            }
            else
            {
                var uri = img.GetProperty("uri").GetString() ?? throw new InvalidDataException($"image {image} has no uri");
                (bytes, label) = Uri(uri, $"image {image}");
            }
            // Kept compressed; decoded once here so a broken image fails the build, not the game.
            ModelImage decoded;
            if (Jpeg.IsJpeg(bytes))
            {
                var (w, h, _) = Jpeg.Decode(bytes, label);
                decoded = new ModelImage(ModelImageFormat.Jpeg, w, h, bytes);
            }
            else if (Png.IsPng(bytes))
            {
                var (w, h, _) = Png.Decode(bytes, label);
                decoded = new ModelImage(ModelImageFormat.Png, w, h, bytes);
            }
            else throw new InvalidDataException($"{label} is neither PNG nor JPEG (WebP and KTX2 are not read)");
            _textures.Add(decoded);
            return _textureOf[image] = _textures.Count - 1;
        }

        // ---- Buffers and accessors.

        private (byte[] Bytes, string Label) Uri(string uri, string what)
        {
            if (uri.StartsWith("data:", StringComparison.Ordinal))
            {
                var comma = uri.IndexOf(',');
                if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.Ordinal)) throw new InvalidDataException($"{what}: only base64 data URIs are supported");
                return (Convert.FromBase64String(uri[(comma + 1)..]), what);
            }
            var path = ResolveUri(dir, uri) ?? throw new InvalidDataException($"{what} points outside the model's folder: {uri}");
            if (!File.Exists(path)) throw new FileNotFoundException($"{what}: {uri} not found next to the model");
            return (File.ReadAllBytes(path), Path.GetFileName(path));
        }

        private byte[] Buffer(int index)
        {
            if (_buffers.TryGetValue(index, out var b)) return b;
            var buf = Item("buffers", index);
            if (buf.TryGetProperty("uri", out var uri)) b = Uri(uri.GetString()!, $"buffer {index}").Bytes;
            else b = glb ?? throw new InvalidDataException($"buffer {index} has no uri and the file has no GLB binary chunk");
            var declared = buf.GetProperty("byteLength").GetInt64();
            if (b.Length < declared) throw new InvalidDataException($"buffer {index} holds {b.Length} bytes, {declared} expected");
            return _buffers[index] = b;
        }

        private ReadOnlySpan<byte> View(int index) => View(index, out _);

        private ReadOnlySpan<byte> View(int index, out int stride)
        {
            var v = Item("bufferViews", index);
            var buffer = Buffer(v.GetProperty("buffer").GetInt32());
            var offset = v.TryGetProperty("byteOffset", out var o) ? o.GetInt64() : 0;
            var length = v.GetProperty("byteLength").GetInt64();
            stride = v.TryGetProperty("byteStride", out var s) ? s.GetInt32() : 0;
            if (offset < 0 || length < 0 || offset + length > buffer.Length) throw new InvalidDataException($"bufferView {index} runs past its buffer");
            return buffer.AsSpan((int)offset, (int)length);
        }

        private static int Width(string type) => type switch
        {
            "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT2" => 4, "MAT3" => 9, "MAT4" => 16,
            _ => throw new InvalidDataException($"unknown accessor type {type}"),
        };

        private float[]? ReadVec(JsonElement attrs, string name, int expectedWidth, bool normalized = true)
        {
            if (!attrs.TryGetProperty(name, out var acc)) return null;
            var f = ReadFloats(acc.GetInt32(), out var width, normalized);
            if (width != expectedWidth) throw new InvalidDataException($"{name} has {width} components, {expectedWidth} expected");
            return f;
        }

        /// <summary>
        /// An accessor as floats, honouring byte stride, the normalized flag and sparse substitution.
        /// Integer joints are read with <paramref name="normalized"/> false so they stay whole numbers.
        /// </summary>
        private float[] ReadFloats(int accessorIndex, out int width, bool normalized = true)
        {
            var acc = Item("accessors", accessorIndex);
            width = Width(acc.GetProperty("type").GetString()!);
            var count = acc.GetProperty("count").GetInt32();
            var component = acc.GetProperty("componentType").GetInt32();
            var isNormalized = normalized && acc.TryGetProperty("normalized", out var n) && n.GetBoolean();
            var size = ComponentSize(component);
            if (count < 0 || (long)count * width > 50_000_000) throw new InvalidDataException($"accessor {accessorIndex} is too large");
            var result = new float[count * width];
            if (acc.TryGetProperty("bufferView", out var bv))
            {
                var data = View(bv.GetInt32(), out var stride);
                var offset = acc.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
                var elementSize = size * width;
                if (width == 16 && size < 4) throw new InvalidDataException("byte or short matrices are not supported");
                var step = stride > 0 ? stride : elementSize;
                if (count > 0 && (long)offset + (long)(count - 1) * step + elementSize > data.Length)
                    throw new InvalidDataException($"accessor {accessorIndex} runs past its bufferView");
                for (var i = 0; i < count; i++)
                for (var c = 0; c < width; c++)
                    result[i * width + c] = Component(data, offset + i * step + c * size, component, isNormalized);
            }
            if (acc.TryGetProperty("sparse", out var sparse))
            {
                var sc = sparse.GetProperty("count").GetInt32();
                var si = sparse.GetProperty("indices");
                var sv = sparse.GetProperty("values");
                var iData = View(si.GetProperty("bufferView").GetInt32());
                var iOff = si.TryGetProperty("byteOffset", out var io) ? io.GetInt32() : 0;
                var iType = si.GetProperty("componentType").GetInt32();
                var vData = View(sv.GetProperty("bufferView").GetInt32());
                var vOff = sv.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0;
                var iSize = ComponentSize(iType);
                if ((long)iOff + (long)sc * iSize > iData.Length || (long)vOff + (long)sc * width * size > vData.Length)
                    throw new InvalidDataException($"accessor {accessorIndex} has sparse data past its bufferView");
                for (var k = 0; k < sc; k++)
                {
                    var target = (int)Component(iData, iOff + k * iSize, iType, false);
                    if ((uint)target >= (uint)count) throw new InvalidDataException($"accessor {accessorIndex} has a sparse index out of range");
                    for (var c = 0; c < width; c++)
                        result[target * width + c] = Component(vData, vOff + (k * width + c) * size, component, isNormalized);
                }
            }
            return result;
        }

        private static int ComponentSize(int type) => type switch
        {
            5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
            _ => throw new InvalidDataException($"unknown component type {type}"),
        };

        private static float Component(ReadOnlySpan<byte> d, int at, int type, bool normalized) => type switch
        {
            5120 => normalized ? Math.Max((sbyte)d[at] / 127f, -1f) : (sbyte)d[at],
            5121 => normalized ? d[at] / 255f : d[at],
            5122 => normalized ? Math.Max(BitConverter.ToInt16(d.Slice(at, 2)) / 32767f, -1f) : BitConverter.ToInt16(d.Slice(at, 2)),
            5123 => normalized ? BitConverter.ToUInt16(d.Slice(at, 2)) / 65535f : BitConverter.ToUInt16(d.Slice(at, 2)),
            5125 => BitConverter.ToUInt32(d.Slice(at, 4)),
            5126 => BitConverter.ToSingle(d.Slice(at, 4)),
            _ => throw new InvalidDataException($"unknown component type {type}"),
        };

        // ---- Animation.

        private ModelClip? ReadClip(JsonElement anim, int index)
        {
            var name = anim.TryGetProperty("name", out var nm) && nm.GetString() is { Length: > 0 } s ? s : $"clip{index}";
            var samplers = anim.GetProperty("samplers");
            var channels = new List<ModelChannel>();
            var duration = 0f;
            foreach (var ch in anim.GetProperty("channels").EnumerateArray())
            {
                var target = ch.GetProperty("target");
                if (!target.TryGetProperty("node", out var nodeEl) || !_nodeOf.TryGetValue(nodeEl.GetInt32(), out var node)) continue;
                var path = target.GetProperty("path").GetString() switch
                {
                    "translation" => ModelChannelPath.Translation,
                    "rotation" => ModelChannelPath.Rotation,
                    "scale" => ModelChannelPath.Scale,
                    _ => (ModelChannelPath?)null, // morph weights and pointers are not played
                };
                if (path is null) continue;
                var sampler = samplers[ch.GetProperty("sampler").GetInt32()];
                var interp = sampler.TryGetProperty("interpolation", out var ip) ? ip.GetString() : "LINEAR";
                var times = ReadFloats(sampler.GetProperty("input").GetInt32(), out _);
                var raw = ReadFloats(sampler.GetProperty("output").GetInt32(), out var width);
                var expected = path == ModelChannelPath.Rotation ? 4 : 3;
                if (width != expected) throw new InvalidDataException($"clip '{name}': a {path} channel has {width} components");
                var keys = times.Length;
                if (keys == 0) continue;
                var values = new float[keys * expected];
                var cubic = interp == "CUBICSPLINE";
                if (raw.Length < keys * expected * (cubic ? 3 : 1)) throw new InvalidDataException($"clip '{name}' has fewer values than keys");
                for (var k = 0; k < keys; k++)
                {
                    // Cubic keys are (in-tangent, value, out-tangent): keep the value and play it linearly.
                    var src = (cubic ? k * 3 + 1 : k) * expected;
                    switch (path)
                    {
                        case ModelChannelPath.Translation:
                            var p = Point(new Vector3(raw[src], raw[src + 1], raw[src + 2]));
                            (values[k * 3], values[k * 3 + 1], values[k * 3 + 2]) = (p.X, p.Y, p.Z);
                            break;
                        case ModelChannelPath.Scale:
                            (values[k * 3], values[k * 3 + 1], values[k * 3 + 2]) = (raw[src], raw[src + 1], raw[src + 2]);
                            break;
                        default:
                            var q = Quaternion.Normalize(new Quaternion(raw[src], raw[src + 1], raw[src + 2], raw[src + 3]));
                            if (k > 0) // keep neighbours on the same side, so blending never spins the long way round
                            {
                                var prev = new Quaternion(values[k * 4 - 4], values[k * 4 - 3], values[k * 4 - 2], values[k * 4 - 1]);
                                if (Quaternion.Dot(prev, Rotation(q)) < 0) q = -q;
                            }
                            q = Rotation(q);
                            (values[k * 4], values[k * 4 + 1], values[k * 4 + 2], values[k * 4 + 3]) = (q.X, q.Y, q.Z, q.W);
                            break;
                    }
                }
                for (var k = 1; k < keys; k++)
                    if (!(times[k] >= times[k - 1])) throw new InvalidDataException($"clip '{name}' has key times out of order");
                duration = Math.Max(duration, times[^1]);
                channels.Add(new ModelChannel(node, path.Value, interp == "STEP" ? ModelInterpolation.Step : ModelInterpolation.Linear, times, values));
            }
            return channels.Count == 0 ? null : new ModelClip(name, duration, channels.ToArray());
        }
    }
}
