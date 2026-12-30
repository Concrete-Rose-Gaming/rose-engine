namespace Rose.Formats;

/// <summary>What a shader works on.</summary>
public enum ShaderStageKind : uint
{
    /// <summary>Places the corners of what is drawn.</summary>
    Vertex = 0,
    /// <summary>Colours its pixels.</summary>
    Fragment = 1,
}

/// <summary>Bytecode format tags. Values match SDL_GPUShaderFormat bits so they pass straight through.</summary>
[Flags]
public enum ShaderBlobFormat : uint
{
    /// <summary>None.</summary>
    None = 0,
    /// <summary>For Vulkan, on Linux and Windows.</summary>
    Spirv = 1 << 1,
    /// <summary>For older Direct3D.</summary>
    Dxbc = 1 << 2,
    /// <summary>For Direct3D 12, on Windows.</summary>
    Dxil = 1 << 3,
    /// <summary>For Metal on a Mac, as source.</summary>
    Msl = 1 << 4,
    /// <summary>For Metal on a Mac, compiled.</summary>
    MetalLib = 1 << 5,
}

/// <summary>A shader compiled for one kind of graphics system.</summary>
/// <param name="Format">Which kind.</param>
/// <param name="EntryPoint">The name of the function it begins with.</param>
/// <param name="Code">The compiled code.</param>
public sealed record ShaderBlob(ShaderBlobFormat Format, string EntryPoint, byte[] Code);

/// <summary>
/// Compiled shader (.rshader): every backend's bytecode plus the resource layout recorded from
/// reflection at build time, so pipeline creation can assert rather than draw a blank screen.
/// Layout: "RSHD" u32 version, u32 stage, u32 samplers, u32 storageTextures, u32 storageBuffers,
/// u32 uniformBuffers, u32 blobCount, then per blob: u32 format, utf8 entry, u32 len, bytes.
/// </summary>
public sealed class ShaderFile
{
    /// <summary>The first four bytes of a compiled shader file.</summary>
    public const uint Magic = 0x44485352; // "RSHD"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;

    /// <summary>What it works on.</summary>
    public required ShaderStageKind Stage { get; init; }
    /// <summary>How many textures it reads with a sampler.</summary>
    public required uint NumSamplers { get; init; }
    /// <summary>How many textures it reads directly.</summary>
    public required uint NumStorageTextures { get; init; }
    /// <summary>How many storage buffers it reads.</summary>
    public required uint NumStorageBuffers { get; init; }
    /// <summary>How many blocks of numbers it gets from the program.</summary>
    public required uint NumUniformBuffers { get; init; }
    /// <summary>The same shader for each kind of graphics system.</summary>
    public required IReadOnlyList<ShaderBlob> Blobs { get; init; }

    /// <summary>The shader for one kind of graphics system, or null when it was not compiled for that.</summary>
    /// <param name="format">Which kind.</param>
    public ShaderBlob? Find(ShaderBlobFormat format) => Blobs.FirstOrDefault(b => b.Format == format);

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Stage);
        w.Write(NumSamplers);
        w.Write(NumStorageTextures);
        w.Write(NumStorageBuffers);
        w.Write(NumUniformBuffers);
        w.Write((uint)Blobs.Count);
        foreach (var b in Blobs)
        {
            w.Write((uint)b.Format);
            var entry = System.Text.Encoding.UTF8.GetBytes(b.EntryPoint);
            w.Write((uint)entry.Length);
            w.Write(entry);
            w.Write((uint)b.Code.Length);
            w.Write(b.Code);
        }
    }

    /// <summary>Read a compiled shader. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static ShaderFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RSHD file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RSHD version {version} unsupported (want {Version})");
        var stage = (ShaderStageKind)r.U32();
        var samplers = r.U32();
        var storageTextures = r.U32();
        var storageBuffers = r.U32();
        var uniformBuffers = r.U32();
        var count = r.U32();
        if (count > 16) throw new InvalidDataException("Too many shader blobs");
        var blobs = new List<ShaderBlob>((int)count);
        for (var i = 0; i < count; i++)
        {
            var format = (ShaderBlobFormat)r.U32();
            var entry = r.Utf8();
            var code = r.Bytes(r.Length()).ToArray();
            blobs.Add(new ShaderBlob(format, entry, code));
        }
        return new ShaderFile
        {
            Stage = stage, NumSamplers = samplers, NumStorageTextures = storageTextures,
            NumStorageBuffers = storageBuffers, NumUniformBuffers = uniformBuffers, Blobs = blobs,
        };
    }
}
