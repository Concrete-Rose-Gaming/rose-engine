using Rose.Platform;
using SDL3;

namespace Rose.Gpu;

/// <summary>
/// Collects every upload for a frame and flushes them in a single copy pass, as the design doc asks:
/// "wrap that once and never think about it again". Uses one growable upload transfer buffer.
/// </summary>
public sealed unsafe class StagingUploader : IDisposable
{
    private readonly GpuDevice _device;
    private readonly List<Pending> _pending = new();
    private byte[] _scratch = new byte[64 * 1024];
    private int _used;
    private nint _transfer;
    private uint _transferSize;

    private readonly record struct Pending(bool IsTexture, nint Target, uint Mip, uint X, uint Y, uint Width, uint Height, uint DstOffset, int SrcOffset, int Length);

    public StagingUploader(GpuDevice device) => _device = device;

    public bool HasWork => _pending.Count > 0;

    public void UploadTexture(nint texture, uint mip, uint width, uint height, ReadOnlySpan<byte> pixels, uint x = 0, uint y = 0) =>
        Enqueue(new Pending(true, texture, mip, x, y, width, height, 0, 0, pixels.Length), pixels);

    public void UploadBuffer(nint buffer, uint dstOffset, ReadOnlySpan<byte> data) =>
        Enqueue(new Pending(false, buffer, 0, 0, 0, 0, 0, dstOffset, 0, data.Length), data);

    /// <summary>Drop queued uploads into a resource that is about to be released.</summary>
    public void Forget(nint target) => _pending.RemoveAll(p => p.Target == target);

    private void Enqueue(Pending p, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return;
        // Keep each region 16-byte aligned inside the transfer buffer.
        var offset = (_used + 15) & ~15;
        var needed = offset + data.Length;
        if (needed > _scratch.Length)
            Array.Resize(ref _scratch, Math.Max(needed, _scratch.Length * 2));
        data.CopyTo(_scratch.AsSpan(offset));
        _used = needed;
        _pending.Add(p with { SrcOffset = offset });
    }

    /// <summary>Record every queued upload into one copy pass on <paramref name="commandBuffer"/>.</summary>
    public void Flush(nint commandBuffer)
    {
        if (_pending.Count == 0) return;
        EnsureTransferBuffer((uint)_used);

        var map = Sdl.Check(SDL.MapGPUTransferBuffer(_device.Handle, _transfer, true), "SDL_MapGPUTransferBuffer");
        _scratch.AsSpan(0, _used).CopyTo(new Span<byte>((void*)map, _used));
        SDL.UnmapGPUTransferBuffer(_device.Handle, _transfer);

        var pass = Sdl.Check(SDL.BeginGPUCopyPass(commandBuffer), "SDL_BeginGPUCopyPass");
        foreach (var p in _pending)
        {
            if (p.IsTexture)
            {
                var src = new SDL.GPUTextureTransferInfo { TransferBuffer = _transfer, Offset = (uint)p.SrcOffset, PixelsPerRow = p.Width, RowsPerLayer = p.Height };
                var dst = new SDL.GPUTextureRegion { Texture = p.Target, MipLevel = p.Mip, X = p.X, Y = p.Y, W = p.Width, H = p.Height, D = 1 };
                SDL.UploadToGPUTexture(pass, in src, in dst, false);
            }
            else
            {
                var src = new SDL.GPUTransferBufferLocation { TransferBuffer = _transfer, Offset = (uint)p.SrcOffset };
                var dst = new SDL.GPUBufferRegion { Buffer = p.Target, Offset = p.DstOffset, Size = (uint)p.Length };
                SDL.UploadToGPUBuffer(pass, in src, in dst, false);
            }
        }
        SDL.EndGPUCopyPass(pass);
        _pending.Clear();
        _used = 0;
    }

    private void EnsureTransferBuffer(uint size)
    {
        if (_transfer != 0 && _transferSize >= size) return;
        if (_transfer != 0) SDL.ReleaseGPUTransferBuffer(_device.Handle, _transfer);
        _transferSize = Math.Max(size, Math.Max(_transferSize * 2, 64 * 1024));
        var info = new SDL.GPUTransferBufferCreateInfo { Usage = SDL.GPUTransferBufferUsage.Upload, Size = _transferSize };
        _transfer = Sdl.Check(SDL.CreateGPUTransferBuffer(_device.Handle, in info), "SDL_CreateGPUTransferBuffer");
    }

    public void Dispose()
    {
        if (_transfer == 0) return;
        SDL.ReleaseGPUTransferBuffer(_device.Handle, _transfer);
        _transfer = 0;
    }
}
