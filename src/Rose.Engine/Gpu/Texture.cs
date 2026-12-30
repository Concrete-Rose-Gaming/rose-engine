using Rose.Formats;
using Rose.Platform;
using SDL3;

namespace Rose.Gpu;

/// <summary>A GPU texture. Game code only ever sees a <see cref="Handle{T}"/> to one of these.</summary>
public sealed class Texture : IDisposable
{
    private readonly nint _device;

    /// <summary>The SDL texture, for calls of your own. 0 after it was freed.</summary>
    public nint Handle { get; private set; }
    /// <summary>The width in pixels.</summary>
    public int Width { get; }
    /// <summary>The height in pixels.</summary>
    public int Height { get; }
    /// <summary>What it is called in errors.</summary>
    public string Name { get; }
    /// <summary>Blend between its pixels when it is drawn bigger, smaller or turned. Off for pixel art, on for letters.</summary>
    internal bool Smooth { get; private init; }

    private Texture(nint device, nint handle, int width, int height, string name)
    {
        _device = device;
        Handle = handle;
        Width = width;
        Height = height;
        Name = name;
    }

    /// <summary>Create the GPU texture and queue its pixels on the uploader.</summary>
    /// <param name="device">The graphics card.</param>
    /// <param name="uploader">Takes the pixels to it.</param>
    /// <param name="file">The picture as Forge built it.</param>
    /// <param name="name">What to call it in errors.</param>
    /// <param name="smooth">Blend the pixels when it is drawn bigger, in place of sharp squares.</param>
    public static Texture Create(GpuDevice device, StagingUploader uploader, TextureFile file, string name, bool smooth = false) => Create(device, uploader, file, name, forSprites: true, smooth);

    /// <summary>As <see cref="Create(GpuDevice, StagingUploader, TextureFile, string, bool)"/>; textures not drawn as sprites (models) may keep straight alpha.</summary>
    internal static Texture Create(GpuDevice device, StagingUploader uploader, TextureFile file, string name, bool forSprites, bool smooth = false)
    {
        if (forSprites && file.Format == TexturePixelFormat.Rgba8Straight)
            Rose.Log.Warn($"Texture '{name}' has straight alpha; sprites blend as premultiplied and will show dark fringes");
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D,
            Format = SDL.GPUTextureFormat.R8G8B8A8Unorm,
            Usage = SDL.GPUTextureUsageFlags.Sampler,
            Width = (uint)file.Width,
            Height = (uint)file.Height,
            LayerCountOrDepth = 1,
            NumLevels = (uint)file.Mips.Length,
            SampleCount = SDL.GPUSampleCount.SampleCount1,
        };
        var handle = Sdl.Check(SDL.CreateGPUTexture(device.Handle, in info), $"SDL_CreateGPUTexture({name})");
        var texture = new Texture(device.Handle, handle, file.Width, file.Height, name) { Smooth = smooth };
        for (var mip = 0; mip < file.Mips.Length; mip++)
        {
            var w = Math.Max(1, file.Width >> mip);
            var h = Math.Max(1, file.Height >> mip);
            uploader.UploadTexture(handle, (uint)mip, (uint)w, (uint)h, file.Mips[mip]);
        }
        return texture;
    }

    /// <summary>A texture to fill in piece by piece with <see cref="StagingUploader.UploadTexture"/>. What is not filled in is not defined.</summary>
    internal static Texture CreateEmpty(GpuDevice device, int width, int height, string name, bool smooth)
    {
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D,
            Format = SDL.GPUTextureFormat.R8G8B8A8Unorm,
            Usage = SDL.GPUTextureUsageFlags.Sampler,
            Width = (uint)width, Height = (uint)height, LayerCountOrDepth = 1, NumLevels = 1,
            SampleCount = SDL.GPUSampleCount.SampleCount1,
        };
        return new Texture(device.Handle, Sdl.Check(SDL.CreateGPUTexture(device.Handle, in info), $"SDL_CreateGPUTexture({name})"), width, height, name) { Smooth = smooth };
    }

    /// <summary>A texture to draw pictures into with <see cref="Render.Renderer.DrawInto(Texture, Action)"/>, and to show like any other.</summary>
    /// <param name="device">The graphics card.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="name">What to call it in errors.</param>
    public static Texture CreateTarget(GpuDevice device, int width, int height, string name)
    {
        var info = new SDL.GPUTextureCreateInfo
        {
            Type = SDL.GPUTextureType.TextureType2D,
            Format = SDL.GPUTextureFormat.R8G8B8A8Unorm,
            Usage = SDL.GPUTextureUsageFlags.Sampler | SDL.GPUTextureUsageFlags.ColorTarget,
            Width = (uint)width, Height = (uint)height, LayerCountOrDepth = 1, NumLevels = 1,
            SampleCount = SDL.GPUSampleCount.SampleCount1,
        };
        return new Texture(device.Handle, Sdl.Check(SDL.CreateGPUTexture(device.Handle, in info), $"SDL_CreateGPUTexture({name})"), width, height, name) { Smooth = true, IsTarget = true };
    }

    internal bool IsTarget { get; private init; }

    /// <summary>Free it on the graphics card.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        SDL.ReleaseGPUTexture(_device, Handle);
        Handle = 0;
    }
}
