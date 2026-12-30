using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Geometry;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>A mesh on the GPU. Game code only ever sees a <see cref="Handle{T}"/> to one of these.</summary>
public sealed class Mesh : IDisposable
{
    private readonly nint _device;
    internal nint VertexBuffer { get; private set; }
    internal nint IndexBuffer { get; private set; }
    /// <summary>How many corners it has.</summary>
    public int VertexCount { get; }
    /// <summary>How many corners its triangles name: three for each.</summary>
    public int IndexCount { get; }
    /// <summary>What it is called in errors.</summary>
    public string Name { get; }

    internal Mesh(GpuDevice device, StagingUploader uploader, MeshData data, string name)
    {
        if (data.Vertices.Length == 0 || data.Indices.Length == 0 || data.Indices.Length % 3 != 0)
            throw new ArgumentException($"Mesh '{name}' needs vertices and whole triangles (got {data.Vertices.Length} vertices, {data.Indices.Length} indices)", nameof(data));
        foreach (var index in data.Indices)
            if (index >= data.Vertices.Length) throw new ArgumentException($"Mesh '{name}' has index {index} but only {data.Vertices.Length} vertices", nameof(data));
        _device = device.Handle;
        Name = name;
        VertexCount = data.Vertices.Length;
        IndexCount = data.Indices.Length;
        var vertices = MemoryMarshal.AsBytes<MeshVertex>(data.Vertices);
        var indices = MemoryMarshal.AsBytes<uint>(data.Indices);
        try
        {
            VertexBuffer = CreateBuffer(SDL.GPUBufferUsageFlags.Vertex, vertices.Length);
            IndexBuffer = CreateBuffer(SDL.GPUBufferUsageFlags.Index, indices.Length);
        }
        catch
        {
            Dispose();
            throw;
        }
        uploader.UploadBuffer(VertexBuffer, 0, vertices);
        uploader.UploadBuffer(IndexBuffer, 0, indices);
    }

    private nint CreateBuffer(SDL.GPUBufferUsageFlags usage, int bytes)
    {
        var info = new SDL.GPUBufferCreateInfo { Usage = usage, Size = (uint)bytes };
        return Sdl.Check(SDL.CreateGPUBuffer(_device, in info), $"SDL_CreateGPUBuffer(mesh {Name})");
    }

    /// <summary>Free it on the graphics card.</summary>
    public void Dispose()
    {
        if (VertexBuffer != 0) SDL.ReleaseGPUBuffer(_device, VertexBuffer);
        if (IndexBuffer != 0) SDL.ReleaseGPUBuffer(_device, IndexBuffer);
        VertexBuffer = IndexBuffer = 0;
    }
}

/// <summary>Per-instance data read by the vertex shader. 80 bytes: keep in sync with mesh.vert.hlsl.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct MeshInstance
{
    /// <summary>The first three rows of its matrix: where it is, how it is turned and how big.</summary>
    public Vector4 AxisX, AxisY, AxisZ;
    /// <summary>Multiplies its colours.</summary>
    public Vector4 Tint;
    /// <summary>How much it ignores the light, how rough it is, how much like metal, and 0.</summary>
    public Vector4 Params;

    /// <summary>Pack a mesh to draw the way the graphics card reads it.</summary>
    /// <param name="m">Where it is, how it is turned and how big.</param>
    /// <param name="tint">Multiplies its colours.</param>
    /// <param name="unlit">1 ignores the light, 0 shades it fully.</param>
    /// <param name="roughness">0 is a mirror, 1 has no shine.</param>
    /// <param name="metallic">How much like metal it is, from 0 to 1.</param>
    public static MeshInstance From(in Matrix4x4 m, Vector4 tint, float unlit, float roughness = 0f, float metallic = 0f) => new()
    {
        // System.Numerics is row-vector (p' = p * M), so each world axis reads a column.
        AxisX = new(m.M11, m.M21, m.M31, m.M41),
        AxisY = new(m.M12, m.M22, m.M32, m.M42),
        AxisZ = new(m.M13, m.M23, m.M33, m.M43),
        Tint = tint,
        Params = new(unlit, roughness, metallic, 0),
    };
}

/// <summary>
/// Collects 3D draws for a frame and groups them by mesh, so a thousand copies of one mesh are one
/// draw call. Opaque only: the depth buffer sorts them, so submission order does not matter.
/// </summary>
public sealed class MeshBatch
{
    private readonly GpuDevice _device;
    private readonly StagingUploader _uploader;
    private readonly HandlePool<Mesh> _meshes = new();
    private (Handle<Mesh> Mesh, MeshInstance Instance)[] _entries = new (Handle<Mesh>, MeshInstance)[256];
    private MeshInstance[] _sorted = new MeshInstance[256];
    private readonly List<Batch> _batches = new();
    private int _count;

    internal readonly record struct Batch(Mesh Mesh, int First, int Count);

    internal MeshBatch(GpuDevice device, StagingUploader uploader)
    {
        _device = device;
        _uploader = uploader;
    }

    /// <summary>Draws submitted in the frame being built.</summary>
    public int Count => _count;
    internal IReadOnlyList<Batch> Batches => _batches;
    internal ReadOnlySpan<MeshInstance> Instances => _sorted.AsSpan(0, _count);

    /// <summary>Put a mesh on the GPU. Keep the handle; <see cref="Destroy"/> it when done (the renderer frees the rest).</summary>
    /// <param name="data">Its corners and triangles.</param>
    /// <param name="name">What to call it in errors.</param>
    public Handle<Mesh> Create(MeshData data, string name = "mesh")
    {
        ArgumentNullException.ThrowIfNull(data);
        return _meshes.Add(new Mesh(_device, _uploader, data, name));
    }

    /// <summary>Free a mesh. Call it from Init, Update or FixedUpdate, not after drawing it in the same frame.</summary>
    /// <param name="mesh">What <see cref="Create"/> gave.</param>
    public void Destroy(Handle<Mesh> mesh)
    {
        for (var i = 0; i < _count; i++)
            if (_entries[i].Mesh == mesh) throw new InvalidOperationException($"{mesh} is already drawn in this frame; destroy it before Render");
        var old = _meshes.Remove(mesh);
        _uploader.Forget(old.VertexBuffer);
        _uploader.Forget(old.IndexBuffer);
        old.Dispose();
    }

    /// <summary>
    /// Draw a mesh. <paramref name="tint"/> multiplies its colours. <paramref name="unlit"/> 1 ignores
    /// the light (markers, highlights), 0 shades it fully. In the realistic look <paramref name="roughness"/>
    /// (0 means the default, 0.85: dull) and <paramref name="metallic"/> say what the surface is made of.
    /// </summary>
    /// <param name="mesh">What <see cref="Create"/> gave.</param>
    /// <param name="world">Where it is, how it is turned and how big.</param>
    /// <param name="tint">Null leaves the colours as they are.</param>
    /// <param name="unlit">From 0 to 1.</param>
    /// <param name="roughness">0 is a mirror, 1 has no shine.</param>
    /// <param name="metallic">How much like metal it is, from 0 to 1.</param>
    public void Draw(Handle<Mesh> mesh, in Matrix4x4 world, Vector4? tint = null, float unlit = 0f, float roughness = 0f, float metallic = 0f)
    {
        if (!_meshes.Contains(mesh)) throw new ArgumentException($"Stale or invalid mesh handle {mesh}", nameof(mesh));
        if (_count == _entries.Length) Array.Resize(ref _entries, _entries.Length * 2);
        _entries[_count++] = (mesh, MeshInstance.From(world, tint ?? Vector4.One, unlit, roughness, metallic));
    }

    /// <summary>Draw a mesh that is not turned.</summary>
    /// <param name="mesh">What <see cref="Create"/> gave.</param>
    /// <param name="position">Where it is.</param>
    /// <param name="tint">Multiplies its colours. Null leaves them as they are.</param>
    /// <param name="unlit">1 ignores the light, 0 shades it fully.</param>
    public void Draw(Handle<Mesh> mesh, Vector3 position, Vector4? tint = null, float unlit = 0f) =>
        Draw(mesh, Matrix4x4.CreateTranslation(position), tint, unlit);

    internal void Build()
    {
        _batches.Clear();
        if (_count == 0) return;
        _entries.AsSpan(0, _count).Sort(static (a, b) => a.Mesh.Index.CompareTo(b.Mesh.Index));
        if (_sorted.Length < _count) Array.Resize(ref _sorted, _entries.Length);
        var start = 0;
        for (var i = 0; i < _count; i++)
        {
            _sorted[i] = _entries[i].Instance;
            if (i + 1 < _count && _entries[i + 1].Mesh == _entries[i].Mesh) continue;
            _batches.Add(new Batch(_meshes.Get(_entries[i].Mesh), start, i + 1 - start));
            start = i + 1;
        }
    }

    internal void Clear() => _count = 0;

    internal void DisposeAll()
    {
        foreach (var (handle, mesh) in _meshes.Entries().ToArray())
        {
            mesh.Dispose();
            _meshes.Remove(handle);
        }
        _count = 0;
        _batches.Clear();
    }
}
