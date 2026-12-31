using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// Owns the per-frame SDL_GPU sequence: acquire command buffer, flush uploads in one copy pass,
/// acquire swapchain, the 3D pass when there are meshes, the 2D pass (sprites, UI, overlays), submit.
/// Pass list is fixed and short on purpose.
/// </summary>
public sealed unsafe class Renderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly Window _window;
    private readonly AssetStore _assets;
    private readonly StagingUploader _uploader;
    private nint _vertexShader;
    private nint _fragmentShader;
    private nint _sampler, _smoothSampler;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    private readonly GrowingBuffer _spriteInstances;
    private readonly GrowingBuffer _uiInstances;
    private readonly nint[] _storageBinding = new nint[1];
    private readonly PresentFailures _failures = new();
    private MeshRenderer? _meshRenderer;
    private ModelRenderer? _modelRenderer;
    private EffectsRenderer? _effects;
    private BillboardRenderer? _billboardRenderer;

    /// <summary>3D meshes, drawn first, with a depth buffer. Frames without any skip the 3D pass entirely.</summary>
    public MeshBatch Meshes { get; }
    /// <summary>Imported 3D models (glTF through Forge), skinned and animated, drawn with the meshes.</summary>
    public ModelBatch Models { get; }
    /// <summary>Pictures on cloth in the wind, drawn with the meshes.</summary>
    public FlagRenderer Flags { get; }
    /// <summary>Pictures in the 3D world that face the camera, such as particles.</summary>
    public BillboardBatch Billboards { get; } = new();
    /// <summary>The light, its look (toon or realistic) and the distance haze that meshes and models are shaded with.</summary>
    public SceneLighting Lighting { get; } = new();
    /// <summary>What is done to the picture of the meshes, models and <see cref="Sprites"/>. Null leaves it as it is, and costs nothing.</summary>
    public PictureEffects? Effects { get; set; }
    /// <summary>Sprites in the world, seen through <see cref="Camera"/>, over the meshes.</summary>
    public SpriteBatch Sprites { get; } = new();
    /// <summary>Sprites on the screen: one unit is one pixel, (0,0) is the bottom-left corner, +y is up.</summary>
    public SpriteBatch Ui { get; } = new();
    /// <summary>Writes text into <see cref="Ui"/> or <see cref="Sprites"/>.</summary>
    public TextPainter Text { get; }
    /// <summary>Drawn after the sprites, in order. Managed through <see cref="GameContext.AddOverlay"/>.</summary>
    internal List<IOverlay> Overlays { get; } = new();
    /// <summary>Sprites submitted in the frame being built (before <see cref="EndFrame"/>), or in the last one after it.</summary>
    public int SpritesLastFrame { get; private set; }
    /// <summary>Every color target format a frame can be drawn into: the swapchain and the capture target.</summary>
    public IReadOnlyList<SDL.GPUTextureFormat> TargetFormats => [_device.SwapchainFormat, CaptureFormat];
    /// <summary>The graphics card.</summary>
    public GpuDevice Device => _device;
    /// <summary>What the world is seen through. Change it to look elsewhere.</summary>
    public Camera Camera { get; } = new();
    /// <summary>The colour where nothing is drawn.</summary>
    public Vector4 ClearColor { get; set; } = new(0.08f, 0.07f, 0.10f, 1f);
    /// <summary>How many calls to the graphics card the last frame took. Fewer is faster.</summary>
    public int DrawCallsLastFrame { get; private set; }
    /// <summary>How long the last <see cref="EndFrame"/> took, and how much of that was waiting for the screen and the graphics card, in seconds.</summary>
    public (double Total, double Waiting) TimeLastFrame { get; private set; }
    /// <summary>The size the last frame's game picture was drawn at, in pixels: the window, or <see cref="View"/>.</summary>
    public (int Width, int Height) Viewport { get; private set; }

    /// <summary>
    /// The part of the window the game is drawn into, in pixels from the top-left; null for all of it. An editor sets
    /// it to the space between its panels. Overlays always cover the whole window.
    /// </summary>
    public (int X, int Y, int Width, int Height)? View { get; set; }

    /// <summary>The size the next frame's game picture will be drawn at, in pixels.</summary>
    public (int Width, int Height) ViewSize => _into ?? (View is { } v ? (v.Width, v.Height) : _window.SizeInPixels);
    private (int Width, int Height)? _into;

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        public uint Pad0, Pad1, Pad2;
    }

    /// <summary>A renderer for a window. The engine makes the one that a game uses.</summary>
    /// <param name="device">The graphics card.</param>
    /// <param name="window">The window to draw in.</param>
    /// <param name="assets">Where shaders and textures come from.</param>
    /// <param name="uploader">Takes data to the graphics card.</param>
    public Renderer(GpuDevice device, Window window, AssetStore assets, StagingUploader uploader)
    {
        _device = device;
        _window = window;
        _assets = assets;
        _uploader = uploader;
        _spriteInstances = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "sprites");
        _uiInstances = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "ui");
        Text = new TextPainter(device, assets, uploader);
        Meshes = new MeshBatch(device, uploader);
        Models = new ModelBatch(device, uploader);
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/sprite.vert"), "sprite.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/sprite.frag"), "sprite.frag");
            _sampler = CreateSampler(device, SDL.GPUFilter.Nearest);
            _smoothSampler = CreateSampler(device, SDL.GPUFilter.Linear);
            // Create pipelines up front so nothing that can fail runs inside an open render pass.
            Pipeline(device.SwapchainFormat);
            Pipeline(CaptureFormat);
            Pipeline(EffectsRenderer.Format);
            _effects = new EffectsRenderer(device, assets, TargetFormats);
            Flags = new FlagRenderer(device, assets);
            _modelRenderer = new ModelRenderer(device, assets, uploader);
            _meshRenderer = new MeshRenderer(device, assets, TargetFormats, Flags, _modelRenderer, _billboardRenderer = new BillboardRenderer(device, assets));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private const SDL.GPUTextureFormat CaptureFormat = SDL.GPUTextureFormat.R8G8B8A8Unorm;

    internal static nint CreateSampler(GpuDevice device, SDL.GPUFilter filter)
    {
        var samplerInfo = new SDL.GPUSamplerCreateInfo
        {
            // Nearest for sprites, which are pixel art at 128 px (filtering is a per-asset setting later); linear for text.
            MinFilter = filter,
            MagFilter = filter,
            MipmapMode = SDL.GPUSamplerMipmapMode.Nearest,
            AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge,
            AddressModeW = SDL.GPUSamplerAddressMode.ClampToEdge,
            MaxLod = 1000f, // allow every uploaded mip to be sampled
        };
        return Sdl.Check(SDL.CreateGPUSampler(device.Handle, in samplerInfo), "SDL_CreateGPUSampler");
    }

    /// <summary>What is drawn has its colour multiplied by its alpha already, and lies over what is there.</summary>
    internal static SDL.GPUColorTargetBlendState Over(SDL.GPUTextureFormat target) => new()
    {
        EnableBlend = true,
        SrcColorBlendFactor = SDL.GPUBlendFactor.One,
        DstColorBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
        ColorBlendOp = SDL.GPUBlendOp.Add,
        // With effects, alpha is how brightly what is behind shines, and this only hides it.
        SrcAlphaBlendFactor = target == EffectsRenderer.Format ? SDL.GPUBlendFactor.Zero : SDL.GPUBlendFactor.One,
        DstAlphaBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
        AlphaBlendOp = SDL.GPUBlendOp.Add,
    };

    /// <summary>Pipelines are immutable and expensive: create once per target format and cache.</summary>
    private nint Pipeline(SDL.GPUTextureFormat target)
    {
        if (_pipelines.TryGetValue(target, out var p)) return p;
        var color = new SDL.GPUColorTargetDescription { Format = target, BlendState = Over(target) };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState { FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1 },
        };
        p = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(sprite)");
        _pipelines[target] = p;
        return p;
    }

    /// <summary>
    /// Render everything collected this frame. When <paramref name="capturePath"/> is set the same
    /// frame is also drawn to an offscreen RGBA target and written as a PNG (used by smoke tests).
    /// Returns false when there was no swapchain image to present to (window minimized or hidden).
    /// </summary>
    /// <param name="capturePath">The PNG file to write, or null.</param>
    public bool EndFrame(string? capturePath = null)
    {
        var began = Stopwatch.GetTimestamp();
        var waited = TimeSpan.Zero;
        var cmd = Sdl.Check(SDL.AcquireGPUCommandBuffer(_device.Handle), "SDL_AcquireGPUCommandBuffer");
        var submitted = false;
        try
        {
            Build();
            foreach (var overlay in Overlays) overlay.Upload(_uploader);
            SpritesLastFrame = Sprites.Count;
            _uploader.Flush(cmd);

            var waits = Stopwatch.GetTimestamp();
            SdlException? problem = null;
            if (!SDL.WaitAndAcquireGPUSwapchainTexture(cmd, _window.Handle, out var swapchain, out var sw, out var sh))
            {
                // What was flushed has to get there all the same, so the frame goes on without a picture.
                problem = new SdlException("SDL_WaitAndAcquireGPUSwapchainTexture");
                swapchain = 0;
            }
            waited = Stopwatch.GetElapsedTime(waits);

            DrawCallsLastFrame = 0;
            if (swapchain != 0)
            {
                DrawPass(cmd, swapchain, _device.SwapchainFormat, sw, sh);
            }

            var (w, h) = swapchain != 0 ? (sw, sh) : ToUInt(_window.SizeInPixels);
            if (capturePath is not null && w > 0 && h > 0)
            {
                submitted = true; // Capture submits (or cancels) the command buffer itself
                Capture(cmd, w, h, capturePath);
            }
            else
            {
                if (capturePath is not null) Rose.Log.Warn("Frame capture skipped: the window has no size (minimized?)");
                submitted = true;
                if (!SDL.SubmitGPUCommandBuffer(cmd)) problem ??= new SdlException("SDL_SubmitGPUCommandBuffer");
            }
            if (problem is null) _failures.Worked();
            else _failures.Failed(problem);
            return swapchain != 0 && problem is null;
        }
        catch when (!submitted)
        {
            // Never leave a recorded command buffer dangling. (A buffer that acquired a swapchain
            // image can't be cancelled; SDL then reports the error and we still rethrow ours.)
            SDL.CancelGPUCommandBuffer(cmd);
            throw;
        }
        finally
        {
            Clear();
            _assets.FreeRemoved();
            TimeLastFrame = (Stopwatch.GetElapsedTime(began).TotalSeconds, waited.TotalSeconds);
        }
    }

    private void Build()
    {
        Sprites.Build();
        if (Sprites.Count > 0) _spriteInstances.Upload(_uploader, MemoryMarshal.AsBytes(Sprites.Instances));
        Ui.Build();
        if (Ui.Count > 0) _uiInstances.Upload(_uploader, MemoryMarshal.AsBytes(Ui.Instances));
        Meshes.Build();
        _meshRenderer!.Upload(_uploader, Meshes);
        Models.Build();
        _modelRenderer!.Upload(_uploader, Models);
        Billboards.Build(Camera);
        _billboardRenderer!.Upload(_uploader, Billboards);
    }

    private void Clear()
    {
        Sprites.Clear();
        Ui.Clear();
        Text.Trim();
        Meshes.Clear();
        Models.Clear();
        Billboards.Clear();
        Flags.Clear();
    }

    /// <summary>
    /// A texture to draw pictures into with <see cref="DrawInto(Handle{Texture}, Action)"/>, which sprites and
    /// <see cref="Surface"/>s can show like any other. What is in it is not defined before that. <see cref="RemoveTarget"/> it when done.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="name">What to call it in errors.</param>
    public Handle<Texture> CreateTarget(int width, int height, string name = "picture") => _assets.Add(Texture.CreateTarget(_device, width, height, name));

    /// <summary>Free a texture from <see cref="CreateTarget"/>. Not after something that shows it was submitted in the same frame.</summary>
    /// <param name="target">What <see cref="CreateTarget"/> gave.</param>
    public void RemoveTarget(Handle<Texture> target)
    {
        if (!_assets.Get(target).IsTarget) throw new ArgumentException($"{target} was not made by CreateTarget", nameof(target));
        _assets.Remove(target);
    }

    /// <summary>As <see cref="DrawInto(Texture, Action)"/>, for a texture from <see cref="CreateTarget"/>. Nothing drawn may show the texture itself.</summary>
    /// <param name="target">What <see cref="CreateTarget"/> gave.</param>
    /// <param name="draw">Draws the picture.</param>
    public void DrawInto(Handle<Texture> target, Action draw) => DrawInto(_assets.Get(target), draw);

    /// <summary>
    /// Draw a picture into a texture from <see cref="Texture.CreateTarget"/>, right away. <paramref name="draw"/> sets the camera
    /// and the clear colour and submits what to draw, as for a frame; the camera, colour, light and effects of the frame are put back
    /// after it. Do this before anything is submitted for the frame itself.
    /// </summary>
    /// <param name="target">The texture to draw into.</param>
    /// <param name="draw">Draws the picture.</param>
    public void DrawInto(Texture target, Action draw)
    {
        if (!target.IsTarget) throw new ArgumentException($"'{target.Name}' was not made to be drawn into", nameof(target));
        if (Sprites.Count + Ui.Count + Meshes.Count + Models.Count + Flags.Count + Billboards.Count > 0) throw new InvalidOperationException("draw into textures before anything else in a frame");
        var (camera, clear, light, view, viewport, into, effects) = (Camera.Copy(), ClearColor, Lighting.Copy(), View, Viewport, _into, Effects);
        nint cmd = 0;
        try
        {
            (View, _into, Effects) = (null, (target.Width, target.Height), null);
            draw();
            cmd = Sdl.Check(SDL.AcquireGPUCommandBuffer(_device.Handle), "SDL_AcquireGPUCommandBuffer");
            Build();
            _uploader.Flush(cmd);
            DrawPass(cmd, target.Handle, CaptureFormat, (uint)target.Width, (uint)target.Height, picture: true);
            var done = cmd;
            cmd = 0;
            Sdl.Check(SDL.SubmitGPUCommandBuffer(done), "SDL_SubmitGPUCommandBuffer");
        }
        finally
        {
            if (cmd != 0) SDL.CancelGPUCommandBuffer(cmd);
            Clear();
            Camera.Set(camera);
            Lighting.Set(light);
            (ClearColor, View, Viewport, _into, Effects) = (clear, view, viewport, into, effects);
        }
    }

    private static (uint, uint) ToUInt((int W, int H) s) => ((uint)s.W, (uint)s.H);

    private void DrawPass(nint cmd, nint target, SDL.GPUTextureFormat format, uint width, uint height, bool picture = false)
    {
        var view = ClampView(width, height);
        Viewport = (view.W, view.H);
        var has3D = Meshes.Count > 0 || Models.Count > 0 || Flags.Count > 0 || Billboards.Count > 0;
        var effects = Effects is { DoNothing: false } e ? e : null;
        if (effects is not null)
        {
            // The world goes into a picture as big as the view, and that with its effects into the target.
            var world = _effects!.Begin((uint)view.W, (uint)view.H);
            DrawWorld(cmd, world, EffectsRenderer.Format, (uint)view.W, (uint)view.H, new SDL.Rect { W = view.W, H = view.H }, has3D, picture: true);
            DrawCallsLastFrame += _effects.Steps(cmd, effects) + _effects.Glow(cmd, effects) + 1;
        }
        else DrawWorld(cmd, target, format, width, height, view, has3D, picture);

        var colorTarget = new SDL.GPUColorTargetInfo
        {
            Texture = target,
            ClearColor = new SDL.FColor { R = ClearColor.X, G = ClearColor.Y, B = ClearColor.Z, A = ClearColor.W },
            LoadOp = effects is not null ? SDL.GPULoadOp.Clear : SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store,
        };
        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, (nint)(&colorTarget), 1, 0), "SDL_BeginGPURenderPass(screen)");
        SetView(pass, view);
        if (effects is not null) _effects!.Draw(cmd, pass, format, effects);
        DrawSprites(cmd, pass, format, Ui, _uiInstances, Rose.Projection.OrthoOffCenter(0, view.W, 0, view.H, -1000f, 1000f));
        SetView(pass, new SDL.Rect { W = (int)width, H = (int)height });
        if (!picture) foreach (var overlay in Overlays) overlay.Draw(cmd, pass, format, width, height);
        SDL.EndGPURenderPass(pass);
    }

    /// <summary>The meshes, models and flags, and the sprites over them.</summary>
    private void DrawWorld(nint cmd, nint target, SDL.GPUTextureFormat format, uint width, uint height, SDL.Rect view, bool has3D, bool picture)
    {
        if (has3D) DrawCallsLastFrame += _meshRenderer!.Draw(cmd, target, format, width, height, view, Meshes, Models, _modelRenderer!, Flags, Billboards, _billboardRenderer!, Camera, Lighting, ClearColor, picture);
        var colorTarget = new SDL.GPUColorTargetInfo
        {
            Texture = target,
            ClearColor = new SDL.FColor { R = ClearColor.X, G = ClearColor.Y, B = ClearColor.Z, A = format == EffectsRenderer.Format ? 0 : ClearColor.W },
            LoadOp = has3D ? SDL.GPULoadOp.Load : SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store,
        };
        var pass = Sdl.Check(SDL.BeginGPURenderPass(cmd, (nint)(&colorTarget), 1, 0), "SDL_BeginGPURenderPass");
        SetView(pass, view);
        DrawSprites(cmd, pass, format, Sprites, _spriteInstances, Camera.ViewProjection(view.W, view.H));
        SDL.EndGPURenderPass(pass);
    }

    /// <summary><see cref="View"/> kept inside the target, and never empty (a zero-sized viewport is an error).</summary>
    private SDL.Rect ClampView(uint width, uint height)
    {
        if (View is not { } v) return new SDL.Rect { W = (int)width, H = (int)height };
        var x = Math.Clamp(v.X, 0, (int)width - 1);
        var y = Math.Clamp(v.Y, 0, (int)height - 1);
        return new SDL.Rect { X = x, Y = y, W = Math.Clamp(v.Width, 1, (int)width - x), H = Math.Clamp(v.Height, 1, (int)height - y) };
    }

    /// <summary>Point an open render pass at a rectangle of its target.</summary>
    internal static void SetView(nint pass, SDL.Rect view)
    {
        var viewport = new SDL.GPUViewport { X = view.X, Y = view.Y, W = view.W, H = view.H, MinDepth = 0, MaxDepth = 1 };
        SDL.SetGPUViewport(pass, in viewport);
        SDL.SetGPUScissor(pass, in view);
    }

    private void DrawSprites(nint cmd, nint pass, SDL.GPUTextureFormat format, SpriteBatch sprites, GrowingBuffer instances, Matrix4x4 viewProjection)
    {
        if (sprites.Count == 0) return;
        SDL.BindGPUGraphicsPipeline(pass, Pipeline(format));
        _storageBinding[0] = instances.Handle;
        SDL.BindGPUVertexStorageBuffers(pass, 0, _storageBinding, 1);
        var uniforms = new FrameUniforms { ViewProj = viewProjection };
        foreach (var batch in sprites.Batches)
        {
            if (!_assets.TryGet(batch.Texture, out var texture))
            {
                Rose.Log.Warn($"Skipping {batch.Count} sprite(s) with stale texture handle {batch.Texture}");
                continue;
            }
            var binding = new SDL.GPUTextureSamplerBinding { Texture = texture.Handle, Sampler = texture.Smooth ? _smoothSampler : _sampler };
            SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
            uniforms.BaseInstance = (uint)batch.First;
            SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
            SDL.DrawGPUPrimitives(pass, 6, (uint)batch.Count, 0, 0);
            DrawCallsLastFrame++;
        }
    }

    private void Capture(nint cmd, uint width, uint height, string path)
    {
        const SDL.GPUTextureFormat format = CaptureFormat;
        nint target = 0, download = 0;
        var submitted = false;
        try
        {
            var texInfo = new SDL.GPUTextureCreateInfo
            {
                Type = SDL.GPUTextureType.TextureType2D,
                Format = format,
                Usage = SDL.GPUTextureUsageFlags.ColorTarget | SDL.GPUTextureUsageFlags.Sampler,
                Width = width, Height = height, LayerCountOrDepth = 1, NumLevels = 1,
            };
            target = Sdl.Check(SDL.CreateGPUTexture(_device.Handle, in texInfo), "SDL_CreateGPUTexture(capture)");
            var dlInfo = new SDL.GPUTransferBufferCreateInfo { Usage = SDL.GPUTransferBufferUsage.Download, Size = checked(width * height * 4) };
            download = Sdl.Check(SDL.CreateGPUTransferBuffer(_device.Handle, in dlInfo), "SDL_CreateGPUTransferBuffer(capture)");

            DrawPass(cmd, target, format, width, height);
            var copy = Sdl.Check(SDL.BeginGPUCopyPass(cmd), "SDL_BeginGPUCopyPass(capture)");
            var region = new SDL.GPUTextureRegion { Texture = target, W = width, H = height, D = 1 };
            var dst = new SDL.GPUTextureTransferInfo { TransferBuffer = download, PixelsPerRow = width, RowsPerLayer = height };
            SDL.DownloadFromGPUTexture(copy, in region, in dst);
            SDL.EndGPUCopyPass(copy);

            submitted = true;
            var fence = Sdl.Check(SDL.SubmitGPUCommandBufferAndAcquireFence(cmd), "SDL_SubmitGPUCommandBufferAndAcquireFence");
            var fences = stackalloc nint[1] { fence };
            SDL.WaitForGPUFences(_device.Handle, true, (nint)fences, 1);
            SDL.ReleaseGPUFence(_device.Handle, fence);

            var map = Sdl.Check(SDL.MapGPUTransferBuffer(_device.Handle, download, false), "SDL_MapGPUTransferBuffer(capture)");
            try
            {
                var surface = Sdl.Check(SDL.CreateSurfaceFrom((int)width, (int)height, SDL.PixelFormat.ABGR8888, map, (int)width * 4), "SDL_CreateSurfaceFrom");
                try
                {
                    var dir = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (dir is not null) Directory.CreateDirectory(dir);
                    Sdl.Check(SDL.SavePNG(surface, path), "SDL_SavePNG");
                }
                finally { SDL.DestroySurface(surface); }
            }
            finally { SDL.UnmapGPUTransferBuffer(_device.Handle, download); }
        }
        catch when (!submitted)
        {
            SDL.CancelGPUCommandBuffer(cmd);
            throw;
        }
        finally
        {
            if (download != 0) SDL.ReleaseGPUTransferBuffer(_device.Handle, download);
            if (target != 0) SDL.ReleaseGPUTexture(_device.Handle, target);
        }
    }

    /// <summary>Free everything it has on the graphics card. The engine does this at the end.</summary>
    public void Dispose()
    {
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        _spriteInstances.Dispose();
        _uiInstances.Dispose();
        _meshRenderer?.Dispose();
        _meshRenderer = null;
        _modelRenderer?.Dispose();
        _modelRenderer = null;
        _billboardRenderer?.Dispose();
        _billboardRenderer = null;
        _effects?.Dispose();
        _effects = null;
        Models?.DisposeAll();
        Flags?.Dispose();
        Meshes.DisposeAll();
        if (_sampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _sampler);
        if (_smoothSampler != 0) SDL.ReleaseGPUSampler(_device.Handle, _smoothSampler);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
        _sampler = _smoothSampler = _vertexShader = _fragmentShader = 0;
    }
}
