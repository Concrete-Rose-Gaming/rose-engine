using Rose.Platform;
using SDL3;

namespace Rose.Gpu;

/// <summary>A buffer on the graphics card that is filled anew every frame, and replaced by a bigger one when it runs out.</summary>
internal sealed class GrowingBuffer(GpuDevice device, SDL.GPUBufferUsageFlags usage, string name) : IDisposable
{
    private uint _capacity;

    public nint Handle { get; private set; }

    public void Upload(StagingUploader uploader, ReadOnlySpan<byte> data)
    {
        if (Handle == 0 || _capacity < data.Length)
        {
            var capacity = Math.Max((uint)data.Length, Math.Max(_capacity * 2, 64 * 1024));
            // Nothing is left to free twice if there is no room for the bigger one.
            uploader.Forget(Handle);
            Dispose();
            var info = new SDL.GPUBufferCreateInfo { Usage = usage, Size = capacity };
            Handle = Sdl.Check(SDL.CreateGPUBuffer(device.Handle, in info), $"SDL_CreateGPUBuffer({name})");
            _capacity = capacity;
        }
        uploader.UploadBuffer(Handle, 0, data);
    }

    public void Dispose()
    {
        if (Handle != 0) SDL.ReleaseGPUBuffer(device.Handle, Handle);
        (Handle, _capacity) = (0, 0);
    }
}
