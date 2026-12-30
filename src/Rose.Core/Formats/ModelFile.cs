using System.Numerics;
using System.Runtime.InteropServices;

namespace Rose.Formats;

/// <summary>
/// One model vertex, 60 bytes. Keep in sync with the vertex attributes in ModelRenderer and model.vert.hlsl.
/// Every vertex is skinned: a rigid part simply has one bone at weight 255. <paramref name="Tangent"/> runs along
/// the texture's u; its w (+1 or -1) says which way v runs: bitangent = cross(normal, tangent.xyz) * w.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ModelVertex(Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 Uv, uint Color, uint Bones, uint Weights)
{
    /// <summary>Four bone indices, one per byte, the first in the low byte.</summary>
    public int Bone(int i) => (int)(Bones >> (8 * i)) & 0xFF;
    /// <summary>Four weights, one per byte (0..255, summing to 255).</summary>
    public int Weight(int i) => (int)(Weights >> (8 * i)) & 0xFF;
}

/// <summary>A node of the model's tree, in the pose it rests in. Parents always come before their children.</summary>
public sealed record ModelNode(string Name, int Parent, Vector3 Translation, Quaternion Rotation, Vector3 Scale);

/// <summary>
/// An entry of the skinning palette: vertices are bound to bones, a bone follows a node.
/// <paramref name="InverseBind"/> takes a vertex from the model's space into the node's space at bind time.
/// </summary>
public readonly record struct ModelBone(int Node, Matrix4x4 InverseBind);

/// <summary>
/// How a surface is drawn. The base colour factor is already baked into the vertex colours. Texture fields index
/// <see cref="ModelFile.Textures"/> (-1 for none). The toon look uses only the base colour; the realistic look uses
/// everything (glTF's metal/roughness model).
/// </summary>
/// <param name="Texture">Base colour texture (sRGB).</param>
/// <param name="AlphaCutoff">Pixels whose texture alpha is below this are not drawn (0 = opaque).</param>
public sealed record ModelMaterial(string Name, int Texture, bool DoubleSided, float AlphaCutoff)
{
    /// <summary>Tangent-space normal map (linear, +y up as in glTF).</summary>
    public int NormalTexture { get; init; } = -1;
    public float NormalScale { get; init; } = 1f;
    /// <summary>glTF metal/roughness texture: roughness in green, metalness in blue, multiplied by the factors.</summary>
    public int MetalRoughTexture { get; init; } = -1;
    public float Metallic { get; init; } = 1f;
    public float Roughness { get; init; } = 1f;
    /// <summary>Ambient occlusion in red.</summary>
    public int OcclusionTexture { get; init; } = -1;
    public float OcclusionStrength { get; init; } = 1f;
    /// <summary>Light the surface gives off itself (sRGB texture times the linear factor).</summary>
    public int EmissiveTexture { get; init; } = -1;
    public Vector3 Emissive { get; init; }
    /// <summary>What is behind shows through: as much as the texture's alpha times <see cref="Opacity"/> leaves.</summary>
    public bool SeeThrough { get; init; }
    public float Opacity { get; init; } = 1f;

    /// <summary>Does texture <paramref name="index"/> hold colours (sampled as sRGB) rather than data?</summary>
    public bool IsColor(int index) => index >= 0 && (index == Texture || index == EmissiveTexture);
}

/// <summary>
/// Triangles that share a material. Indices are clockwise seen from the front, like all engine meshes.
/// <paramref name="Lod"/> is the level of detail it belongs to: 0 is the full model; a model may carry simpler
/// copies (1, 2, ...) for far away, and the renderer draws one level per instance.
/// </summary>
public sealed record ModelPrimitive(ModelVertex[] Vertices, uint[] Indices, int Material, int Lod = 0);

public enum ModelImageFormat : byte { Png = 1, Jpeg = 2, Rgba8 = 3 }

/// <summary>
/// A texture as stored: still compressed (PNG or JPEG, decoded when the model loads) or raw RGBA8.
/// Identical images in different models have identical bytes, so a renderer can share them.
/// </summary>
public sealed record ModelImage(ModelImageFormat Format, int Width, int Height, byte[] Bytes)
{
    public static ModelImage FromRgba(int width, int height, byte[] rgba) => new(ModelImageFormat.Rgba8, width, height, rgba);

    /// <summary>The image as RGBA8 with its full mip chain (straight alpha).</summary>
    public TextureFile Decode(string nameForErrors = "texture")
    {
        var (w, h, rgba) = Format switch
        {
            ModelImageFormat.Png => Png.Decode(Bytes, nameForErrors),
            ModelImageFormat.Jpeg => Jpeg.Decode(Bytes, nameForErrors),
            ModelImageFormat.Rgba8 => (Width, Height, Bytes),
            _ => throw new InvalidDataException($"{nameForErrors}: unknown image format {Format}"),
        };
        if (w != Width || h != Height) throw new InvalidDataException($"{nameForErrors}: {w}x{h}, but the model says {Width}x{Height}");
        if (rgba.Length != w * h * 4) throw new InvalidDataException($"{nameForErrors}: {rgba.Length} bytes for {w}x{h}");
        return new TextureFile { Format = TexturePixelFormat.Rgba8Straight, Width = w, Height = h, Mips = Png.Mips(w, h, rgba) };
    }
}

public enum ModelChannelPath : byte { Translation = 0, Rotation = 1, Scale = 2 }
public enum ModelInterpolation : byte { Linear = 0, Step = 1 }

/// <summary>Keyframes for one property of one node. Values hold 3 floats per key (4 for rotations).</summary>
public sealed record ModelChannel(int Node, ModelChannelPath Path, ModelInterpolation Interpolation, float[] Times, float[] Values)
{
    public int Width => Path == ModelChannelPath.Rotation ? 4 : 3;
}

/// <summary>A named animation, e.g. "walk". Times are seconds.</summary>
public sealed record ModelClip(string Name, float Duration, ModelChannel[] Channels);

/// <summary>
/// Compiled 3D model (.rmodel), imported from glTF by Forge and already in engine space (left-handed, +y up,
/// +z forward, metres). Hand-written binary, little endian:
/// "RMDL" u32 version; nodes; bones; materials; textures; primitives; clips; f32x3 boundsMin, f32x3 boundsMax.
/// Each list is a u32 count then its items (see <see cref="Write"/>).
/// </summary>
public sealed class ModelFile
{
    public const uint Magic = 0x4C444D52; // "RMDL"
    public const uint Version = 4;
    /// <summary>Bone indices are bytes.</summary>
    public const int MaxBones = 256;
    public const int MaxNodes = 65535;

    public required IReadOnlyList<ModelNode> Nodes { get; init; }
    public required IReadOnlyList<ModelBone> Bones { get; init; }
    public required IReadOnlyList<ModelMaterial> Materials { get; init; }
    public required IReadOnlyList<ModelImage> Textures { get; init; }
    public required IReadOnlyList<ModelPrimitive> Primitives { get; init; }
    public required IReadOnlyList<ModelClip> Clips { get; init; }
    /// <summary>Box around the model in its rest pose.</summary>
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }

    /// <summary>Triangles in the full model (level of detail 0).</summary>
    public int TriangleCount => Primitives.Where(p => p.Lod == 0).Sum(p => p.Indices.Length / 3);
    /// <summary>How many levels of detail the model has (1 when it has only the full one).</summary>
    public int LodCount => Primitives.Count == 0 ? 0 : Primitives.Max(p => p.Lod) + 1;

    /// <summary>The node with this name, or -1.</summary>
    public int FindNode(string name)
    {
        for (var i = 0; i < Nodes.Count; i++)
            if (Nodes[i].Name == name) return i;
        return -1;
    }

    /// <summary>
    /// A clip made for another model with the same skeleton (say a shared animation library), with its channels
    /// pointed at this model's nodes by name. Channels for nodes this model lacks are dropped.
    /// </summary>
    public ModelClip Rebind(ModelClip clip, ModelFile from)
    {
        var channels = new List<ModelChannel>(clip.Channels.Length);
        foreach (var ch in clip.Channels)
        {
            var node = (uint)ch.Node < (uint)from.Nodes.Count ? FindNode(from.Nodes[ch.Node].Name) : -1;
            if (node >= 0) channels.Add(ch with { Node = node });
        }
        return new ModelClip(clip.Name, clip.Duration, channels.ToArray());
    }

    /// <summary>The clip with this name (case is ignored), or null.</summary>
    public ModelClip? FindClip(string name) => Clips.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Write(Stream stream)
    {
        Validate();
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Nodes.Count);
        foreach (var n in Nodes)
        {
            Str(w, n.Name);
            w.Write(n.Parent);
            V3(w, n.Translation);
            w.Write(n.Rotation.X); w.Write(n.Rotation.Y); w.Write(n.Rotation.Z); w.Write(n.Rotation.W);
            V3(w, n.Scale);
        }
        w.Write((uint)Bones.Count);
        foreach (var b in Bones)
        {
            w.Write((uint)b.Node);
            var m = b.InverseBind;
            foreach (var f in new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 }) w.Write(f);
        }
        w.Write((uint)Materials.Count);
        foreach (var m in Materials)
        {
            Str(w, m.Name);
            w.Write(m.Texture);
            w.Write((byte)(m.DoubleSided ? 1 : 0));
            w.Write(m.AlphaCutoff);
            w.Write(m.NormalTexture); w.Write(m.NormalScale);
            w.Write(m.MetalRoughTexture); w.Write(m.Metallic); w.Write(m.Roughness);
            w.Write(m.OcclusionTexture); w.Write(m.OcclusionStrength);
            w.Write(m.EmissiveTexture); V3(w, m.Emissive);
            w.Write((byte)(m.SeeThrough ? 1 : 0)); w.Write(m.Opacity);
        }
        w.Write((uint)Textures.Count);
        foreach (var t in Textures)
        {
            w.Write((byte)t.Format);
            w.Write((uint)t.Width);
            w.Write((uint)t.Height);
            w.Write((uint)t.Bytes.Length);
            w.Write(t.Bytes);
        }
        w.Write((uint)Primitives.Count);
        foreach (var p in Primitives)
        {
            w.Write(p.Material);
            w.Write((byte)p.Lod);
            w.Write((uint)p.Vertices.Length);
            w.Write(MemoryMarshal.AsBytes(p.Vertices.AsSpan()));
            w.Write((uint)p.Indices.Length);
            w.Write(MemoryMarshal.AsBytes(p.Indices.AsSpan()));
        }
        w.Write((uint)Clips.Count);
        foreach (var c in Clips)
        {
            Str(w, c.Name);
            w.Write(c.Duration);
            w.Write((uint)c.Channels.Length);
            foreach (var ch in c.Channels)
            {
                w.Write((uint)ch.Node);
                w.Write((byte)ch.Path);
                w.Write((byte)ch.Interpolation);
                w.Write((uint)ch.Times.Length);
                foreach (var t in ch.Times) w.Write(t);
                foreach (var v in ch.Values) w.Write(v);
            }
        }
        V3(w, BoundsMin);
        V3(w, BoundsMax);
    }

    /// <summary>Checks everything a reader or the GPU relies on: indices in range, parents first, key counts.</summary>
    public void Validate()
    {
        if (Nodes.Count > MaxNodes) throw new InvalidDataException($"{Nodes.Count} nodes; at most {MaxNodes}");
        if (Bones.Count > MaxBones) throw new InvalidDataException($"{Bones.Count} bones; at most {MaxBones}");
        for (var i = 0; i < Nodes.Count; i++)
            if (Nodes[i].Parent < -1 || Nodes[i].Parent >= i) throw new InvalidDataException($"Node {i} has parent {Nodes[i].Parent}; parents must come first");
        foreach (var b in Bones)
            if ((uint)b.Node >= (uint)Nodes.Count) throw new InvalidDataException($"A bone follows node {b.Node} of {Nodes.Count}");
        foreach (var m in Materials)
            foreach (var t in new[] { m.Texture, m.NormalTexture, m.MetalRoughTexture, m.OcclusionTexture, m.EmissiveTexture })
                if (t < -1 || t >= Textures.Count) throw new InvalidDataException($"Material '{m.Name}' uses texture {t} of {Textures.Count}");
        foreach (var p in Primitives)
        {
            if ((uint)p.Material >= (uint)Materials.Count) throw new InvalidDataException($"A primitive uses material {p.Material} of {Materials.Count}");
            if (p.Vertices.Length == 0 || p.Indices.Length == 0 || p.Indices.Length % 3 != 0) throw new InvalidDataException("A primitive needs vertices and whole triangles");
            foreach (var i in p.Indices)
                if (i >= p.Vertices.Length) throw new InvalidDataException($"Index {i} but only {p.Vertices.Length} vertices");
            foreach (var v in p.Vertices)
                for (var k = 0; k < 4; k++)
                    if (v.Weight(k) > 0 && v.Bone(k) >= Bones.Count) throw new InvalidDataException($"A vertex uses bone {v.Bone(k)} of {Bones.Count}");
        }
        foreach (var c in Clips)
        foreach (var ch in c.Channels)
        {
            if ((uint)ch.Node >= (uint)Nodes.Count) throw new InvalidDataException($"Clip '{c.Name}' animates node {ch.Node} of {Nodes.Count}");
            if (ch.Times.Length == 0 || ch.Values.Length != ch.Times.Length * ch.Width) throw new InvalidDataException($"Clip '{c.Name}' has a channel with {ch.Times.Length} keys and {ch.Values.Length} values");
            for (var k = 1; k < ch.Times.Length; k++)
                if (!(ch.Times[k] >= ch.Times[k - 1])) throw new InvalidDataException($"Clip '{c.Name}' has key times out of order");
        }
    }

    public static ModelFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RMDL file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RMDL version {version} unsupported (want {Version})");

        var nodes = new ModelNode[Count(ref r, 4 + 4 + 40)];
        for (var i = 0; i < nodes.Length; i++)
            nodes[i] = new ModelNode(r.Utf8(), (int)r.U32(), V3(ref r), new Quaternion(r.F32(), r.F32(), r.F32(), r.F32()), V3(ref r));
        var bones = new ModelBone[Count(ref r, 68)];
        for (var i = 0; i < bones.Length; i++)
        {
            var node = (int)r.U32();
            var m = new Matrix4x4(r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(),
                r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32());
            bones[i] = new ModelBone(node, m);
        }
        var materials = new ModelMaterial[Count(ref r, 13 + 53)];
        for (var i = 0; i < materials.Length; i++)
            materials[i] = new ModelMaterial(r.Utf8(), (int)r.U32(), r.U8() != 0, r.F32())
            {
                NormalTexture = (int)r.U32(), NormalScale = r.F32(),
                MetalRoughTexture = (int)r.U32(), Metallic = r.F32(), Roughness = r.F32(),
                OcclusionTexture = (int)r.U32(), OcclusionStrength = r.F32(),
                EmissiveTexture = (int)r.U32(), Emissive = V3(ref r),
                SeeThrough = r.U8() != 0, Opacity = r.F32(),
            };
        var textures = new ModelImage[Count(ref r, 13)];
        for (var i = 0; i < textures.Length; i++)
        {
            var format = (ModelImageFormat)r.U8();
            if (format is < ModelImageFormat.Png or > ModelImageFormat.Rgba8) throw new InvalidDataException($"Unknown image format {(byte)format}");
            var width = (int)r.U32();
            var height = (int)r.U32();
            if (width <= 0 || height <= 0 || width > TextureFile.MaxDimension || height > TextureFile.MaxDimension) throw new InvalidDataException($"Bad texture size {width}x{height}");
            textures[i] = new ModelImage(format, width, height, r.Bytes(r.Length()).ToArray());
        }
        var primitives = new ModelPrimitive[Count(ref r, 13)];
        var vertexSize = Marshal.SizeOf<ModelVertex>();
        for (var i = 0; i < primitives.Length; i++)
        {
            var material = (int)r.U32();
            var lod = r.U8();
            var vertexCount = Count(ref r, vertexSize);
            var vertices = MemoryMarshal.Cast<byte, ModelVertex>(r.Bytes(vertexCount * vertexSize)).ToArray();
            var indexCount = Count(ref r, 4);
            var indices = MemoryMarshal.Cast<byte, uint>(r.Bytes(indexCount * 4)).ToArray();
            primitives[i] = new ModelPrimitive(vertices, indices, material, lod);
        }
        var clips = new ModelClip[Count(ref r, 12)];
        for (var i = 0; i < clips.Length; i++)
        {
            var name = r.Utf8();
            var duration = r.F32();
            var channels = new ModelChannel[Count(ref r, 10)];
            for (var c = 0; c < channels.Length; c++)
            {
                var node = (int)r.U32();
                var path = (ModelChannelPath)r.U8();
                var interpolation = (ModelInterpolation)r.U8();
                if (path > ModelChannelPath.Scale || interpolation > ModelInterpolation.Step) throw new InvalidDataException("Unknown channel kind");
                var keys = Count(ref r, 4);
                var times = new float[keys];
                for (var k = 0; k < keys; k++) times[k] = r.F32();
                var width = path == ModelChannelPath.Rotation ? 4 : 3;
                if ((long)keys * width * 4 > r.Remaining) throw new InvalidDataException("Unexpected end of file");
                var values = new float[keys * width];
                for (var k = 0; k < values.Length; k++) values[k] = r.F32();
                channels[c] = new ModelChannel(node, path, interpolation, times, values);
            }
            clips[i] = new ModelClip(name, duration, channels);
        }
        var file = new ModelFile
        {
            Nodes = nodes, Bones = bones, Materials = materials, Textures = textures, Primitives = primitives, Clips = clips,
            BoundsMin = V3(ref r), BoundsMax = V3(ref r),
        };
        file.Validate();
        return file;
    }

    /// <summary>A count whose items, at least <paramref name="minItemBytes"/> each, must fit in what is left.</summary>
    private static int Count(ref SpanReader r, int minItemBytes)
    {
        var n = r.U32();
        if ((long)n * minItemBytes > r.Remaining) throw new InvalidDataException($"Count {n} runs past the end of the file");
        return (int)n;
    }

    private static Vector3 V3(ref SpanReader r) => new(r.F32(), r.F32(), r.F32());

    private static void V3(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X); w.Write(v.Y); w.Write(v.Z);
    }

    private static void Str(BinaryWriter w, string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        w.Write((uint)bytes.Length);
        w.Write(bytes);
    }
}
