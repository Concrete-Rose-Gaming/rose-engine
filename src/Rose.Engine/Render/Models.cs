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

    internal sealed class Part(nint vertices, nint indices, int indexCount, int material, int lod)
    {
        public nint Vertices = vertices, Indices = indices;
        public readonly int IndexCount = indexCount, Material = material, Lod = lod;
    }

    internal List<Part> Parts { get; } = new();
    internal List<Texture> Textures { get; } = new();
    /// <summary>The model as Forge built it: its nodes and clips, to make a pose from.</summary>
    public ModelFile File { get; }
    /// <summary>What it is called in errors.</summary>
    public string Name { get; }
    /// <summary>The rest pose, for drawing a model that is not animated.</summary>
    public ModelPose Rest { get; }

    private readonly TextureShare _share;

    internal Model(GpuDevice device, StagingUploader uploader, ModelFile file, string name, TextureShare share)
    {
        _share = share;
        file.Validate();
        _device = device.Handle;
        File = file;
        Name = name;
        Rest = new ModelPose(file);
        try
        {
            for (var i = 0; i < file.Textures.Count; i++)
                Textures.Add(share.Acquire(file.Textures[i], $"{name} texture {i}"));
            foreach (var p in file.Primitives)
            {
                var vertices = MemoryMarshal.AsBytes(p.Vertices.AsSpan());
                var indices = MemoryMarshal.AsBytes(p.Indices.AsSpan());
                var part = new Part(CreateBuffer(SDL.GPUBufferUsageFlags.Vertex, vertices.Length), 0, p.Indices.Length, p.Material, p.Lod);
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
    }

    /// <summary>Free it on the graphics card.</summary>
    public void Dispose()
    {
        foreach (var p in Parts)
        {
            if (p.Vertices != 0) SDL.ReleaseGPUBuffer(_device, p.Vertices);
            if (p.Indices != 0) SDL.ReleaseGPUBuffer(_device, p.Indices);
            p.Vertices = p.Indices = 0;
        }
        Parts.Clear();
        foreach (var t in Textures) _share.Release(t);
        Textures.Clear();
    }
}

/// <summary>
/// GPU textures of models, shared by content: models made with the same uniform (or the same pack, or LOD copies)
/// carry byte-identical images, and each is decoded and uploaded once.
/// </summary>
internal sealed class TextureShare(GpuDevice device, StagingUploader uploader)
{
    private readonly Dictionary<(ulong Hash, int Length), (Texture Texture, int Users)> _byContent = new();
    private readonly Dictionary<Texture, (ulong, int)> _keyOf = new(ReferenceEqualityComparer.Instance);

    public int Count => _byContent.Count;

    private static ulong Hash(ReadOnlySpan<byte> data)
    {
        // FNV-1a over 8-byte words, then the tail: plenty to tell textures apart.
        var h = 14695981039346656037UL;
        var words = MemoryMarshal.Cast<byte, ulong>(data);
        foreach (var w in words) h = (h ^ w) * 1099511628211UL;
        for (var i = words.Length * 8; i < data.Length; i++) h = (h ^ data[i]) * 1099511628211UL;
        return h;
    }

    public Texture Acquire(ModelImage image, string name)
    {
        var key = (Hash(image.Bytes), image.Bytes.Length);
        if (_byContent.TryGetValue(key, out var known))
        {
            _byContent[key] = (known.Texture, known.Users + 1);
            return known.Texture;
        }
        var texture = Texture.Create(device, uploader, image.Decode(name), name, forSprites: false);
        _byContent[key] = (texture, 1);
        _keyOf[texture] = key;
        return texture;
    }

    public void Release(Texture texture)
    {
        if (!_keyOf.TryGetValue(texture, out var key)) return;
        var (t, users) = _byContent[key];
        if (users > 1)
        {
            _byContent[key] = (t, users - 1);
            return;
        }
        _byContent.Remove(key);
        _keyOf.Remove(texture);
        uploader.Forget(texture.Handle);
        texture.Dispose();
    }

    public void DisposeAll()
    {
        foreach (var (t, _) in _byContent.Values) t.Dispose();
        _byContent.Clear();
        _keyOf.Clear();
    }
}

/// <summary>Per-instance data read by model.vert.hlsl. 80 bytes: keep the two in sync.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ModelInstance
{
    /// <summary>The first three rows of its matrix: where it is, how it is turned and how big.</summary>
    public Vector4 AxisX, AxisY, AxisZ;
    /// <summary>Multiplies its colours.</summary>
    public Vector4 Tint;
    /// <summary>1 ignores the light, 0 shades it fully.</summary>
    public float Unlit;
    /// <summary>Where its bones begin in the buffer of all bones.</summary>
    public uint BoneBase;
    /// <summary>Colour for vertices marked as skin (vertex alpha below 0.25), packed as MeshBuilder.Pack does.</summary>
    public uint Skin;
    /// <summary>Colour for vertices marked as paint (vertex alpha between 0.25 and 0.75): a team's colour.</summary>
    public uint Paint;
}

/// <summary>
/// Collects the models drawn in a frame. Poses become bone matrices once per frame however many times they are
/// drawn, and all copies of one model draw together, so a crowd sharing a few poses costs a few draw calls.
/// </summary>
public sealed class ModelBatch
{
    private readonly GpuDevice _device;
    private readonly StagingUploader _uploader;
    private readonly HandlePool<Model> _models = new();
    private readonly TextureShare _textures;
    private (Handle<Model> Model, int Lod, SurfaceSet? Surfaces, ModelInstance Instance)[] _entries = new (Handle<Model>, int, SurfaceSet?, ModelInstance)[64];
    private ModelInstance[] _sorted = new ModelInstance[64];
    private Vector4[] _bones = new Vector4[3 * 256];
    private int _boneRows;
    private readonly Dictionary<ModelPose, (int Version, uint Base)> _baked = new(ReferenceEqualityComparer.Instance);
    private readonly List<Batch> _batches = new();
    private int _count;

    internal readonly record struct Batch(Model Model, int Lod, SurfaceSet? Surfaces, bool Faded, int First, int Count);

    internal ModelBatch(GpuDevice device, StagingUploader uploader)
    {
        _device = device;
        _uploader = uploader;
        _textures = new TextureShare(device, uploader);
    }

    /// <summary>Distinct textures on the GPU for all models (identical images are shared).</summary>
    public int TextureCount => _textures.Count;

    /// <summary>Models submitted in the frame being built.</summary>
    public int Count => _count;
    /// <summary>Bone matrices made in the frame being built: one set per distinct pose drawn.</summary>
    public int BonesThisFrame => _boneRows / 3;
    internal IReadOnlyList<Batch> Batches => _batches;
    internal ReadOnlySpan<ModelInstance> Instances => _sorted.AsSpan(0, _count);
    internal ReadOnlySpan<Vector4> BoneRows => _bones.AsSpan(0, _boneRows);

    /// <summary>Put a model on the GPU. Keep the handle; <see cref="Destroy"/> it when done (the renderer frees the rest).</summary>
    /// <param name="file">The model as Forge built it.</param>
    /// <param name="name">What to call it in errors.</param>
    public Handle<Model> Create(ModelFile file, string name = "model")
    {
        ArgumentNullException.ThrowIfNull(file);
        return _models.Add(new Model(_device, _uploader, file, name, _textures));
    }

    /// <summary>Load a model asset built by Forge and put it on the GPU.</summary>
    /// <param name="assets">Where the content is.</param>
    /// <param name="id">The id of a model in the content.</param>
    public Handle<Model> Load(AssetStore assets, AssetId id) => Create(assets.LoadModel(id), assets.Entry(id).Name);

    /// <summary>The model that a handle stands for. Throws when it is gone.</summary>
    /// <param name="model">What <see cref="Create"/> gave.</param>
    public Model Get(Handle<Model> model) => _models.Get(model);

    /// <summary>Free a model. Call it from Init, Update or FixedUpdate, not after drawing it in the same frame.</summary>
    /// <param name="model">What <see cref="Create"/> gave.</param>
    public void Destroy(Handle<Model> model)
    {
        for (var i = 0; i < _count; i++)
            if (_entries[i].Model == model) throw new InvalidOperationException($"{model} is already drawn in this frame; destroy it before Render");
        var old = _models.Remove(model);
        old.Forget(_uploader);
        old.Dispose();
    }

    /// <summary>Draw a model in its rest pose.</summary>
    /// <param name="model">What <see cref="Create"/> gave.</param>
    /// <param name="world">Where it is, how it is turned and how big.</param>
    /// <param name="tint">Multiplies its colours. Null leaves them as they are.</param>
    /// <param name="unlit">1 ignores the light, 0 shades it fully.</param>
    public void Draw(Handle<Model> model, in Matrix4x4 world, Vector4? tint = null, float unlit = 0f) =>
        Draw(model, world, Get(model).Rest, tint, unlit);

    /// <summary>
    /// Draw a model in a pose made from its <see cref="Model.File"/>. Drawing the same unchanged pose again in this
    /// frame reuses its bones, so share poses between models that move alike. <paramref name="tint"/> multiplies
    /// everything, and below 1 its last number lets what is behind show through; models made for it mark skin and painted parts in their vertex alpha, and <paramref name="skin"/>
    /// and <paramref name="paint"/> colour those (one character model, every skin tone and every team).
    /// </summary>
    /// <remarks><paramref name="lod"/> picks the level of detail (0 is full; past the model's last level its last is drawn). <paramref name="surfaces"/> replace the model's own materials.</remarks>
    /// <param name="model">What <see cref="Create"/> gave.</param>
    /// <param name="world">Where it is, how it is turned and how big.</param>
    /// <param name="pose">How its nodes stand. It is read now, so it can be changed right after.</param>
    /// <param name="tint">Null leaves the colours as they are.</param>
    /// <param name="unlit">1 ignores the light, 0 shades it fully.</param>
    /// <param name="skin">Null leaves the colours as they are.</param>
    /// <param name="paint">Null leaves the colours as they are.</param>
    /// <param name="lod">The level of detail.</param>
    /// <param name="surfaces">What it is made of. Null: its own materials.</param>
    public void Draw(Handle<Model> model, in Matrix4x4 world, ModelPose pose, Vector4? tint = null, float unlit = 0f, Vector4? skin = null, Vector4? paint = null, int lod = 0, SurfaceSet? surfaces = null)
    {
        ArgumentNullException.ThrowIfNull(pose);
        var m = _models.TryGet(model, out var found) ? found : throw new ArgumentException($"Stale or invalid model handle {model}", nameof(model));
        if (!ReferenceEquals(pose.Model, m.File) && pose.Model.Bones.Count != m.File.Bones.Count)
            throw new ArgumentException($"The pose is for a model with {pose.Model.Bones.Count} bones; '{m.Name}' has {m.File.Bones.Count}", nameof(pose));
        var boneBase = Bake(pose);
        if (_count == _entries.Length) Array.Resize(ref _entries, _entries.Length * 2);
        var axes = MeshInstance.From(world, tint ?? Vector4.One, unlit);
        lod = Math.Clamp(lod, 0, Math.Max(0, m.File.LodCount - 1));
        _entries[_count++] = (model, lod, surfaces, new ModelInstance
        {
            AxisX = axes.AxisX, AxisY = axes.AxisY, AxisZ = axes.AxisZ, Tint = axes.Tint, Unlit = unlit, BoneBase = boneBase,
            Skin = Rose.Geometry.MeshBuilder.Pack(skin ?? Vector4.One), Paint = Rose.Geometry.MeshBuilder.Pack(paint ?? Vector4.One),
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
        _entries.AsSpan(0, _count).Sort(static (a, b) => a.Model.Index != b.Model.Index ? a.Model.Index.CompareTo(b.Model.Index)
            : a.Lod != b.Lod ? a.Lod.CompareTo(b.Lod) : a.Surfaces != b.Surfaces ? (a.Surfaces?.Id ?? 0).CompareTo(b.Surfaces?.Id ?? 0)
            : (a.Instance.Tint.W < 1).CompareTo(b.Instance.Tint.W < 1));
        if (_sorted.Length < _count) Array.Resize(ref _sorted, _entries.Length);
        var start = 0;
        for (var i = 0; i < _count; i++)
        {
            _sorted[i] = _entries[i].Instance;
            if (i + 1 < _count && _entries[i + 1].Model == _entries[i].Model && _entries[i + 1].Lod == _entries[i].Lod && _entries[i + 1].Surfaces == _entries[i].Surfaces
                && _entries[i + 1].Instance.Tint.W < 1 == _entries[i].Instance.Tint.W < 1) continue;
            _batches.Add(new Batch(_models.Get(_entries[i].Model), _entries[i].Lod, _entries[i].Surfaces, _entries[i].Instance.Tint.W < 1, start, i + 1 - start));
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
        _textures.DisposeAll();
    }
}

/// <summary>Part of a drawn model that is see-through; or, when Batch is -1, the group of billboards with the number Instance.</summary>
internal readonly record struct SeeThroughThing(float Depth, int Batch, int Part, int Instance);

/// <summary>Draws a <see cref="ModelBatch"/> inside the 3D pass, after the meshes.</summary>
internal sealed unsafe class ModelRenderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly nint _vertexShader, _fragmentShader, _sampler;
    private readonly Dictionary<(SDL.GPUTextureFormat, Side, bool SeeThrough), nint> _pipelines = new();
    private readonly GrowingBuffer _instances, _bones;
    private readonly nint[] _storage = new nint[2];
    private readonly AssetStore _assets;
    private Texture? _white, _flat;
    private nint _shadowPipeline;
    private (SDL.GPUTextureFormat, Side, bool)? _bound;

    /// <summary>Which side of the triangles is drawn.</summary>
    private enum Side { Front, Back, Both }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        /// <summary>1: the colour is <see cref="Color"/> and not the vertices'. 2: the size of the thing counts for its texture layout.</summary>
        public uint Flags;
        public Vector2 UvScale;
        public Vector4 Color;
    }

    /// <summary>model.frag.hlsl's Material block.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MaterialUniforms
    {
        public Vector4 Params, More, Clear;
    }

    public ModelRenderer(GpuDevice device, AssetStore assets, StagingUploader uploader)
    {
        (_device, _assets) = (device, assets);
        _instances = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "model instances");
        _bones = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "model bones");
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
            // Materials without a normal map: straight up.
            _flat = Texture.Create(device, uploader, new TextureFile
            {
                Format = TexturePixelFormat.Rgba8Straight, Width = 1, Height = 1, Mips = [[128, 128, 255, 255]],
            }, "model flat normal", forSprites: false);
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
        Prepare(target, depth, samples, Side.Front, seeThrough: false);
        Prepare(target, depth, samples, Side.Both, seeThrough: false);
        Prepare(target, depth, samples, Side.Front, seeThrough: true);
        Prepare(target, depth, samples, Side.Back, seeThrough: true);
    }

    private void Prepare(SDL.GPUTextureFormat target, SDL.GPUTextureFormat depth, SDL.GPUSampleCount samples, Side side, bool seeThrough)
    {
        {
            if (_pipelines.ContainsKey((target, side, seeThrough))) return;
            var color = new SDL.GPUColorTargetDescription { Format = target, BlendState = seeThrough ? Renderer.Over(target) : default };
            var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(ModelVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
            var attributes = stackalloc SDL.GPUVertexAttribute[7];
            Attributes(attributes);
            var info = new SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader = _vertexShader,
                FragmentShader = _fragmentShader,
                VertexInputState = new SDL.GPUVertexInputState
                {
                    VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                    VertexAttributes = (nint)attributes, NumVertexAttributes = 7,
                },
                PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
                RasterizerState = new SDL.GPURasterizerState
                {
                    FillMode = SDL.GPUFillMode.Fill, CullMode = side switch { Side.Front => SDL.GPUCullMode.Back, Side.Back => SDL.GPUCullMode.Front, _ => SDL.GPUCullMode.None },
                    FrontFace = SDL.GPUFrontFace.Clockwise, EnableDepthClip = true,
                },
                MultisampleState = new SDL.GPUMultisampleState { SampleCount = samples },
                DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = !seeThrough },
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1,
                    DepthStencilFormat = depth, HasDepthStencilTarget = true,
                },
            };
            _pipelines[(target, side, seeThrough)] = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(model)");
        }
    }

    private static void Attributes(SDL.GPUVertexAttribute* a)
    {
        a[0] = new() { Location = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0 };
        a[1] = new() { Location = 1, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 };
        a[2] = new() { Location = 2, Format = SDL.GPUVertexElementFormat.Float4, Offset = 24 };
        a[3] = new() { Location = 3, Format = SDL.GPUVertexElementFormat.Float2, Offset = 40 };
        a[4] = new() { Location = 4, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 48 };
        a[5] = new() { Location = 5, Format = SDL.GPUVertexElementFormat.Ubyte4, Offset = 52 };
        a[6] = new() { Location = 6, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 56 };
    }

    /// <summary>The depth-only pipeline for the sun's shadow map.</summary>
    public void PrepareShadow(nint fragmentShader, SDL.GPUTextureFormat depth)
    {
        if (_shadowPipeline != 0) return;
        var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(ModelVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
        var attributes = stackalloc SDL.GPUVertexAttribute[7];
        Attributes(attributes);
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = fragmentShader,
            VertexInputState = new SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                VertexAttributes = (nint)attributes, NumVertexAttributes = 7,
            },
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = MeshRenderer.ShadowRasterizer,
            DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = true },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { NumColorTargets = 0, DepthStencilFormat = depth, HasDepthStencilTarget = true },
        };
        _shadowPipeline = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(model shadow)");
    }

    /// <summary>Inside the shadow pass. Returns the number of draw calls.</summary>
    public int DrawShadows(nint cmd, nint pass, in Matrix4x4 sunViewProj, ModelBatch models)
    {
        if (models.Count == 0) return 0;
        SDL.BindGPUGraphicsPipeline(pass, _shadowPipeline);
        _storage[0] = _instances.Handle;
        _storage[1] = _bones.Handle;
        SDL.BindGPUVertexStorageBuffers(pass, 0, _storage, 2);
        var uniforms = new FrameUniforms { ViewProj = sunViewProj };
        var drawn = 0;
        foreach (var batch in models.Batches)
        {
            uniforms.BaseInstance = (uint)batch.First;
            SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
            foreach (var part in batch.Model.Parts)
            {
                if (part.Lod != batch.Lod || SeeThrough(batch, part)) continue;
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

    public void Upload(StagingUploader uploader, ModelBatch models)
    {
        if (models.Count == 0) return;
        _instances.Upload(uploader, MemoryMarshal.AsBytes(models.Instances));
        _bones.Upload(uploader, MemoryMarshal.AsBytes(models.BoneRows));
    }

    /// <summary>Is this part drawn after the solid things, with what is behind it showing through?</summary>
    private static bool SeeThrough(in ModelBatch.Batch batch, Model.Part part) =>
        batch.Faded || (batch.Surfaces?.For(part.Material) is { } s ? s.Opacity < 1 : batch.Model.File.Materials[part.Material].SeeThrough);

    /// <summary>Inside the 3D pass, after the lighting uniforms are pushed: everything solid. Returns the number of draw calls.</summary>
    public int Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, in Matrix4x4 viewProjection, ModelBatch models, SDL.GPUTextureSamplerBinding shadow)
    {
        _bound = null;
        var drawn = 0;
        foreach (var batch in models.Batches)
        foreach (var part in batch.Model.Parts)
        {
            if (part.Lod != batch.Lod || SeeThrough(batch, part)) continue;
            Draw(cmd, pass, (format, DoubleSided(batch, part) ? Side.Both : Side.Front, false), viewProjection, batch, part, batch.First, batch.Count, shadow);
            drawn++;
        }
        return drawn;
    }

    /// <summary>
    /// What is see-through, one by one, for <see cref="MeshRenderer"/> to draw after everything solid, the furthest first, so that
    /// each shows what is behind it. It hides nothing itself, so two that go through each other both show.
    /// </summary>
    public static void Collect(List<SeeThroughThing> things, ModelBatch models, Camera camera)
    {
        for (var b = 0; b < models.Batches.Count; b++)
        {
            var batch = models.Batches[b];
            for (var p = 0; p < batch.Model.Parts.Count; p++)
            {
                if (batch.Model.Parts[p].Lod != batch.Lod || !SeeThrough(batch, batch.Model.Parts[p])) continue;
                for (var i = batch.First; i < batch.First + batch.Count; i++) things.Add(new(Depth(models.Instances[i], batch.Model.File, camera), b, p, i));
            }
        }
    }

    /// <summary>Something else was drawn in the meantime.</summary>
    public void Forget() => _bound = null;

    /// <summary>One of <see cref="Collect"/>. Returns the number of draw calls.</summary>
    public int Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, in Matrix4x4 viewProjection, ModelBatch models, in SeeThroughThing thing, SDL.GPUTextureSamplerBinding shadow)
    {
        var batch = models.Batches[thing.Batch];
        var part = batch.Model.Parts[thing.Part];
        // Its inside first, so that the outside lies over it.
        var both = DoubleSided(batch, part);
        if (both) Draw(cmd, pass, (format, Side.Back, true), viewProjection, batch, part, thing.Instance, 1, shadow);
        Draw(cmd, pass, (format, Side.Front, true), viewProjection, batch, part, thing.Instance, 1, shadow);
        return both ? 2 : 1;
    }

    /// <summary>How far in front of the camera the middle of a drawn model is.</summary>
    internal static float Depth(in ModelInstance m, ModelFile file, Camera camera)
    {
        var middle = new Vector4((file.BoundsMin + file.BoundsMax) * 0.5f, 1);
        return Vector3.Dot(new Vector3(Vector4.Dot(m.AxisX, middle), Vector4.Dot(m.AxisY, middle), Vector4.Dot(m.AxisZ, middle)) - camera.Position, camera.Forward);
    }

    private static bool DoubleSided(in ModelBatch.Batch batch, Model.Part part) =>
        batch.Surfaces?.For(part.Material)?.Holes ?? batch.Model.File.Materials[part.Material].DoubleSided;

    private void Draw(nint cmd, nint pass, (SDL.GPUTextureFormat, Side, bool) pipeline, in Matrix4x4 viewProjection, in ModelBatch.Batch batch, Model.Part part, int first, int count,
        SDL.GPUTextureSamplerBinding shadow)
    {
        if (_bound != pipeline)
        {
            SDL.BindGPUGraphicsPipeline(pass, _pipelines[pipeline]);
            _storage[0] = _instances.Handle;
            _storage[1] = _bones.Handle;
            SDL.BindGPUVertexStorageBuffers(pass, 0, _storage, 2);
            _bound = pipeline;
        }
        var material = batch.Model.File.Materials[part.Material];
        var surface = batch.Surfaces?.For(part.Material);
        var uniforms = new FrameUniforms { ViewProj = viewProjection, BaseInstance = (uint)first, UvScale = Vector2.One };
        if (surface is not null)
        {
            var sides = batch.Surfaces!.Sides;
            (uniforms.Flags, uniforms.Color) = (1, new Vector4(surface.Color, 1));
            if (sides is not null && surface.Stretch) uniforms.UvScale = Vector2.One / sides[part.Material];
            else
            {
                // Nothing divides by a size of 0.
                uniforms.UvScale = new(surface.TileSize.X == 0 ? 0 : 1 / surface.TileSize.X, surface.TileSize.Y == 0 ? 0 : 1 / surface.TileSize.Y);
                if (sides is not null) uniforms.Flags |= 2;
            }
        }
        SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
        var textures = batch.Model.Textures;
        nint Tex(int index, Texture fallback) => (index >= 0 ? textures[index] : fallback).Handle;
        nint Own(Handle<Texture> handle, Texture fallback) => (_assets.TryGet(handle, out var own) ? own : fallback).Handle;
        var bindings = stackalloc SDL.GPUTextureSamplerBinding[6];
        bindings[0] = shadow;
        if (surface is not null)
        {
            bindings[1] = new() { Texture = Own(surface.Picture, _white!), Sampler = _sampler };
            bindings[2] = new() { Texture = Own(surface.Bumps, _flat!), Sampler = _sampler };
            bindings[3] = bindings[4] = new() { Texture = Own(surface.Details, _white!), Sampler = _sampler };
            bindings[5] = new() { Texture = _white!.Handle, Sampler = _sampler };
        }
        else
        {
            bindings[1] = new() { Texture = Tex(material.Texture, _white!), Sampler = _sampler };
            bindings[2] = new() { Texture = Tex(material.NormalTexture, _flat!), Sampler = _sampler };
            bindings[3] = new() { Texture = Tex(material.MetalRoughTexture, _white!), Sampler = _sampler };
            bindings[4] = new() { Texture = Tex(material.OcclusionTexture, _white!), Sampler = _sampler };
            bindings[5] = new() { Texture = Tex(material.EmissiveTexture, _white!), Sampler = _sampler };
        }
        SDL.BindGPUFragmentSamplers(pass, 0, (nint)bindings, 6);
        var clear = SeeThrough(batch, part) ? 1 : 0;
        var materialParams = surface is not null ? new MaterialUniforms
        {
            Params = new(surface.Holes ? 0.5f : 0, surface.Bumps.IsValid ? surface.BumpScale : 0, surface.Metallic, surface.Roughness),
            More = new(surface.Details.IsValid ? 1 : 0, surface.Emissive.X, surface.Emissive.Y, surface.Emissive.Z),
            Clear = new(clear, surface.Opacity, surface.Opacity < 1 ? 1 : 0, 0),
        } : new MaterialUniforms
        {
            Params = new(material.AlphaCutoff, material.NormalTexture >= 0 ? material.NormalScale : 0, material.Metallic, material.Roughness),
            More = new(material.OcclusionTexture >= 0 ? material.OcclusionStrength : 0, material.Emissive.X, material.Emissive.Y, material.Emissive.Z),
            Clear = new(clear, material.Opacity, material.SeeThrough ? 1 : 0, 0),
        };
        SDL.PushGPUFragmentUniformData(cmd, 1, (nint)(&materialParams), (uint)sizeof(MaterialUniforms));
        var vertices = new SDL.GPUBufferBinding { Buffer = part.Vertices };
        var indices = new SDL.GPUBufferBinding { Buffer = part.Indices };
        SDL.BindGPUVertexBuffers(pass, 0, (nint)(&vertices), 1);
        SDL.BindGPUIndexBuffer(pass, in indices, SDL.GPUIndexElementSize.IndexElementSize32Bit);
        SDL.DrawGPUIndexedPrimitives(pass, (uint)part.IndexCount, (uint)count, 0, 0, 0);
    }

    public void Dispose()
    {
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        _instances.Dispose();
        _bones.Dispose();
        _white?.Dispose();
        _flat?.Dispose();
        _white = _flat = null;
        if (_shadowPipeline != 0) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, _shadowPipeline);
        _shadowPipeline = 0;
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
    }
}
