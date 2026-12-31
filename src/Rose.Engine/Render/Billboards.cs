using System.Numerics;
using System.Runtime.InteropServices;
using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>
/// Pictures in the 3D world that always face the camera, such as particles. Solid things hide them, and with what else is
/// see-through they are drawn in the order of how far each group is.
/// </summary>
public sealed class BillboardBatch
{
    private SpriteInstance[] _things = new SpriteInstance[256], _sorted = new SpriteInstance[256];
    private float[] _depths = new float[256];
    private int[] _order = new int[256];
    private readonly List<Group> _groups = new();
    private int _count;

    internal readonly record struct Group(Handle<Texture> Texture, int First, int Count, Vector3 Middle, bool Sort);

    /// <summary>How many were drawn in this frame so far.</summary>
    public int Count => _count;
    internal IReadOnlyList<Group> Groups => _groups;
    internal ReadOnlySpan<SpriteInstance> Instances => _sorted.AsSpan(0, _count);

    /// <summary>
    /// Draw a group with the same texture. As for sprites, colours are premultiplied, so one without alpha adds its light to what is
    /// behind it. <paramref name="middle"/> is where the group counts to be, next to others and see-through models.
    /// </summary>
    /// <param name="sort">Whether the order within the group matters, which it does not for things that only add light.</param>
    /// <param name="texture">The picture that they all have.</param>
    /// <param name="things">Where each one is, how big, and its colour.</param>
    /// <param name="middle">Where the group counts to be, next to others that are see-through.</param>
    public void Draw(Handle<Texture> texture, ReadOnlySpan<SpriteInstance> things, Vector3 middle, bool sort = true)
    {
        if (!texture.IsValid) throw new ArgumentException("Invalid texture handle", nameof(texture));
        if (things.Length == 0) return;
        if (_count + things.Length > _things.Length) Array.Resize(ref _things, Math.Max(_things.Length * 2, _count + things.Length));
        things.CopyTo(_things.AsSpan(_count));
        _groups.Add(new Group(texture, _count, things.Length, middle, sort));
        _count += things.Length;
    }

    internal void Build(Camera camera)
    {
        if (_count == 0) return;
        if (_sorted.Length < _things.Length) (_sorted, _depths, _order) = (new SpriteInstance[_things.Length], new float[_things.Length], new int[_things.Length]);
        var forward = camera.Forward;
        foreach (var g in _groups)
        {
            if (!g.Sort)
            {
                _things.AsSpan(g.First, g.Count).CopyTo(_sorted.AsSpan(g.First));
                continue;
            }
            for (var i = g.First; i < g.First + g.Count; i++) (_order[i], _depths[i]) = (i, -Vector3.Dot(_things[i].Position, forward));
            Array.Sort(_depths, _order, g.First, g.Count);
            for (var i = g.First; i < g.First + g.Count; i++) _sorted[i] = _things[_order[i]];
        }
    }

    internal void Clear()
    {
        _count = 0;
        _groups.Clear();
    }
}

/// <summary>Draws a <see cref="BillboardBatch"/> inside the 3D pass, among what is see-through.</summary>
internal sealed unsafe class BillboardRenderer : IDisposable
{
    private readonly GpuDevice _device;
    private readonly AssetStore _assets;
    private readonly nint _vertexShader, _fragmentShader, _smooth, _sharp;
    private readonly Dictionary<SDL.GPUTextureFormat, nint> _pipelines = new();
    private readonly GrowingBuffer _instances;
    private readonly nint[] _storage = new nint[1];

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameUniforms
    {
        public Matrix4x4 ViewProj;
        public Vector4 Right, Up;
        public uint BaseInstance, Pad0, Pad1, Pad2;
    }

    public BillboardRenderer(GpuDevice device, AssetStore assets)
    {
        (_device, _assets) = (device, assets);
        _instances = new GrowingBuffer(device, SDL.GPUBufferUsageFlags.GraphicsStorageRead, "billboards");
        try
        {
            _vertexShader = device.CreateShader(assets.LoadShader("Engine/Shaders/billboard.vert"), "billboard.vert");
            _fragmentShader = device.CreateShader(assets.LoadShader("Engine/Shaders/billboard.frag"), "billboard.frag");
            _smooth = Renderer.CreateSampler(device, SDL.GPUFilter.Linear);
            _sharp = Renderer.CreateSampler(device, SDL.GPUFilter.Nearest);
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
        if (_pipelines.ContainsKey(target)) return;
        var color = new SDL.GPUColorTargetDescription { Format = target, BlendState = Renderer.Over(target) };
        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = _vertexShader,
            FragmentShader = _fragmentShader,
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            RasterizerState = new SDL.GPURasterizerState { FillMode = SDL.GPUFillMode.Fill, CullMode = SDL.GPUCullMode.None, EnableDepthClip = true },
            MultisampleState = new SDL.GPUMultisampleState { SampleCount = samples },
            DepthStencilState = new SDL.GPUDepthStencilState { CompareOp = SDL.GPUCompareOp.Less, EnableDepthTest = true, EnableDepthWrite = false },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (nint)(&color), NumColorTargets = 1, DepthStencilFormat = depth, HasDepthStencilTarget = true },
        };
        _pipelines[target] = Sdl.Check(SDL.CreateGPUGraphicsPipeline(_device.Handle, in info), "SDL_CreateGPUGraphicsPipeline(billboard)");
    }

    public void Upload(StagingUploader uploader, BillboardBatch billboards)
    {
        if (billboards.Count > 0) _instances.Upload(uploader, MemoryMarshal.AsBytes(billboards.Instances));
    }

    public bool Draw(nint cmd, nint pass, SDL.GPUTextureFormat format, in Matrix4x4 viewProjection, BillboardBatch.Group group, Camera camera)
    {
        if (!_assets.TryGet(group.Texture, out var texture))
        {
            Rose.Log.Warn($"Skipping {group.Count} billboard(s) with stale texture handle {group.Texture}");
            return false;
        }
        SDL.BindGPUGraphicsPipeline(pass, _pipelines[format]);
        _storage[0] = _instances.Handle;
        SDL.BindGPUVertexStorageBuffers(pass, 0, _storage, 1);
        var binding = new SDL.GPUTextureSamplerBinding { Texture = texture.Handle, Sampler = texture.Smooth ? _smooth : _sharp };
        SDL.BindGPUFragmentSamplers(pass, 0, (nint)(&binding), 1);
        var uniforms = new FrameUniforms
        {
            ViewProj = viewProjection, BaseInstance = (uint)group.First,
            Right = new(Vector3.Transform(Vector3.UnitX, camera.Rotation), 0), Up = new(Vector3.Transform(Vector3.UnitY, camera.Rotation), 0),
        };
        SDL.PushGPUVertexUniformData(cmd, 0, (nint)(&uniforms), (uint)sizeof(FrameUniforms));
        SDL.DrawGPUPrimitives(pass, 6, (uint)group.Count, 0, 0);
        return true;
    }

    public void Dispose()
    {
        foreach (var p in _pipelines.Values) SDL.ReleaseGPUGraphicsPipeline(_device.Handle, p);
        _pipelines.Clear();
        _instances.Dispose();
        foreach (var s in new[] { _smooth, _sharp })
            if (s != 0) SDL.ReleaseGPUSampler(_device.Handle, s);
        if (_vertexShader != 0) SDL.ReleaseGPUShader(_device.Handle, _vertexShader);
        if (_fragmentShader != 0) SDL.ReleaseGPUShader(_device.Handle, _fragmentShader);
    }
}
