using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Geometry;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// The 3D pass: instanced opaque meshes with depth testing, toon light and 4x antialiasing (where the
/// GPU has it), resolved into the frame's target before the sprites draw over it.
/// </summary>
internal sealed unsafe class MeshRenderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly nint _vertexShader;
    private readonly nint _fragmentShader;
    private readonly SDL.GPUTextureFormat _depthFormat;
    private readonly SDL.GPUSampleCount _samples;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _multisampled = new();
    private readonly InstanceBuffer _instances;
    private readonly nint[] _storageBinding = new nint[1];
    private nint _depth;
    private (uint Width, uint Height) _size;

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        public uint Pad0, Pad1, Pad2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LightingUniforms
    {
        public Vector4 ToLight, ShadowTint, MiddleTint, HazeColor, EyeAndHaze, HazeRange;
    }

    public MeshRenderer(GpuDevice device, AssetStore assets, IReadOnlyList<SDL.GPUTextureFormat> targets, FlagRenderer flags, ModelRenderer models)
    {
        _device = device;
        _instances = new InstanceBuffer(device, "meshes");
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/mesh.vert"), "mesh.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/mesh.frag"), "mesh.frag");
            _depthFormat = PickDepthFormat();
            _samples = targets.Append(_depthFormat).All(f => SDL.GPUTextureSupportsSampleCount(device.Handle, f, SDL.GPUSampleCount.SampleCount4))
                ? SDL.GPUSampleCount.SampleCount4 : SDL.GPUSampleCount.SampleCount1;
            // Up front, like the sprite pipelines, so nothing that can fail runs inside an open render pass.
            foreach (var target in targets)
            {
                Pipeline(target);
                flags.Prepare(target, _depthFormat, _samples);
                models.Prepare(target, _depthFormat, _samples);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>SDL_GPU promises D16 everywhere, and at least one of the two better ones.</summary>
    private SDL.GPUTextureFormat PickDepthFormat()
    {
        foreach (var f in new[] { SDL.GPUTextureFormat.D32Float, SDL.GPUTextureFormat.D24Unorm })
            if (SDL.GPUTextureSupportsFormat(_device.Handle, f, SDL.GPUTextureType.TextureType2D, SDL.GPUTextureUsageFlags.DepthStencilTarget)) return f;
        return SDL.GPUTextureFormat.D16Unorm;
    }

    private nint Pipeline(SDL.GPUTextureFormat target)
    {
        if (_pipelines.TryGetValue(target, out var existing)) return existing;
        var color = new SDL.GPUColorTargetDescription { Format = target };
        var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(MeshVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
        var attributes = stackalloc SDL.GPUVertexAttribute[3]
        {
            new() { Location = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0 },
            new() { Location = 1, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 },
            new() { Location = 2, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 24 },
        };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            VertexInputState = new SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                VertexAttributes = (nint)attributes, NumVertexAttributes = 3,
            },
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState
            {
                FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.Back,
                FrontFace = SDL.GPUFrontFace.Clockwise, EnableDepthClip = true,
            },
            MultisampleState = new SDL.GPUMultisampleState { SampleCount = _samples },
            DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = true },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1,
                DepthStencilFormat = _depthFormat, HasDepthStencilTarget = true,
            },
        };
        return _pipelines[target] = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(mesh)");
    }

    public void Upload(StagingUploader uploader, MeshBatch meshes)
    {
        if (meshes.Count > 0) _instances.Upload(uploader, MemoryMarshal.AsBytes(meshes.Instances));
    }

    private nint CreateTarget(SDL.GPUTextureFormat format, SDL.GPUTextureUsageFlags usage, uint width, uint height)
    {
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D, Format = format, Usage = usage,
            Width = width, Height = height, LayerCountOrDepth = 1, NumLevels = 1, SampleCount = _samples,
        };
        return Sdl.Check(SDL.CreateGPUTexture(_device.Handle, in info), $"SDL_CreateGPUTexture({format} target)");
    }

    private void ReleaseTargets()
    {
        if (_depth != 0) SDL.ReleaseGPUTexture(_device.Handle, _depth);
        _depth = 0;
        foreach (var t in _multisampled.Values) SDL.ReleaseGPUTexture(_device.Handle, t);
        _multisampled.Clear();
    }

    /// <summary>Clear <paramref name="target"/> and draw the meshes, models and flags into it. Returns the number of draw calls.</summary>
    public int Draw(nint cmd, nint target, SDL.GPUTextureFormat format, uint width, uint height, MeshBatch meshes, ModelBatch models, ModelRenderer modelRenderer,
        FlagRenderer flags, Camera camera, ToonLighting lighting, Vector4 clear)
    {
        if (_size != (width, height))
        {
            ReleaseTargets();
            _size = (width, height);
        }
        if (_depth == 0) _depth = CreateTarget(_depthFormat, SDL.GPUTextureUsageFlags.DepthStencilTarget, width, height);

        var color = new SDL.GPUColorTargetInfo
        {
            Texture = target,
            ClearColor = new SDL.FColor { R = clear.X, G = clear.Y, B = clear.Z, A = clear.W },
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store,
        };
        if (_samples != SDL.GPUSampleCount.SampleCount1)
        {
            if (!_multisampled.TryGetValue(format, out var texture))
                _multisampled[format] = texture = CreateTarget(format, SDL.GPUTextureUsageFlags.ColorTarget, width, height);
            color.Texture = texture;
            color.ResolveTexture = target;
            color.StoreOp = SDL.GPUStoreOp.Resolve;
            color.Cycle = true;
        }
        var depth = new SDL.GPUDepthStencilTargetInfo
        {
            Texture = _depth, ClearDepth = 1f, LoadOp = SDL.GPULoadOp.Clear, StoreOp = SDL.GPUStoreOp.DontCare,
            StencilLoadOp = SDL.GPULoadOp.DontCare, StencilStoreOp = SDL.GPUStoreOp.DontCare, Cycle = 1,
        };

        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, (nint)(&color), 1, (nint)(&depth)), "SDL_BeginGPURenderPass(3D)");
        SDL.BindGPUGraphicsPipeline(pass, Pipeline(format));
        if (meshes.Count > 0)
        {
            _storageBinding[0] = _instances.Handle;
            SDL.BindGPUVertexStorageBuffers(pass, 0, _storageBinding, 1);
        }

        var haze = lighting.HazeEnd > lighting.HazeStart ? 1f / (lighting.HazeEnd - lighting.HazeStart) : 0f;
        var light = new LightingUniforms
        {
            ToLight = new(Vector3.Normalize(lighting.ToLight), 0),
            ShadowTint = new(lighting.ShadowTint, 1),
            MiddleTint = new(lighting.MiddleTint, 1),
            HazeColor = new(lighting.HazeColor, 1),
            EyeAndHaze = new(camera.Position, lighting.HazeStart),
            HazeRange = new(haze, 0, 0, 0),
        };
        SDL.PushGPUFragmentUniformData(cmd, 0, (nint)(&light), (uint)sizeof(LightingUniforms));

        var uniforms = new FrameUniforms { ViewProj = camera.ViewProjection(width, height) };
        foreach (var batch in meshes.Batches)
        {
            var vertices = new SDL.GPUBufferBinding { Buffer = batch.Mesh.VertexBuffer };
            var indices = new SDL.GPUBufferBinding { Buffer = batch.Mesh.IndexBuffer };
            SDL.BindGPUVertexBuffers(pass, 0, (nint)(&vertices), 1);
            SDL.BindGPUIndexBuffer(pass, in indices, SDL.GPUIndexElementSize.IndexElementSize32Bit);
            uniforms.BaseInstance = (uint)batch.First;
            SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
            SDL.DrawGPUIndexedPrimitives(pass, (uint)batch.Mesh.IndexCount, (uint)batch.Count, 0, 0, 0);
        }
        var drawn = modelRenderer.Draw(cmd, pass, format, uniforms.ViewProj, models);
        drawn += flags.Draw(cmd, pass, format, uniforms.ViewProj);
        SDL.EndGPURenderPass(pass);
        return meshes.Batches.Count + drawn;
    }

    public void Dispose()
    {
        ReleaseTargets();
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        _instances.Dispose();
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
    }
}
