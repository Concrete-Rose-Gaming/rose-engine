using System.Numerics;
using System.Runtime.InteropServices;

namespace Rose.Formats;

/// <summary>
/// One model vertex, 44 bytes. Keep in sync with the vertex attributes in ModelRenderer and model.vert.hlsl.
/// Every vertex is skinned: a rigid part simply has one bone at weight 255.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct ModelVertex(Vector3 Position, Vector3 Normal, Vector2 Uv, uint Color, uint Bones, uint Weights)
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

/// <summary>How a surface is drawn. Colours are already baked into the vertices.</summary>
/// <param name="Texture">Index into <see cref="ModelFile.Textures"/>, or -1 for none.</param>
/// <param name="AlphaCutoff">Pixels whose texture alpha is below this are not drawn (0 = opaque).</param>
public sealed record ModelMaterial(string Name, int Texture, bool DoubleSided, float AlphaCutoff);

/// <summary>Triangles that share a material. Indices are clockwise seen from the front, like all engine meshes.</summary>
public sealed record ModelPrimitive(ModelVertex[] Vertices, uint[] Indices, int Material);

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
    public const uint Version = 1;
    /// <summary>Bone indices are bytes.</summary>
    public const int MaxBones = 256;
    public const int MaxNodes = 65535;

    public required IReadOnlyList<ModelNode> Nodes { get; init; }
    public required IReadOnlyList<ModelBone> Bones { get; init; }
    public required IReadOnlyList<ModelMaterial> Materials { get; init; }
    public required IReadOnlyList<TextureFile> Textures { get; init; }
    public required IReadOnlyList<ModelPrimitive> Primitives { get; init; }
    public required IReadOnlyList<ModelClip> Clips { get; init; }
    /// <summary>Box around the model in its rest pose.</summary>
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }

    public int TriangleCount => Primitives.Sum(p => p.Indices.Length / 3);

    /// <summary>The node with this name, or -1.</summary>
    public int FindNode(string name)
    {
        for (var i = 0; i < Nodes.Count; i++)
            if (Nodes[i].Name == name) return i;
        return -1;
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
        }
        w.Write((uint)Textures.Count);
        foreach (var t in Textures)
        {
            using var ms = new MemoryStream();
            t.Write(ms);
            w.Write((uint)ms.Length);
            w.Write(ms.GetBuffer(), 0, (int)ms.Length);
        }
        w.Write((uint)Primitives.Count);
        foreach (var p in Primitives)
        {
            w.Write(p.Material);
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
            if (m.Texture < -1 || m.Texture >= Textures.Count) throw new InvalidDataException($"Material '{m.Name}' uses texture {m.Texture} of {Textures.Count}");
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
        var materials = new ModelMaterial[Count(ref r, 13)];
        for (var i = 0; i < materials.Length; i++)
            materials[i] = new ModelMaterial(r.Utf8(), (int)r.U32(), r.U8() != 0, r.F32());
        var textures = new TextureFile[Count(ref r, 4)];
        for (var i = 0; i < textures.Length; i++)
            textures[i] = TextureFile.Read(r.Bytes(r.Length()));
        var primitives = new ModelPrimitive[Count(ref r, 12)];
        var vertexSize = Marshal.SizeOf<ModelVertex>();
        for (var i = 0; i < primitives.Length; i++)
        {
            var material = (int)r.U32();
            var vertexCount = Count(ref r, vertexSize);
            var vertices = MemoryMarshal.Cast<byte, ModelVertex>(r.Bytes(vertexCount * vertexSize)).ToArray();
            var indexCount = Count(ref r, 4);
            var indices = MemoryMarshal.Cast<byte, uint>(r.Bytes(indexCount * 4)).ToArray();
            primitives[i] = new ModelPrimitive(vertices, indices, material);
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
