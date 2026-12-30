using System.Runtime.InteropServices;
using SDL3;

namespace Rose.Forge;

/// <summary>
/// SDL_shadercross's native library was linked against sonames (libSDL3.so.0, libspirv-cross-c-shared.so.0)
/// and dlopens libdxcompiler.so by bare name; none of those are on the loader path when the libraries
/// come from NuGet. Preloading each by full path first satisfies those lookups by soname.
/// </summary>
internal static class NativeTools
{
    private static readonly Lock Gate = new();
    private static bool _shaderCrossReady;

    public static void EnsureShaderCross()
    {
        lock (Gate)
        {
            if (_shaderCrossReady) return;
            if (OperatingSystem.IsLinux())
            {
                foreach (var lib in new[] { "libSDL3.so", "libspirv-cross-c-shared.so" })
                    if (Find(lib) is { } path) NativeLibrary.Load(path);
            }
            if (!ShaderCross.Init()) throw new InvalidOperationException($"SDL_ShaderCross_Init failed: {SDL.GetError()}");
            _shaderCrossReady = true;
        }
    }

    private static string? Find(string fileName)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        string[] dirs = [AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native"),
            Path.Combine(AppContext.BaseDirectory, "runtimes", (OperatingSystem.IsLinux() ? "linux-" : OperatingSystem.IsMacOS() ? "osx-" : "win-") + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), "native")];
        return dirs.Select(d => Path.Combine(d, fileName)).FirstOrDefault(File.Exists);
    }

    /// <summary>Load DXC (and libdxil, which signs DXIL output) from the app's native folders.</summary>
    public static nint LoadDxc()
    {
        var (dxil, dxc) = OperatingSystem.IsWindows() ? ("dxil.dll", "dxcompiler.dll")
            : OperatingSystem.IsMacOS() ? ("libdxil.dylib", "libdxcompiler.dylib") : ("libdxil.so", "libdxcompiler.so");
        if (Find(dxil) is { } dxilPath) NativeLibrary.Load(dxilPath);
        var path = Find(dxc) ?? throw new DllNotFoundException(OperatingSystem.IsMacOS() ? "shaders cannot be compiled on a Mac yet, only on Windows and Linux" : $"{dxc} not found next to Forge; the Vortice.Dxc.Native package provides it");
        return NativeLibrary.Load(path);
    }
}
