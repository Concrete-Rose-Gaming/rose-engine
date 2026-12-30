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
    // SDL 3.6's, which the bindings don't have yet.
    private const SDL.GPUShaderFormat Wgsl = (SDL.GPUShaderFormat)ShaderBlobFormat.Wgsl;

    private readonly Window _window;

    public nint Handle { get; private set; }
    public string Driver { get; }
    public ShaderBlobFormat ShaderFormat { get; }
    public SDL.GPUTextureFormat SwapchainFormat { get; }

    /// <param name="made">A device that is there already, which this then owns: in a browser making one takes a wait that C# can't do.</param>
    public GpuDevice(Window window, bool debug, nint made = 0)
    {
        _window = window;
        Handle = made != 0 ? made : Sdl.Check(SDL.CreateGPUDevice(SupportedFormats, debug, null), "SDL_CreateGPUDevice");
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
        if ((available & Wgsl) != 0) return ShaderBlobFormat.Wgsl;
        throw new InvalidOperationException($"GPU backend wants shader formats {available}; none are produced by Forge");
    }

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

    public void Dispose()
    {
        if (Handle == 0) return;
        SDL.WaitForGPUIdle(Handle);
        SDL.ReleaseWindowFromGPUDevice(Handle, _window.Handle);
        SDL.DestroyGPUDevice(Handle);
        Handle = 0;
    }
}
