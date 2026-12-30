using System.Diagnostics;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>
/// Shaders for browsers (WebGPU takes only WGSL text), for the browser trial. naga, a program of the wgpu project
/// (cargo install naga-cli), translates them from SPIR-V; they are made only when ROSE_NAGA says where it is.
/// </summary>
internal static class Wgsl
{
    public static string? Tool => Environment.GetEnvironmentVariable("ROSE_NAGA") is { Length: > 0 } path ? path : null;

    /// <summary>
    /// DXC's arguments that number resources the way SDL's WebGPU backend wants: in one group, each texture followed by its
    /// sampler, then the storage buffers; uniforms in the next group. (SDL's Vulkan backend has a texture and its sampler share a number.)
    /// </summary>
    public static IEnumerable<string> Bindings(ShaderStageKind stage, uint samplers, uint storageBuffers, uint uniforms)
    {
        var space = stage == ShaderStageKind.Vertex ? 0 : 2;
        for (var i = 0; i < samplers; i++)
        {
            foreach (var part in (string[])["-fvk-bind-register", $"t{i}", $"{space}", $"{2 * i}", $"{space}"]) yield return part;
            foreach (var part in (string[])["-fvk-bind-register", $"s{i}", $"{space}", $"{2 * i + 1}", $"{space}"]) yield return part;
        }
        for (var i = 0; i < storageBuffers; i++)
            foreach (var part in (string[])["-fvk-bind-register", $"t{samplers + i}", $"{space}", $"{2 * samplers + i}", $"{space}"]) yield return part;
        for (var i = 0; i < uniforms; i++)
            foreach (var part in (string[])["-fvk-bind-register", $"b{i}", $"{space + 1}", $"{i}", $"{space + 1}"]) yield return part;
    }

    public static byte[] From(string naga, byte[] spirv)
    {
        var folder = Directory.CreateTempSubdirectory("rose-wgsl");
        try
        {
            var (from, to) = (Path.Combine(folder.FullName, "shader.spv"), Path.Combine(folder.FullName, "shader.wgsl"));
            File.WriteAllBytes(from, spirv);
            // SDL turns the picture the right way up itself, so naga must not.
            var start = new ProcessStartInfo(naga, ["--keep-coordinate-space", from, to]) { RedirectStandardError = true, RedirectStandardOutput = true };
            using var run = Process.Start(start)!;
            var said = run.StandardOutput.ReadToEndAsync();
            var problem = run.StandardError.ReadToEnd();
            run.WaitForExit();
            if (run.ExitCode != 0) throw new InvalidDataException($"naga could not make WGSL:\n{problem}{said.Result}");
            // Textures may be read inside an if, as on every other system. WebGPU refuses that unless told.
            return System.Text.Encoding.UTF8.GetBytes("diagnostic(off, derivative_uniformity);\n" + File.ReadAllText(to));
        }
        finally { folder.Delete(recursive: true); }
    }
}
