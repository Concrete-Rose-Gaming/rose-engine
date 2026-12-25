using Rose.Gpu;
using Rose.Platform;
using SDL3;

namespace Rose.Render;

/// <summary>A storage buffer of per-instance data, rewritten every frame and grown when it runs out.</summary>
internal sealed class InstanceBuffer(GpuDevice device, string name) : IDisposable
{
    private uint _capacity;

    public nint Handle { get; private set; }

    public void Upload(StagingUploader uploader, ReadOnlySpan<byte> data)
    {
        if (Handle == 0 || _capacity < data.Length)
        {
            Dispose();
            var capacity = Math.Max((uint)data.Length, Math.Max(_capacity * 2, 64 * 1024));
            var info = new SDL.GPUBufferCreateInfo { Usage = SDL.GPUBufferUsageFlags.GraphicsStorageRead, Size = capacity };
            Handle = Sdl.Check(SDL.CreateGPUBuffer(device.Handle, in info), $"SDL_CreateGPUBuffer({name})");
            _capacity = capacity;
        }
        uploader.UploadBuffer(Handle, 0, data);
    }

    public void Dispose()
    {
        if (Handle != 0) SDL.ReleaseGPUBuffer(device.Handle, Handle);
        Handle = 0;
    }
}
