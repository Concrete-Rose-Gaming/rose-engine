using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// What is done to the picture of the world after it is drawn: glow, colours, darker corners. The screen's own things
/// (<see cref="Renderer.Ui"/>) and overlays come after it and are not changed.
/// </summary>
public sealed class PictureEffects
{
    /// <summary>How much light spills over from what is bright. 0 is none.</summary>
    public float Glow { get; set; }
    /// <summary>How bright something on the screen has to be to glow. At 1 only surfaces that are brighter than the screen can show do.</summary>
    public float GlowFrom { get; set; } = 0.9f;
    /// <summary>How far the glow reaches, 0 to 1.</summary>
    public float GlowSize { get; set; } = 0.6f;
    public float Brightness { get; set; } = 1;
    /// <summary>1 changes nothing, 0 is all grey, and more makes dark darker and bright brighter.</summary>
    public float Contrast { get; set; } = 1;
    /// <summary>1 changes nothing, 0 is black and white, and more makes colours stronger.</summary>
    public float Saturation { get; set; } = 1;
    /// <summary>Multiplies every colour.</summary>
    public Vector3 Tint { get; set; } = Vector3.One;
    /// <summary>How much the corners turn into <see cref="CornerColor"/>. 0 is not at all.</summary>
    public float Corners { get; set; }
    public Vector3 CornerColor { get; set; }

    /// <summary>With these settings the picture stays as it is, so nothing has to be done.</summary>
    public bool DoNothing => Glow <= 0 && Brightness == 1 && Contrast == 1 && Saturation == 1 && Tint == Vector3.One && Corners <= 0;
}

/// <summary>Draws the world into a picture of its own, and that with its <see cref="PictureEffects"/> into the frame.</summary>
internal sealed unsafe class EffectsRenderer : IDisposable
{
    /// <summary>
    /// The world is drawn in this when it has effects, and in nothing else, so pipelines for it can count on that. Its alpha is
    /// how much brighter than the screen a surface is.
    /// </summary>
    public const SDL.GPUTextureFormat Format = SDL.GPUTextureFormat.R16G16B16A16Float;
    private const int MostSteps = 7, MostSizes = 4;

    private readonly GpuDevice _device;
    private readonly nint _vertexShader, _glowShader, _effectsShader, _sampler;
    private readonly nint _step, _spread;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    /// <summary>The size used last is at the end.</summary>
    private readonly List<Pictures> _pictures = new();

    private sealed class Pictures
    {
        public (uint Width, uint Height) Size;
        public nint World;
        /// <summary>For the glow, each half the size of the one before.</summary>
        public readonly List<(nint Texture, uint Width, uint Height)> Steps = new();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GlowUniforms
    {
        public Vector2 Texel;
        public float Step, From, Spread, Pad0, Pad1, Pad2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EffectsUniforms
    {
        public Vector4 Tint, Look, Corners;
    }

    public EffectsRenderer(GpuDevice device, AssetStore assets, IReadOnlyList<SDL.GPUTextureFormat> targets)
    {
        _device = device;
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/screen.vert"), "screen.vert");
            _glowShader = device.CreateShader(assets.LoadShader("Engine/Shaders/glow.frag"), "glow.frag");
            _effectsShader = device.CreateShader(assets.LoadShader("Engine/Shaders/effects.frag"), "effects.frag");
            var sampler = new SDL.GPUSamplerCreateInfo
            {
                MinFilter = SDL.GPUFilter.Linear, MagFilter = SDL.GPUFilter.Linear, MipmapMode = SDL.GPUSamplerMipmapMode.Nearest,
                AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeW = SDL.GPUSamplerAddressMode.ClampToEdge,
            };
            _sampler = Sdl.Check(SDL.CreateGPUSampler(device.Handle, in sampler), "SDL_CreateGPUSampler(effects)");
            _step = Pipeline(Format, _glowShader, default);
            _spread = Pipeline(Format, _glowShader, new SDL.GPUColorTargetBlendState
            {
                EnableBlend = true,
                SrcColorBlendFactor = SDL.GPUBlendFactor.SrcAlpha, DstColorBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha, ColorBlendOp = SDL.GPUBlendOp.Add,
                SrcAlphaBlendFactor = SDL.GPUBlendFactor.One, DstAlphaBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha, AlphaBlendOp = SDL.GPUBlendOp.Add,
            });
            foreach (var target in targets) _pipelines.TryAdd(target, Pipeline(target, _effectsShader, default));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private nint Pipeline(SDL.GPUTextureFormat target, nint fragment, SDL.GPUColorTargetBlendState blend)
    {
        var color = new SDL.GPUColorTargetDescription { Format = target, BlendState = blend };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = fragment,
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState { FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1 },
        };
        return Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(effects)");
    }

    private nint Create(uint width, uint height)
    {
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D, Format = Format, Usage = SDL.GPUTextureUsageFlags.ColorTarget | SDL.GPUTextureUsageFlags.Sampler,
            Width = width, Height = height, LayerCountOrDepth = 1, NumLevels = 1, SampleCount = SDL.GPUSampleCount.SampleCount1,
        };
        return Sdl.Check(SDL.CreateGPUTexture(_device.Handle, in info), "SDL_CreateGPUTexture(effects)");
    }

    /// <summary>The texture to draw the world into, whose size the picture will have.</summary>
    public nint Begin(uint width, uint height)
    {
        var i = _pictures.FindIndex(p => p.Size == (width, height));
        Pictures pictures;
        if (i >= 0)
        {
            pictures = _pictures[i];
            _pictures.RemoveAt(i);
        }
        else
        {
            if (_pictures.Count == MostSizes)
            {
                Release(_pictures[0]);
                _pictures.RemoveAt(0);
            }
            pictures = new Pictures { Size = (width, height) };
        }
        _pictures.Add(pictures);
        if (pictures.World == 0) pictures.World = Create(width, height);
        return pictures.World;
    }

    /// <summary>What glows in the world just drawn, spread out. Outside a render pass. Returns the number of draw calls.</summary>
    public int Glow(nint cmd, PictureEffects effects)
    {
        if (effects.Glow <= 0) return 0;
        var pictures = _pictures[^1];
        if (pictures.Steps.Count == 0)
        {
            var (w, h) = pictures.Size;
            do
            {
                (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
                pictures.Steps.Add((Create(w, h), w, h));
            }
            while (pictures.Steps.Count < MostSteps && Math.Min(w, h) > 8);
        }
        var steps = pictures.Steps;
        var from = Math.Clamp(effects.GlowFrom, 0, 1);
        for (var i = 0; i < steps.Count; i++)
        {
            var (source, width, height) = i == 0 ? (pictures.World, pictures.Size.Width, pictures.Size.Height) : steps[i - 1];
            Pass(cmd, _step, steps[i].Texture, source, new GlowUniforms { Texel = new(1f / width, 1f / height), Step = i == 0 ? 0 : 1, From = from }, SDL.GPULoadOp.DontCare);
        }
        var spread = float.Lerp(0.3f, 0.85f, Math.Clamp(effects.GlowSize, 0, 1));
        for (var i = steps.Count - 1; i > 0; i--)
        {
            var (source, width, height) = steps[i];
            Pass(cmd, _spread, steps[i - 1].Texture, source, new GlowUniforms { Texel = new(1f / width, 1f / height), Step = 2, Spread = spread }, SDL.GPULoadOp.Load);
        }
        return steps.Count * 2 - 1;
    }

    private void Pass(nint cmd, nint pipeline, nint target, nint source, GlowUniforms uniforms, SDL.GPULoadOp load)
    {
        var color = new SDL.GPUColorTargetInfo { Texture = target, LoadOp = load, StoreOp = SDL.GPUStoreOp.Store };
        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, (nint)(&color), 1, 0), "SDL_BeginGPURenderPass(glow)");
        SDL.BindGPUGraphicsPipeline(pass, pipeline);
        var binding = new SDL.GPUTextureSamplerBinding { Texture = source, Sampler = _sampler };
        SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
        SDL.PushGPUFragmentUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(GlowUniforms));
        SDL.DrawGPUPrimitives(pass, 3, 1, 0, 0);
        SDL.EndGPURenderPass(pass);
    }

    /// <summary>Inside a render pass that is already pointed at where the picture goes: the world with its effects.</summary>
    public void Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, PictureEffects effects)
    {
        var pictures = _pictures[^1];
        SDL.BindGPUGraphicsPipeline(pass, _pipelines[format]);
        var bindings = stackalloc SDL.GPUTextureSamplerBinding[2];
        bindings[0] = new() { Texture = pictures.World, Sampler = _sampler };
        bindings[1] = new() { Texture = effects.Glow > 0 ? pictures.Steps[0].Texture : pictures.World, Sampler = _sampler };
        SDL.BindGPUFragmentSamplers(pass, 0, (nint)bindings, 2);
        var uniforms = new EffectsUniforms
        {
            Tint = new(effects.Tint, MathF.Max(effects.Brightness, 0)),
            Look = new(MathF.Max(effects.Contrast, 0), MathF.Max(effects.Saturation, 0), Math.Clamp(effects.Corners, 0, 1), MathF.Max(effects.Glow, 0) * 3), // spread out as it is, there is little of it in any one place
            Corners = new(effects.CornerColor, pictures.Size.Width / (float)pictures.Size.Height),
        };
        SDL.PushGPUFragmentUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(EffectsUniforms));
        SDL.DrawGPUPrimitives(pass, 3, 1, 0, 0);
    }

    private void Release(Pictures pictures)
    {
        if (pictures.World != 0) SDL.ReleaseGPUTexture(_device.Handle, pictures.World);
        foreach (var (texture, _, _) in pictures.Steps) SDL.ReleaseGPUTexture(_device.Handle, texture);
        pictures.World = 0;
        pictures.Steps.Clear();
    }

    public void Dispose()
    {
        foreach (var p in _pictures) Release(p);
        _pictures.Clear();
        foreach (var p in _pipelines.Values.Append(_step).Append(_spread))
            if (p != 0) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        foreach (var s in new[] { _vertexShader, _glowShader, _effectsShader })
            if (s != 0) SDL.ReleaseGPUShader(_device.Handle, s);
    }
}
