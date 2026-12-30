using System.Runtime.InteropServices;
using Rose.Formats;
using SDL3;

namespace Rose.Forge;

public sealed record ImportInput(string SourcePath, byte[] Source, MetaFile Meta);
public sealed record ImportOutput(byte[] Data, string Extension);

/// <summary>
/// Importers are pure functions of (source bytes, settings). Bump <see cref="Version"/> whenever the
/// output would change: that alone forces a reimport, no "delete the cache and pray".
/// </summary>
public interface IImporter
{
    string Name { get; }
    int Version { get; }
    AssetKind Kind { get; }
    bool Handles(string path);
    ImportOutput Import(ImportInput input);
    /// <summary>Other files the output depends on (e.g. shader includes). Their contents join the cache key.</summary>
    IEnumerable<string> Dependencies(ImportInput input) => [];
}

/// <summary>PNG to premultiplied RGBA8 (.rtex). Block compression (ASTC/BC7) arrives with the shipping milestone.</summary>
public sealed unsafe class TextureImporter : IImporter
{
    public string Name => "texture";
    public int Version => 1;
    public AssetKind Kind => AssetKind.Texture;
    public bool Handles(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    public ImportOutput Import(ImportInput input)
    {
        var setting = input.Meta.Get("premultiply", "true");
        if (!bool.TryParse(setting, out var premultiply))
            throw new FormatException($"premultiply must be true or false, got '{setting}'");
        CheckPngHeader(input.Source, input.SourcePath);
        var (w, h, rgba) = DecodePng(input.Source, input.SourcePath);
        if (premultiply) Premultiply(rgba);
        var file = new TextureFile
        {
            Format = premultiply ? TexturePixelFormat.Rgba8Premultiplied : TexturePixelFormat.Rgba8Straight,
            Width = w, Height = h, Mips = [rgba],
        };
        using var ms = new MemoryStream();
        file.Write(ms);
        return new ImportOutput(ms.ToArray(), ".rtex");
    }

    /// <summary>Reject oversized images from the IHDR before decoding allocates anything.</summary>
    internal static void CheckPngHeader(ReadOnlySpan<byte> png, string pathForErrors)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 24 || !png[..8].SequenceEqual(signature) || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException($"{pathForErrors}: not a PNG file");
        var w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png[16..]);
        var h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png[20..]);
        if (w == 0 || h == 0 || w > TextureFile.MaxDimension || h > TextureFile.MaxDimension)
            throw new InvalidDataException($"{pathForErrors}: {w}x{h} is outside the supported 1..{TextureFile.MaxDimension} per side");
    }

    internal static (int Width, int Height, byte[] Rgba) DecodePng(byte[] png, string pathForErrors)
    {
        fixed (byte* p = png)
        {
            var io = SDL.IOFromConstMem((nint)p, (nuint)png.Length);
            if (io == 0) throw new InvalidOperationException($"{pathForErrors}: {SDL.GetError()}");
            var surface = SDL.LoadPNGIO(io, true);
            if (surface == 0) throw new InvalidDataException($"{pathForErrors}: not a readable PNG ({SDL.GetError()})");
            try
            {
                // ABGR8888 is R,G,B,A byte order on little-endian, matching R8G8B8A8Unorm.
                var converted = SDL.ConvertSurface(surface, SDL.PixelFormat.ABGR8888);
                if (converted == 0) throw new InvalidOperationException($"{pathForErrors}: {SDL.GetError()}");
                try
                {
                    var s = Marshal.PtrToStructure<SDL.Surface>(converted);
                    var rgba = new byte[checked(s.Width * s.Height * 4)];
                    for (var y = 0; y < s.Height; y++)
                        new ReadOnlySpan<byte>((byte*)s.Pixels + y * s.Pitch, s.Width * 4).CopyTo(rgba.AsSpan(y * s.Width * 4));
                    return (s.Width, s.Height, rgba);
                }
                finally { SDL.DestroySurface(converted); }
            }
            finally { SDL.DestroySurface(surface); }
        }
    }

    internal static void Premultiply(Span<byte> rgba)
    {
        for (var i = 0; i < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            if (a == 255) continue;
            rgba[i] = (byte)((rgba[i] * a + 127) / 255);
            rgba[i + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
            rgba[i + 2] = (byte)((rgba[i + 2] * a + 127) / 255);
        }
    }
}

/// <summary>
/// HLSL to SPIR-V and DXIL via DXC, then MSL via SDL_shadercross (SPIRV-Cross), with the resource layout taken
/// from SPIR-V reflection and stored beside the bytecode. Stage comes from the name: *.vert.hlsl, *.frag.hlsl.
/// </summary>
public sealed unsafe class ShaderImporter : IImporter
{
    private static readonly Lock CompilerLock = new();

    public string Name => "shader";
    public int Version => 3;
    public AssetKind Kind => AssetKind.Shader;
    public bool Handles(string path) => path.EndsWith(".vert.hlsl", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".frag.hlsl", StringComparison.OrdinalIgnoreCase);

    public ImportOutput Import(ImportInput input)
    {
        var stage = input.SourcePath.EndsWith(".vert.hlsl", StringComparison.OrdinalIgnoreCase) ? ShaderStageKind.Vertex : ShaderStageKind.Fragment;
        var entry = input.Meta.Get("entry", "main");
        var crossStage = stage == ShaderStageKind.Vertex ? ShaderCross.ShaderStage.Vertex : ShaderCross.ShaderStage.Fragment;
        var source = System.Text.Encoding.UTF8.GetString(input.Source);
        var includeDir = Path.GetDirectoryName(Path.GetFullPath(input.SourcePath));

        lock (CompilerLock) // shadercross/DXC global state: compile one shader at a time
        {
            NativeTools.EnsureShaderCross();
            var profile = (stage == ShaderStageKind.Vertex ? "vs" : "ps") + "_6_0";
            // SDL_GPU's register/space convention is the same for D3D12 and (through DXC's default
            // register->binding mapping) Vulkan, so both compile straight from the authored HLSL.
            var spirv = CompileHlsl(source, Path.GetFullPath(input.SourcePath), entry, profile, includeDir, "-spirv", "-fspv-target-env=vulkan1.0");
            var dxil = CompileHlsl(source, Path.GetFullPath(input.SourcePath), entry, profile, includeDir);

            var resources = Reflect(spirv, input.SourcePath);
            var blobs = new List<ShaderBlob> { new(ShaderBlobFormat.Spirv, entry, spirv), new(ShaderBlobFormat.Dxil, entry, dxil) };

            var entryUtf8 = System.Text.Encoding.UTF8.GetBytes(entry + "\0");
            fixed (byte* code = spirv)
            fixed (byte* entryPtr = entryUtf8)
            {
                var info = new ShaderCross.SPIRVInfo { ByteCode = (nint)code, ByteCodeSize = (nuint)spirv.Length, Entrypoint = (nint)entryPtr, ShaderStage = crossStage };
                var msl = ShaderCross.TranspileMSLFromSPIRV(in info);
                if (msl == 0) throw new InvalidDataException($"MSL transpile failed: {SDL.GetError()}");
                try
                {
                    var mslText = Marshal.PtrToStringUTF8(msl)!;
                    // SPIRV-Cross renames 'main' because it is reserved in MSL.
                    blobs.Add(new(ShaderBlobFormat.Msl, entry == "main" ? "main0" : entry, System.Text.Encoding.UTF8.GetBytes(mslText)));
                }
                finally { SDL.Free(msl); }
            }

            if (Wgsl.Tool is { } naga)
                blobs.Add(new(ShaderBlobFormat.Wgsl, entry, Wgsl.From(naga, CompileHlsl(source, Path.GetFullPath(input.SourcePath), entry, profile, includeDir,
                    ["-spirv", "-fspv-target-env=vulkan1.0", .. Wgsl.Bindings(stage, resources.NumSamplers, resources.NumStorageBuffers, resources.NumUniformBuffers)]))));

            var file = new ShaderFile
            {
                Stage = stage,
                NumSamplers = resources.NumSamplers,
                NumStorageTextures = resources.NumStorageTextures,
                NumStorageBuffers = resources.NumStorageBuffers,
                NumUniformBuffers = resources.NumUniformBuffers,
                Blobs = blobs,
            };
            using var ms = new MemoryStream();
            file.Write(ms);
            return new ImportOutput(ms.ToArray(), ".rshader");
        }
    }

    private static readonly System.Text.RegularExpressions.Regex IncludeLine =
        new(@"^\s*#\s*include\s*[""<]([^"">]+)["">]", System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>Every file reachable through #include, resolved relative to the including file.</summary>
    public IEnumerable<string> Dependencies(ImportInput input)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Path, string Text)>();
        queue.Enqueue((Path.GetFullPath(input.SourcePath), System.Text.Encoding.UTF8.GetString(input.Source)));
        while (queue.Count > 0)
        {
            var (path, text) = queue.Dequeue();
            foreach (System.Text.RegularExpressions.Match m in IncludeLine.Matches(text))
            {
                var dep = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, m.Groups[1].Value));
                if (File.Exists(dep) && found.Add(dep))
                    queue.Enqueue((dep, File.ReadAllText(dep)));
            }
        }
        return found;
    }

    private static byte[] CompileHlsl(string source, string path, string entry, string profile, string? includeDir, params string[] extra)
    {
        var args = new List<string> { path, "-E", entry, "-T", profile, "-HV", "2021", "-Zpc" };
        // -Zpc: column-major packing (the HLSL default), stated explicitly because the engine relies on it.
        if (includeDir is not null) { args.Add("-I"); args.Add(includeDir); }
        args.AddRange(extra);
        try
        {
            return Rose.Forge.Dxc.Compile(System.Text.Encoding.UTF8.GetBytes(source), args);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"DXC {profile}{(extra.Length > 0 ? " " + string.Join(' ', extra) : "")}:\n{ex.Message}");
        }
    }

    private static ShaderCross.GraphicsShaderResourceInfo Reflect(byte[] spirv, string pathForErrors)
    {
        fixed (byte* code = spirv)
        {
            var meta = ShaderCross.ReflectGraphicsSPIRV((nint)code, (nuint)spirv.Length, 0);
            if (meta == 0) throw new InvalidDataException($"{pathForErrors}: SPIR-V reflection failed: {SDL.GetError()}");
            try { return ((ShaderCross.GraphicsShaderMetadata*)meta)->ResourceInfo; }
            finally { SDL.Free(meta); }
        }
    }
}
