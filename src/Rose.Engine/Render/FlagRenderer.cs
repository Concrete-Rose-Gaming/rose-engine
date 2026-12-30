using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// Flags in the wind. A flag is a picture on cloth: the vertex shader bends it, so it costs one draw call and no
/// vertex data. Draw them during Render; they share the depth buffer and the antialiasing of the meshes.
/// </summary>
public sealed unsafe class FlagRenderer : IDisposable
{
    private const uint Columns = 72, Rows = 20;

    private readonly GpuDevice _device;
    private readonly AssetStore _assets;
    private readonly List<(Handle<Texture> Picture, FlagUniforms Uniforms)> _flags = new();
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    private readonly nint _vertexShader, _fragmentShader, _sampler;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlagUniforms
    {
        public Matrix4x4 ViewProj;
        public Vector4 AxisX, AxisY, AxisZ, SizeTimeWind;
        public uint Columns, Rows, Pad0, Pad1;
    }

    internal FlagRenderer(GpuDevice device, AssetStore assets)
    {
        (_device, _assets) = (device, assets);
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/flag.vert"), "flag.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/flag.frag"), "flag.frag");
            var sampler = new SDL.GPUSamplerCreateInfo
            {
                // A picture on moving cloth, not pixel art: smooth it.
                MinFilter = SDL.GPUFilter.Linear, MagFilter = SDL.GPUFilter.Linear, MipmapMode = SDL.GPUSamplerMipmapMode.Linear,
                AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeW = SDL.GPUSamplerAddressMode.ClampToEdge,
                MaxLod = 1000f,
            };
            _sampler = Sdl.Check(SDL.CreateGPUSampler(device.Handle, in sampler), "SDL_CreateGPUSampler(flag)");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Draws submitted in the frame being built.</summary>
    public int Count => _flags.Count;

    /// <summary>
    /// Draw a flag. In its own space the pole runs down the y axis from the origin, the cloth flies along +x, and it
    /// is seen from -z. <paramref name="seconds"/> moves the wind; <paramref name="wind"/> is 0 for none, 1 for a fresh breeze.
    /// </summary>
    /// <param name="picture">What is on the cloth.</param>
    /// <param name="world">Where the foot of the pole is, how it is turned and how big it is.</param>
    /// <param name="size">The width and height of the cloth.</param>
    /// <param name="seconds">The time, which moves the cloth.</param>
    /// <param name="wind">How strong the wind is. 0 is none, 1 a fresh breeze.</param>
    public void Draw(Handle<Texture> picture, in Matrix4x4 world, Vector2 size, double seconds, float wind = 1f)
    {
        if (!picture.IsValid) throw new ArgumentException("Invalid texture handle", nameof(picture));
        var m = MeshInstance.From(world, Vector4.One, 0);
        _flags.Add((picture, new FlagUniforms
        {
            AxisX = m.AxisX, AxisY = m.AxisY, AxisZ = m.AxisZ,
            // Floats lose the fine steps after hours of play, and nobody sees where the wind starts over.
            SizeTimeWind = new(size, (float)(seconds % 3600), wind), Columns = Columns, Rows = Rows,
        }));
    }

    internal void Clear() => _flags.Clear();

    /// <summary>Called up front for every target format, so nothing that can fail runs inside an open render pass.</summary>
    internal void Prepare(SDL.GPUTextureFormat target, SDL.GPUTextureFormat depth, SDL.GPUSampleCount samples)
    {
        if (_pipelines.ContainsKey(target)) return;
        var color = new SDL.GPUColorTargetDescription { Format = target };
        if (target == EffectsRenderer.Format)
            // Its shader says alpha 1, which there would mean that it shines.
            color.BlendState = new SDL.GPUColorTargetBlendState
            {
                EnableBlend = true,
                SrcColorBlendFactor = SDL.GPUBlendFactor.One, DstColorBlendFactor = SDL.GPUBlendFactor.Zero, ColorBlendOp = SDL.GPUBlendOp.Add,
                SrcAlphaBlendFactor = SDL.GPUBlendFactor.Zero, DstAlphaBlendFactor = SDL.GPUBlendFactor.Zero, AlphaBlendOp = SDL.GPUBlendOp.Add,
            };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState { FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None, EnableDepthClip = true },
            MultisampleState = new SDL.GPUMultisampleState { SampleCount = samples },
            DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = true },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1, DepthStencilFormat = depth, HasDepthStencilTarget = true },
        };
        _pipelines[target] = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(flag)");
    }

    /// <summary>Inside the 3D pass, after the meshes. Returns the number of draw calls.</summary>
    internal int Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, in Matrix4x4 viewProjection)
    {
        if (_flags.Count == 0) return 0;
        SDL.BindGPUGraphicsPipeline(pass, _pipelines[format]);
        var drawn = 0;
        foreach (var (picture, flag) in _flags)
        {
            if (!_assets.TryGet(picture, out var texture))
            {
                Rose.Log.Warn($"Skipping a flag with stale texture handle {picture}");
                continue;
            }
            var binding = new SDL.GPUTextureSamplerBinding { Texture = texture.Handle, Sampler = _sampler };
            SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
            var uniforms = flag;
            uniforms.ViewProj = viewProjection;
            SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FlagUniforms));
            SDL.DrawGPUPrimitives(pass, Columns * Rows * 6, 1, 0, 0);
            drawn++;
        }
        return drawn;
    }

    /// <summary>Free what it has on the graphics card.</summary>
    public void Dispose()
    {
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
    }
}
