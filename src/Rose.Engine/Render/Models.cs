using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Animation;
using Rose.Assets;
using Rose.Formats;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// An imported 3D model on the GPU: its primitives, textures, node tree and clips. Game code holds a
/// <see cref="Handle{T}"/>; <see cref="File"/> has the skeleton and clips for making poses.
/// </summary>
public sealed class Model : IDisposable
{
    private readonly nint _device;

    internal sealed class Part(nint vertices, nint indices, int indexCount, int material)
    {
        public nint Vertices = vertices, Indices = indices;
        public readonly int IndexCount = indexCount, Material = material;
    }

    internal List<Part> Parts { get; } = new();
    internal List<Texture> Textures { get; } = new();
    public ModelFile File { get; }
    public string Name { get; }
    /// <summary>The rest pose, for drawing a model that is not animated.</summary>
    internal ModelPose Rest { get; }

    internal Model(GpuDevice device, StagingUploader uploader, ModelFile file, string name)
    {
        file.Validate();
        _device = device.Handle;
        File = file;
        Name = name;
        Rest = new ModelPose(file);
        try
        {
            for (var i = 0; i < file.Textures.Count; i++)
                Textures.Add(Texture.Create(device, uploader, file.Textures[i], $"{name} texture {i}", forSprites: false));
            foreach (var p in file.Primitives)
            {
                var vertices = MemoryMarshal.AsBytes(p.Vertices.AsSpan());
                var indices = MemoryMarshal.AsBytes(p.Indices.AsSpan());
                var part = new Part(CreateBuffer(SDL.GPUBufferUsageFlags.Vertex, vertices.Length), 0, p.Indices.Length, p.Material);
                Parts.Add(part);
                part.Indices = CreateBuffer(SDL.GPUBufferUsageFlags.Index, indices.Length);
                uploader.UploadBuffer(part.Vertices, 0, vertices);
                uploader.UploadBuffer(part.Indices, 0, indices);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private nint CreateBuffer(SDL.GPUBufferUsageFlags usage, int bytes)
    {
        var info = new SDL.GPUBufferCreateInfo { Usage = usage, Size = (uint)bytes };
        return Sdl.Check(SDL.CreateGPUBuffer(_device, in info), $"SDL_CreateGPUBuffer(model {Name})");
    }

    internal void Forget(StagingUploader uploader)
    {
        foreach (var p in Parts) { uploader.Forget(p.Vertices); uploader.Forget(p.Indices); }
        foreach (var t in Textures) uploader.Forget(t.Handle);
    }

    public void Dispose()
    {
        foreach (var p in Parts)
        {
            if (p.Vertices != 0) SDL.ReleaseGPUBuffer(_device, p.Vertices);
            if (p.Indices != 0) SDL.ReleaseGPUBuffer(_device, p.Indices);
            p.Vertices = p.Indices = 0;
        }
        Parts.Clear();
        foreach (var t in Textures) t.Dispose();
        Textures.Clear();
    }
}

/// <summary>Per-instance data read by model.vert.hlsl. 80 bytes: keep the two in sync.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ModelInstance
{
    public Vector4 AxisX, AxisY, AxisZ;
    public Vector4 Tint;
    public float Unlit;
    public uint BoneBase;
    public uint Pad0, Pad1;
}

/// <summary>
/// Collects the models drawn in a frame. Poses become bone matrices once per frame however many times they are
/// drawn, and all copies of one model draw together, so a regiment sharing a few poses costs a few draw calls.
/// </summary>
public sealed class ModelBatch
{
    private readonly GpuDevice _device;
    private readonly StagingUploader _uploader;
    private readonly HandlePool<Model> _models = new();
    private (Handle<Model> Model, ModelInstance Instance)[] _entries = new (Handle<Model>, ModelInstance)[64];
    private ModelInstance[] _sorted = new ModelInstance[64];
    private Vector4[] _bones = new Vector4[3 * 256];
    private int _boneRows;
    private readonly Dictionary<ModelPose, (int Version, uint Base)> _baked = new(ReferenceEqualityComparer.Instance);
    private readonly List<Batch> _batches = new();
    private int _count;

    internal readonly record struct Batch(Model Model, int First, int Count);

    internal ModelBatch(GpuDevice device, StagingUploader uploader)
    {
        _device = device;
        _uploader = uploader;
    }

    /// <summary>Models submitted in the frame being built.</summary>
    public int Count => _count;
    /// <summary>Bone matrices made in the frame being built: one set per distinct pose drawn.</summary>
    public int BonesThisFrame => _boneRows / 3;
    internal IReadOnlyList<Batch> Batches => _batches;
    internal ReadOnlySpan<ModelInstance> Instances => _sorted.AsSpan(0, _count);
    internal ReadOnlySpan<Vector4> BoneRows => _bones.AsSpan(0, _boneRows);

    /// <summary>Put a model on the GPU. Keep the handle; <see cref="Destroy"/> it when done (the renderer frees the rest).</summary>
    public Handle<Model> Create(ModelFile file, string name = "model")
    {
        ArgumentNullException.ThrowIfNull(file);
        return _models.Add(new Model(_device, _uploader, file, name));
    }

    /// <summary>Load a model asset built by Forge and put it on the GPU.</summary>
    public Handle<Model> Load(AssetStore assets, AssetId id) => Create(assets.LoadModel(id), assets.Entry(id).Name);

    public Model Get(Handle<Model> model) => _models.Get(model);

    /// <summary>Free a model. Call it from Init, Update or FixedUpdate, not after drawing it in the same frame.</summary>
    public void Destroy(Handle<Model> model)
    {
        for (var i = 0; i < _count; i++)
            if (_entries[i].Model == model) throw new InvalidOperationException($"{model} is already drawn in this frame; destroy it before Render");
        var old = _models.Remove(model);
        old.Forget(_uploader);
        old.Dispose();
    }

    /// <summary>Draw a model in its rest pose.</summary>
    public void Draw(Handle<Model> model, in Matrix4x4 world, Vector4? tint = null, float unlit = 0f) =>
        Draw(model, world, Get(model).Rest, tint, unlit);

    /// <summary>
    /// Draw a model in a pose made from its <see cref="Model.File"/>. Drawing the same unchanged pose again in this
    /// frame reuses its bones, so share poses between models that move alike.
    /// </summary>
    public void Draw(Handle<Model> model, in Matrix4x4 world, ModelPose pose, Vector4? tint = null, float unlit = 0f)
    {
        ArgumentNullException.ThrowIfNull(pose);
        var m = _models.TryGet(model, out var found) ? found : throw new ArgumentException($"Stale or invalid model handle {model}", nameof(model));
        if (!ReferenceEquals(pose.Model, m.File) && pose.Model.Bones.Count != m.File.Bones.Count)
            throw new ArgumentException($"The pose is for a model with {pose.Model.Bones.Count} bones; '{m.Name}' has {m.File.Bones.Count}", nameof(pose));
        var boneBase = Bake(pose);
        if (_count == _entries.Length) Array.Resize(ref _entries, _entries.Length * 2);
        var axes = MeshInstance.From(world, tint ?? Vector4.One, unlit);
        _entries[_count++] = (model, new ModelInstance
        {
            AxisX = axes.AxisX, AxisY = axes.AxisY, AxisZ = axes.AxisZ, Tint = axes.Tint, Unlit = unlit, BoneBase = boneBase,
        });
    }

    private uint Bake(ModelPose pose)
    {
        if (_baked.TryGetValue(pose, out var known) && known.Version == pose.Version) return known.Base;
        var rows = pose.Model.Bones.Count * 3;
        if (_boneRows + rows > _bones.Length) Array.Resize(ref _bones, Math.Max(_bones.Length * 2, _boneRows + rows));
        var first = (uint)(_boneRows / 3);
        pose.WritePalette(_bones.AsSpan(_boneRows, rows));
        _boneRows += rows;
        _baked[pose] = (pose.Version, first);
        return first;
    }

    internal void Build()
    {
        _batches.Clear();
        if (_count == 0) return;
        _entries.AsSpan(0, _count).Sort(static (a, b) => a.Model.Index.CompareTo(b.Model.Index));
        if (_sorted.Length < _count) Array.Resize(ref _sorted, _entries.Length);
        var start = 0;
        for (var i = 0; i < _count; i++)
        {
            _sorted[i] = _entries[i].Instance;
            if (i + 1 < _count && _entries[i + 1].Model == _entries[i].Model) continue;
            _batches.Add(new Batch(_models.Get(_entries[i].Model), start, i + 1 - start));
            start = i + 1;
        }
    }

    internal void Clear()
    {
        _count = 0;
        _boneRows = 0;
        _baked.Clear();
    }

    internal void DisposeAll()
    {
        foreach (var (handle, model) in _models.Entries().ToArray())
        {
            model.Dispose();
            _models.Remove(handle);
        }
        Clear();
        _batches.Clear();
    }
}

/// <summary>Draws a <see cref="ModelBatch"/> inside the 3D pass, after the meshes.</summary>
internal sealed unsafe class ModelRenderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly nint _vertexShader, _fragmentShader, _sampler;
    private readonly Dictionary<(SDL.GPUTextureFormat, bool), nint> _pipelines = new();
    private readonly InstanceBuffer _instances, _bones;
    private readonly nint[] _storage = new nint[2];
    private Texture? _white;

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        public uint Pad0, Pad1, Pad2;
    }

    public ModelRenderer(GpuDevice device, AssetStore assets, StagingUploader uploader)
    {
        _device = device;
        _instances = new InstanceBuffer(device, "model instances");
        _bones = new InstanceBuffer(device, "model bones");
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/model.vert"), "model.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/model.frag"), "model.frag");
            var sampler = new SDL.GPUSamplerCreateInfo
            {
                MinFilter = SDL.GPUFilter.Linear, MagFilter = SDL.GPUFilter.Linear, MipmapMode = SDL.GPUSamplerMipmapMode.Linear,
                AddressModeU = SDL.GPUSamplerAddressMode.Repeat, AddressModeV = SDL.GPUSamplerAddressMode.Repeat, AddressModeW = SDL.GPUSamplerAddressMode.Repeat,
                MaxLod = 1000f,
            };
            _sampler = Sdl.Check(SDL.CreateGPUSampler(device.Handle, in sampler), "SDL_CreateGPUSampler(model)");
            // Untextured materials sample this, so one shader does both.
            _white = Texture.Create(device, uploader, new TextureFile
            {
                Format = TexturePixelFormat.Rgba8Straight, Width = 1, Height = 1, Mips = [[255, 255, 255, 255]],
            }, "model white", forSprites: false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Called up front for every target format, so nothing that can fail runs inside an open render pass.</summary>
    public void Prepare(SDL.GPUTextureFormat target, SDL.GPUTextureFormat depth, SDL.GPUSampleCount samples)
    {
        Prepare(target, depth, samples, doubleSided: false);
        Prepare(target, depth, samples, doubleSided: true);
    }

    private void Prepare(SDL.GPUTextureFormat target, SDL.GPUTextureFormat depth, SDL.GPUSampleCount samples, bool doubleSided)
    {
        {
            if (_pipelines.ContainsKey((target, doubleSided))) return;
            var color = new SDL.GPUColorTargetDescription { Format = target };
            var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(ModelVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
            var attributes = stackalloc SDL.GPUVertexAttribute[6]
            {
                new() { Location = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0 },
                new() { Location = 1, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 },
                new() { Location = 2, Format = SDL.GPUVertexElementFormat.Float2, Offset = 24 },
                new() { Location = 3, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 32 },
                new() { Location = 4, Format = SDL.GPUVertexElementFormat.Ubyte4, Offset = 36 },
                new() { Location = 5, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 40 },
            };
            var info = new SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader = _vertexShader,
                FragmentShader = _fragmentShader,
                VertexInputState = new SDL.GPUVertexInputState
                {
                    VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                    VertexAttributes = (nint)attributes, NumVertexAttributes = 6,
                },
                PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
                RasterizerState = new SDL.GPURasterizerState
                {
                    FillMode = SDL.GPUFillMode.Fill, CullMode = doubleSided ? SDL.GPUCullMode.None : SDL.GPUCullMode.Back,
                    FrontFace = SDL.GPUFrontFace.Clockwise, EnableDepthClip = true,
                },
                MultisampleState = new SDL.GPUMultisampleState { SampleCount = samples },
                DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = true },
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1,
                    DepthStencilFormat = depth, HasDepthStencilTarget = true,
                },
            };
            _pipelines[(target, doubleSided)] = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(model)");
        }
    }

    public void Upload(StagingUploader uploader, ModelBatch models)
    {
        if (models.Count == 0) return;
        _instances.Upload(uploader, MemoryMarshal.AsBytes(models.Instances));
        _bones.Upload(uploader, MemoryMarshal.AsBytes(models.BoneRows));
    }

    /// <summary>Inside the 3D pass, after the lighting uniforms are pushed. Returns the number of draw calls.</summary>
    public int Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, in Matrix4x4 viewProjection, ModelBatch models)
    {
        if (models.Count == 0) return 0;
        _storage[0] = _instances.Handle;
        _storage[1] = _bones.Handle;
        var uniforms = new FrameUniforms { ViewProj = viewProjection };
        var drawn = 0;
        bool? bound = null;
        foreach (var batch in models.Batches)
        {
            var file = batch.Model.File;
            uniforms.BaseInstance = (uint)batch.First;
            SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
            foreach (var part in batch.Model.Parts)
            {
                var material = file.Materials[part.Material];
                if (bound != material.DoubleSided)
                {
                    SDL.BindGPUGraphicsPipeline(pass, _pipelines[(format, material.DoubleSided)]);
                    SDL.BindGPUVertexStorageBuffers(pass, 0, _storage, 2);
                    bound = material.DoubleSided;
                }
                var texture = material.Texture >= 0 ? batch.Model.Textures[material.Texture] : _white!;
                var binding = new SDL.GPUTextureSamplerBinding { Texture = texture.Handle, Sampler = _sampler };
                SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
                var materialParams = new Vector4(material.AlphaCutoff, 0, 0, 0);
                SDL.PushGPUFragmentUniformData(cmd, 1, (nint)(&materialParams), (uint)sizeof(Vector4));
                var vertices = new SDL.GPUBufferBinding { Buffer = part.Vertices };
                var indices = new SDL.GPUBufferBinding { Buffer = part.Indices };
                SDL.BindGPUVertexBuffers(pass, 0, (nint)(&vertices), 1);
                SDL.BindGPUIndexBuffer(pass, in indices, SDL.GPUIndexElementSize.IndexElementSize32Bit);
                SDL.DrawGPUIndexedPrimitives(pass, (uint)part.IndexCount, (uint)batch.Count, 0, 0, 0);
                drawn++;
            }
        }
        return drawn;
    }

    public void Dispose()
    {
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        _instances.Dispose();
        _bones.Dispose();
        _white?.Dispose();
        _white = null;
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
    }
}
