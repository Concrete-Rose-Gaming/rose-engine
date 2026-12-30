using Rose.Formats;
using Rose.Platform;
using SDL3;

namespace Rose.Gpu;

/// <summary>
/// The SDL_GPU device plus the window it presents to. Picks the bytecode format the active backend
/// wants (SPIR-V on Vulkan, DXIL on D3D12, MSL on Metal) so shader loading never has to ask.
/// </summary>
public sealed unsafe class GpuDevice : IDisposable
{
    private const SDL.GPUShaderFormat SupportedFormats =
        SDL.GPUShaderFormat.SPIRV | SDL.GPUShaderFormat.DXIL | SDL.GPUShaderFormat.MSL;

    private readonly Window _window;

    /// <summary>The SDL device, for calls of your own.</summary>
    public nint Handle { get; private set; }
    /// <summary>Which graphics system it runs on, such as vulkan.</summary>
    public string Driver { get; }
    /// <summary>Which kind of compiled shader it takes.</summary>
    public ShaderBlobFormat ShaderFormat { get; }
    /// <summary>The colour format of the window.</summary>
    public SDL.GPUTextureFormat SwapchainFormat { get; }

    /// <summary>Open the graphics card for a window. Throws an <see cref="SdlException"/> when that fails.</summary>
    /// <param name="window">The window to draw in.</param>
    /// <param name="debug">Let the driver check every call. Slow.</param>
    public GpuDevice(Window window, bool debug)
    {
        _window = window;
        Handle = Sdl.Check(SDL.CreateGPUDevice(SupportedFormats, debug, null), "SDL_CreateGPUDevice");
        try
        {
            Sdl.Check(SDL.ClaimWindowForGPUDevice(Handle, window.Handle), "SDL_ClaimWindowForGPUDevice");
            Driver = SDL.GetGPUDeviceDriver(Handle) ?? "unknown";
            ShaderFormat = PickFormat(SDL.GetGPUShaderFormats(Handle));
            SwapchainFormat = SDL.GetGPUSwapchainTextureFormat(Handle, window.Handle);
        }
        catch
        {
            SDL.DestroyGPUDevice(Handle);
            Handle = 0;
            throw;
        }
    }

    private static ShaderBlobFormat PickFormat(SDL.GPUShaderFormat available)
    {
        if ((available & SDL.GPUShaderFormat.SPIRV) != 0) return ShaderBlobFormat.Spirv;
        if ((available & SDL.GPUShaderFormat.DXIL) != 0) return ShaderBlobFormat.Dxil;
        if ((available & SDL.GPUShaderFormat.MSL) != 0) return ShaderBlobFormat.Msl;
        throw new InvalidOperationException($"GPU backend wants shader formats {available}; none are produced by Forge");
    }

    /// <summary>Put a shader on the graphics card.</summary>
    /// <param name="shader">The shader as Forge built it.</param>
    /// <param name="debugName">What to call it in an error.</param>
    /// <returns>The SDL shader. Release it when it is no longer needed.</returns>
    public nint CreateShader(ShaderFile shader, string debugName)
    {
        var blob = shader.Find(ShaderFormat)
            ?? throw new InvalidOperationException($"Shader '{debugName}' has no {ShaderFormat} bytecode. Rebuild content with Forge.");
        var entry = System.Text.Encoding.UTF8.GetBytes(blob.EntryPoint + "\0");
        fixed (byte* code = blob.Code)
        fixed (byte* entryPtr = entry)
        {
            var info = new SDL.GPUShaderCreateInfo
            {
                CodeSize = (nuint)blob.Code.Length,
                Code = (nint)code,
                _entrypoint = (nint)entryPtr, // set the raw field: the binding's string setter leaks a native copy
                Format = (SDL.GPUShaderFormat)blob.Format,
                Stage = shader.Stage == ShaderStageKind.Vertex ? SDL.GPUShaderStage.Vertex : SDL.GPUShaderStage.Fragment,
                NumSamplers = shader.NumSamplers,
                NumStorageTextures = shader.NumStorageTextures,
                NumStorageBuffers = shader.NumStorageBuffers,
                NumUniformBuffers = shader.NumUniformBuffers,
            };
            var handle = SDL.CreateGPUShader(Handle, in info);
            if (handle == 0) throw new SdlException($"SDL_CreateGPUShader({debugName})");
            return handle;
        }
    }

    /// <summary>Wait until the graphics card is done, and let go of it.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        SDL.WaitForGPUIdle(Handle);
        SDL.ReleaseWindowFromGPUDevice(Handle, _window.Handle);
        SDL.DestroyGPUDevice(Handle);
        Handle = 0;
    }
}
