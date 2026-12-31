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

    /// <summary>A queue for one graphics card.</summary>
    /// <param name="device">The graphics card.</param>
    public StagingUploader(GpuDevice device) => _device = device;

    /// <summary>Whether something waits to be uploaded.</summary>
    public bool HasWork => _pending.Count > 0;

    /// <summary>Queue pixels for a texture. They are copied, so the memory can be used again at once.</summary>
    /// <param name="texture">The SDL texture.</param>
    /// <param name="mip">Which of its sizes. 0 is the full one.</param>
    /// <param name="width">The width of the part to fill, in pixels.</param>
    /// <param name="height">The height of the part to fill, in pixels.</param>
    /// <param name="pixels">Its pixels, rows from the top.</param>
    /// <param name="x">The left edge of the part.</param>
    /// <param name="y">The top edge of the part.</param>
    public void UploadTexture(nint texture, uint mip, uint width, uint height, ReadOnlySpan<byte> pixels, uint x = 0, uint y = 0) =>
        Enqueue(new Pending(true, texture, mip, x, y, width, height, 0, 0, pixels.Length), pixels);

    /// <summary>Queue bytes for a buffer. They are copied, so the memory can be used again at once.</summary>
    /// <param name="buffer">The SDL buffer.</param>
    /// <param name="dstOffset">Where in the buffer they go, in bytes.</param>
    /// <param name="data">The bytes.</param>
    public void UploadBuffer(nint buffer, uint dstOffset, ReadOnlySpan<byte> data) =>
        Enqueue(new Pending(false, buffer, 0, 0, 0, 0, 0, dstOffset, 0, data.Length), data);

    /// <summary>Drop queued uploads into a resource that is about to be released.</summary>
    /// <param name="target">The SDL texture or buffer.</param>
    public void Forget(nint target) => _pending.RemoveAll(p => p.Target == target);

    private void Enqueue(Pending p, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return;
        // Keep each region 16-byte aligned inside the transfer buffer.
        var offset = (int)NextOffset(_used, data.Length);
        var needed = offset + data.Length;
        if (needed > _scratch.Length)
            Array.Resize(ref _scratch, (int)Math.Min(Array.MaxLength, Math.Max(needed, _scratch.Length * 2L)));
        data.CopyTo(_scratch.AsSpan(offset));
        _used = needed;
        _pending.Add(p with { SrcOffset = offset });
    }

    /// <summary>Where the next bytes go. Throws when they are more than one frame can take.</summary>
    internal static long NextOffset(int used, int length)
    {
        var offset = (used + 15L) & ~15L;
        return offset + length <= Array.MaxLength ? offset : throw new InvalidOperationException("More than 2 GB would go to the graphics card in one frame. Load less at once.");
    }

    /// <summary>What one big texture needed is not kept for the small things of every frame.</summary>
    private const int KeepAtMost = 64 * 1024 * 1024;

    /// <summary>Record every queued upload into one copy pass on <paramref name="commandBuffer"/>.</summary>
    /// <param name="commandBuffer">The SDL command buffer of this frame.</param>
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
        if (_scratch.Length > KeepAtMost) _scratch = new byte[64 * 1024];
        if (_transferSize > KeepAtMost) Dispose(); // SDL frees it once the card is done with it
    }

    private void EnsureTransferBuffer(uint size)
    {
        if (_transfer != 0 && _transferSize >= size) return;
        var bigger = Math.Max(size, Math.Max(_transferSize * 2, 64 * 1024));
        Dispose();
        var info = new SDL.GPUTransferBufferCreateInfo { Usage = SDL.GPUTransferBufferUsage.Upload, Size = bigger };
        _transfer = Sdl.Check(SDL.CreateGPUTransferBuffer(_device.Handle, in info), "SDL_CreateGPUTransferBuffer");
        _transferSize = bigger;
    }

    /// <summary>Free its memory on the graphics card.</summary>
    public void Dispose()
    {
        if (_transfer == 0) return;
        SDL.ReleaseGPUTransferBuffer(_device.Handle, _transfer);
        (_transfer, _transferSize) = (0, 0);
    }
}
