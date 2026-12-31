using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Geometry;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>The fragment shaders' Lighting block (lighting.hlsli). Keep the two in sync.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LightingUniforms
{
    public Vector4 ToLight, ShadowTint, MiddleTint, HazeColor, EyeAndHaze, HazeRange, ShadowParams, SunColor, SkyColor, GroundColor;
    public Matrix4x4 ShadowMatrix;
}

/// <summary>
/// The 3D pass: instanced opaque meshes and models with depth testing and 4x antialiasing (where the GPU has
/// it), resolved into the frame's target before the sprites draw over it. In the realistic look a shadow pass
/// first draws everything from the sun into a depth map that the lighting then reads.
/// </summary>
internal sealed unsafe class MeshRenderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly nint _vertexShader;
    private readonly nint _fragmentShader;
    private readonly nint _shadowFragment;
    private readonly SDL.GPUTextureFormat _depthFormat;
    private readonly SDL.GPUTextureFormat _shadowFormat;
    private readonly SDL.GPUSampleCount _samples;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    /// <summary>What the 3D pass draws into before the finished picture. A few sizes are kept, so that a frame with pictures in it makes none anew.</summary>
    private readonly Targets _window = new();
    private readonly List<Targets> _pictures = new();
    private const int MostPictures = 6;
    private readonly GrowingBuffer _instances;
    private readonly nint[] _storageBinding = new nint[1];
    private readonly List<SeeThroughThing> _seeThrough = new();
    private readonly nint _shadowSampler;
    private nint _shadowPipeline;
    private nint _shadowMap, _noShadow;
    private int _shadowSize;

    private sealed class Targets
    {
        public readonly Dictionary<SDL.GPUTextureFormat, nint> Multisampled = new();
        public nint Depth;
        public (uint Width, uint Height) Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        public uint Pad0, Pad1, Pad2;
    }

    public MeshRenderer(GpuDevice device, AssetStore assets, IReadOnlyList<SDL.GPUTextureFormat> targets, FlagRenderer flags, ModelRenderer models, BillboardRenderer billboards)
    {
        _device = device;
        _instances = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "meshes");
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/mesh.vert"), "mesh.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/mesh.frag"), "mesh.frag");
            _shadowFragment = device.CreateShader(assets.LoadShader("Engine/Shaders/shadow.frag"), "shadow.frag");
            _depthFormat = PickDepthFormat(SDL.GPUTextureUsageFlags.DepthStencilTarget);
            _shadowFormat = PickDepthFormat(SDL.GPUTextureUsageFlags.DepthStencilTarget | SDL.GPUTextureUsageFlags.Sampler);
            _samples = targets.Append(_depthFormat).Append(EffectsRenderer.Format).All(f => SDL.GPUTextureSupportsSampleCount(device.Handle, f, SDL.GPUSampleCount.SampleCount4))
                ? SDL.GPUSampleCount.SampleCount4 : SDL.GPUSampleCount.SampleCount1;
            var sampler = new SDL.GPUSamplerCreateInfo
            {
                // Comparison with filtering: each tap already blends four texels of "lit or not".
                MinFilter = SDL.GPUFilter.Linear, MagFilter = SDL.GPUFilter.Linear, MipmapMode = SDL.GPUSamplerMipmapMode.Nearest,
                AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeW = SDL.GPUSamplerAddressMode.ClampToEdge,
                EnableCompare = true, CompareOp = SDL.GPUCompareOp.LessOrEqual,
            };
            _shadowSampler = Sdl.Check(SDL.CreateGPUSampler(device.Handle, in sampler), "SDL_CreateGPUSampler(shadow)");
            // A 1x1 map that is never in shadow, bound whenever shadows are off: the shaders always declare one.
            _noShadow = CreateShadowTexture(1);
            // Up front, like the sprite pipelines, so nothing that can fail runs inside an open render pass.
            foreach (var target in targets.Append(EffectsRenderer.Format))
            {
                Pipeline(target);
                flags.Prepare(target, _depthFormat, _samples);
                models.Prepare(target, _depthFormat, _samples);
                billboards.Prepare(target, _depthFormat, _samples);
            }
            _shadowPipeline = CreateShadowPipeline();
            models.PrepareShadow(_shadowFragment, _shadowFormat);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>SDL_GPU promises D16 everywhere, and at least one of the two better ones.</summary>
    private SDL.GPUTextureFormat PickDepthFormat(SDL.GPUTextureUsageFlags usage)
    {
        foreach (var f in new[] { SDL.GPUTextureFormat.D32Float, SDL.GPUTextureFormat.D24Unorm })
            if (SDL.GPUTextureSupportsFormat(_device.Handle, f, SDL.GPUTextureType.TextureType2D, usage)) return f;
        return SDL.GPUTextureFormat.D16Unorm;
    }

    private nint CreateShadowTexture(int size)
    {
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D, Format = _shadowFormat,
            Usage = SDL.GPUTextureUsageFlags.DepthStencilTarget | SDL.GPUTextureUsageFlags.Sampler,
            Width = (uint)size, Height = (uint)size, LayerCountOrDepth = 1, NumLevels = 1, SampleCount = SDL.GPUSampleCount.SampleCount1,
        };
        return Sdl.Check(SDL.CreateGPUTexture(_device.Handle, in info), "SDL_CreateGPUTexture(shadow map)");
    }

    private static SDL.GPUVertexAttribute* MeshAttributes(SDL.GPUVertexAttribute* attributes)
    {
        attributes[0] = new() { Location = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0 };
        attributes[1] = new() { Location = 1, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 };
        attributes[2] = new() { Location = 2, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 24 };
        return attributes;
    }

    private nint Pipeline(SDL.GPUTextureFormat target)
    {
        if (_pipelines.TryGetValue(target, out var existing)) return existing;
        var color = new SDL.GPUColorTargetDescription { Format = target };
        var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(MeshVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
        var attributes = stackalloc SDL.GPUVertexAttribute[3];
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            VertexInputState = new SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                VertexAttributes = (nint)MeshAttributes(attributes), NumVertexAttributes = 3,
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

    /// <summary>Meshes seen from the sun, depth only. Both faces cast shadows, so open shapes (map tiles, walls) do too.</summary>
    private nint CreateShadowPipeline()
    {
        var buffer = new SDL.GPUVertexBufferDescription { Slot = 0, Pitch = (uint)sizeof(MeshVertex), InputRate = SDL.GPUVertexInputRate.Vertex };
        var attributes = stackalloc SDL.GPUVertexAttribute[3];
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _shadowFragment,
            VertexInputState = new SDL.GPUVertexInputState
            {
                VertexBufferDescriptions = (nint)(&buffer), NumVertexBuffers = 1,
                VertexAttributes = (nint)MeshAttributes(attributes), NumVertexAttributes = 3,
            },
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = ShadowRasterizer,
            DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = true },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { NumColorTargets = 0, DepthStencilFormat = _shadowFormat, HasDepthStencilTarget = true },
        };
        return Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(mesh shadow)");
    }

    internal static SDL.GPURasterizerState ShadowRasterizer => new()
    {
        FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None, FrontFace = SDL.GPUFrontFace.Clockwise,
        EnableDepthBias = true, DepthBiasConstantFactor = 1.5f, DepthBiasSlopeFactor = 2.5f, EnableDepthClip = false,
    };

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

    /// <summary>The set of this size, or the one used longest ago to be made anew.</summary>
    private Targets ForPicture(uint width, uint height)
    {
        var i = _pictures.FindIndex(p => p.Size == (width, height));
        if (i < 0 && _pictures.Count == MostPictures) i = 0;
        var targets = i < 0 ? new Targets() : _pictures[i];
        if (i >= 0) _pictures.RemoveAt(i);
        _pictures.Add(targets);
        return targets;
    }

    private void Release(Targets targets)
    {
        if (targets.Depth != 0) SDL.ReleaseGPUTexture(_device.Handle, targets.Depth);
        targets.Depth = 0;
        foreach (var t in targets.Multisampled.Values) SDL.ReleaseGPUTexture(_device.Handle, t);
        targets.Multisampled.Clear();
    }

    /// <summary>
    /// The sun's view: an orthographic box around the part of the camera's view within the shadow distance. The box is
    /// sized from a sphere and moved in whole texels, so shadow edges hold still while the camera moves and turns.
    /// </summary>
    internal static (Matrix4x4 ViewProj, float Texel) SunView(Camera camera, float aspect, Vector3 toLight, float distance, int size)
    {
        var l = Vector3.Normalize(toLight);
        var forward = -l;
        var up0 = MathF.Abs(forward.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(up0, forward));
        var up = Vector3.Cross(forward, right);

        // The slice of the view from the camera out to the shadow distance, as a sphere.
        var near = Math.Max(camera.Near, 0.01f);
        // Zoomed far out, the near plane can pass the shadow distance: keep a sliver rather than nothing to fit.
        var far = Math.Max(Math.Min(camera.Far, distance), near * 1.01f);
        var tan = MathF.Tan(camera.FieldOfViewY * 0.5f);
        var tanH = tan * aspect;
        // The smallest sphere around the slice sits on the view axis where near and far corners are equally far.
        var k = tan * tan + tanH * tanH;
        var centreDepth = Math.Clamp((far + near) * (1f + k) * 0.5f, near, far);
        var radius = MathF.Max(
            MathF.Sqrt((far - centreDepth) * (far - centreDepth) + far * far * k),
            MathF.Sqrt((centreDepth - near) * (centreDepth - near) + near * near * k));
        var centre = camera.Position + camera.Forward * centreDepth;
        // The size goes up in steps of about 9%, so texels stay the same size while the camera zooms a little and
        // shadow edges don't crawl; between steps only the snapping below moves the map.
        radius = MathF.Pow(2f, MathF.Ceiling(MathF.Log2(radius) * 8f) / 8f);

        var texel = 2f * radius / size;
        // Light space, snapped to whole texels, depth too: then a surface keeps the same depth in the map from one
        // frame to the next, and windows and trims close to a wall don't flicker in and out of shadow.
        var cx = MathF.Floor(Vector3.Dot(centre, right) / texel) * texel;
        var cy = MathF.Floor(Vector3.Dot(centre, up) / texel) * texel;
        var cz = MathF.Floor(Vector3.Dot(centre, forward) / texel) * texel;
        var view = new Matrix4x4(
            right.X, up.X, forward.X, 0,
            right.Y, up.Y, forward.Y, 0,
            right.Z, up.Z, forward.Z, 0,
            -cx, -cy, 0, 1);
        // Casters can stand well outside the slice (tall buildings, hills): reach far towards the sun.
        var proj = Rose.Projection.OrthoOffCenter(-radius, radius, -radius, radius, cz - radius * 4f, cz + radius);
        return (view * proj, texel);
    }

    /// <summary>Clear <paramref name="target"/> and draw the meshes, models, flags and billboards into it. Returns the number of draw calls.</summary>
    public int Draw(nint cmd, nint target, SDL.GPUTextureFormat format, uint width, uint height, SDL.Rect view, MeshBatch meshes, ModelBatch models, ModelRenderer modelRenderer,
        FlagRenderer flags, BillboardBatch billboards, BillboardRenderer billboardRenderer, Camera camera, SceneLighting lighting, Vector4 clear, bool picture)
    {
        var targets = picture ? ForPicture(width, height) : _window;
        if (targets.Size != (width, height))
        {
            Release(targets);
            targets.Size = (width, height);
        }
        if (targets.Depth == 0) targets.Depth = CreateTarget(_depthFormat, SDL.GPUTextureUsageFlags.DepthStencilTarget, width, height);
        var drawn = 0;

        var realistic = lighting.Style == LightingStyle.Realistic;
        var shadows = realistic && lighting.ShadowDistance > 0 && !camera.Orthographic && (meshes.Count > 0 || models.Count > 0);
        var sun = (ViewProj: Matrix4x4.Identity, Texel: 0f);
        if (shadows)
        {
            var size = Math.Clamp(lighting.ShadowMapSize, 256, 8192);
            if (_shadowSize != size)
            {
                if (_shadowMap != 0) SDL.ReleaseGPUTexture(_device.Handle, _shadowMap);
                (_shadowMap, _shadowSize) = (0, 0); // in case there is no room for the new one
                _shadowMap = CreateShadowTexture(size);
                _shadowSize = size;
            }
            sun = SunView(camera, view.W / (float)Math.Max(1, view.H), lighting.ToLight, lighting.ShadowDistance, size);
            drawn += DrawShadows(cmd, meshes, models, modelRenderer, sun.ViewProj);
        }

        var color = new SDL.GPUColorTargetInfo
        {
            Texture = target,
            ClearColor = new SDL.FColor { R = clear.X, G = clear.Y, B = clear.Z, A = format == EffectsRenderer.Format ? 0 : clear.W },
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store,
        };
        if (_samples != SDL.GPUSampleCount.SampleCount1)
        {
            if (!targets.Multisampled.TryGetValue(format, out var texture))
                targets.Multisampled[format] = texture = CreateTarget(format, SDL.GPUTextureUsageFlags.ColorTarget, width, height);
            color.Texture = texture;
            color.ResolveTexture = target;
            color.StoreOp = SDL.GPUStoreOp.Resolve;
            color.Cycle = true;
        }
        var depth = new SDL.GPUDepthStencilTargetInfo
        {
            Texture = targets.Depth, ClearDepth = 1f, LoadOp = SDL.GPULoadOp.Clear, StoreOp = SDL.GPUStoreOp.DontCare,
            StencilLoadOp = SDL.GPULoadOp.DontCare, StencilStoreOp = SDL.GPUStoreOp.DontCare, Cycle = 1,
        };

        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, (nint)(&color), 1, (nint)(&depth)), "SDL_BeginGPURenderPass(3D)");
        Renderer.SetView(pass, view);
        SDL.BindGPUGraphicsPipeline(pass, Pipeline(format));
        if (meshes.Count > 0)
        {
            _storageBinding[0] = _instances.Handle;
            SDL.BindGPUVertexStorageBuffers(pass, 0, _storageBinding, 1);
        }
        var shadowBinding = new SDL.GPUTextureSamplerBinding { Texture = shadows ? _shadowMap : _noShadow, Sampler = _shadowSampler };
        SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&shadowBinding), 1);

        var light = Uniforms(lighting, camera, sun.ViewProj, shadows ? _shadowSize : 0, sun.Texel);
        if (format == EffectsRenderer.Format) light.HazeRange.Z = 1;
        SDL.PushGPUFragmentUniformData(cmd, 0, (nint)(&light), (uint)sizeof(LightingUniforms));

        var uniforms = new FrameUniforms { ViewProj = camera.ViewProjection(view.W, view.H) };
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
        drawn += meshes.Batches.Count;
        drawn += modelRenderer.Draw(cmd, pass, format, uniforms.ViewProj, models, shadowBinding);
        drawn += flags.Draw(cmd, pass, format, uniforms.ViewProj);
        // The flags have shaders of their own, but what was pushed for the lighting stays with the command buffer.
        _seeThrough.Clear();
        ModelRenderer.Collect(_seeThrough, models, camera);
        for (var i = 0; i < billboards.Groups.Count; i++) _seeThrough.Add(new(Vector3.Dot(billboards.Groups[i].Middle - camera.Position, camera.Forward), -1, 0, i));
        _seeThrough.Sort(static (x, y) => x.Depth != y.Depth ? y.Depth.CompareTo(x.Depth) : (x.Batch, x.Part, x.Instance).CompareTo((y.Batch, y.Part, y.Instance)));
        modelRenderer.Forget();
        foreach (var thing in _seeThrough)
        {
            if (thing.Batch >= 0) drawn += modelRenderer.Draw(cmd, pass, format, uniforms.ViewProj, models, thing, shadowBinding);
            else
            {
                if (billboardRenderer.Draw(cmd, pass, format, uniforms.ViewProj, billboards.Groups[thing.Instance], camera)) drawn++;
                modelRenderer.Forget();
            }
        }
        SDL.EndGPURenderPass(pass);
        return drawn;
    }

    private int DrawShadows(nint cmd, MeshBatch meshes, ModelBatch models, ModelRenderer modelRenderer, Matrix4x4 sunViewProj)
    {
        var depth = new SDL.GPUDepthStencilTargetInfo
        {
            Texture = _shadowMap, ClearDepth = 1f, LoadOp = SDL.GPULoadOp.Clear, StoreOp = SDL.GPUStoreOp.Store,
            StencilLoadOp = SDL.GPULoadOp.DontCare, StencilStoreOp = SDL.GPUStoreOp.DontCare, Cycle = 1,
        };
        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, 0, 0, (nint)(&depth)), "SDL_BeginGPURenderPass(shadow)");
        var drawn = 0;
        var uniforms = new FrameUniforms { ViewProj = sunViewProj };
        if (meshes.Count > 0)
        {
            SDL.BindGPUGraphicsPipeline(pass, _shadowPipeline);
            _storageBinding[0] = _instances.Handle;
            SDL.BindGPUVertexStorageBuffers(pass, 0, _storageBinding, 1);
            foreach (var batch in meshes.Batches)
            {
                var vertices = new SDL.GPUBufferBinding { Buffer = batch.Mesh.VertexBuffer };
                var indices = new SDL.GPUBufferBinding { Buffer = batch.Mesh.IndexBuffer };
                SDL.BindGPUVertexBuffers(pass, 0, (nint)(&vertices), 1);
                SDL.BindGPUIndexBuffer(pass, in indices, SDL.GPUIndexElementSize.IndexElementSize32Bit);
                uniforms.BaseInstance = (uint)batch.First;
                SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
                SDL.DrawGPUIndexedPrimitives(pass, (uint)batch.Mesh.IndexCount, (uint)batch.Count, 0, 0, 0);
                drawn++;
            }
        }
        drawn += modelRenderer.DrawShadows(cmd, pass, sunViewProj, models);
        SDL.EndGPURenderPass(pass);
        return drawn;
    }

    private static Vector3 Linear(Vector3 c) => new(MathF.Pow(Math.Max(c.X, 0), 2.2f), MathF.Pow(Math.Max(c.Y, 0), 2.2f), MathF.Pow(Math.Max(c.Z, 0), 2.2f));

    internal static LightingUniforms Uniforms(SceneLighting lighting, Camera camera, Matrix4x4 sunViewProj, int shadowSize, float texel)
    {
        var haze = lighting.HazeEnd > lighting.HazeStart ? 1f / (lighting.HazeEnd - lighting.HazeStart) : 0f;
        var realistic = lighting.Style == LightingStyle.Realistic;
        return new LightingUniforms
        {
            ToLight = new(Vector3.Normalize(lighting.ToLight), realistic ? 1 : 0),
            ShadowTint = new(lighting.ShadowTint, 1),
            MiddleTint = new(lighting.MiddleTint, 1),
            HazeColor = new(lighting.HazeColor, 1),
            EyeAndHaze = new(camera.Position, lighting.HazeStart),
            HazeRange = new(haze, lighting.Exposure, 0, 0),
            ShadowParams = new(shadowSize > 0 ? 1 : 0, shadowSize > 0 ? 1f / shadowSize : 0, texel, 0),
            SunColor = new(Linear(lighting.SunColor) * lighting.SunIntensity, 1),
            SkyColor = new(Linear(lighting.SkyColor) * lighting.AmbientIntensity, 1),
            GroundColor = new(Linear(lighting.GroundColor) * lighting.AmbientIntensity, 1),
            ShadowMatrix = sunViewProj,
        };
    }

    public void Dispose()
    {
        Release(_window);
        foreach (var p in _pictures) Release(p);
        _pictures.Clear();
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        if (_shadowPipeline != 0) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, _shadowPipeline);
        _shadowPipeline = 0;
        if (_shadowMap != 0) SDL.ReleaseGPUTexture(_device.Handle, _shadowMap);
        if (_noShadow != 0) SDL.ReleaseGPUTexture(_device.Handle, _noShadow);
        _shadowMap = _noShadow = 0;
        if (_shadowSampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _shadowSampler);
        _instances.Dispose();
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
        if (_shadowFragment != 0) SDL.ReleaseGPUShader(_device.Handle, _shadowFragment);
    }
}
