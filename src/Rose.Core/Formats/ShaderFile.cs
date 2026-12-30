namespace Rose.Formats;

public enum ShaderStageKind : uint { Vertex = 0, Fragment = 1 }

/// <summary>Bytecode format tags. Values match SDL_GPUShaderFormat bits so they pass straight through.</summary>
[Flags]
public enum ShaderBlobFormat : uint
{
    None = 0,
    Spirv = 1 << 1,
    Dxbc = 1 << 2,
    Dxil = 1 << 3,
    Msl = 1 << 4,
    MetalLib = 1 << 5,
    Wgsl = 1 << 6,
}

public sealed record ShaderBlob(ShaderBlobFormat Format, string EntryPoint, byte[] Code);

/// <summary>
/// Compiled shader (.rshader): every backend's bytecode plus the resource layout recorded from
/// reflection at build time, so pipeline creation can assert rather than draw a blank screen.
/// Layout: "RSHD" u32 version, u32 stage, u32 samplers, u32 storageTextures, u32 storageBuffers,
/// u32 uniformBuffers, u32 blobCount, then per blob: u32 format, utf8 entry, u32 len, bytes.
/// </summary>
public sealed class ShaderFile
{
    public const uint Magic = 0x44485352; // "RSHD"
    public const uint Version = 1;

    public required ShaderStageKind Stage { get; init; }
    public required uint NumSamplers { get; init; }
    public required uint NumStorageTextures { get; init; }
    public required uint NumStorageBuffers { get; init; }
    public required uint NumUniformBuffers { get; init; }
    public required IReadOnlyList<ShaderBlob> Blobs { get; init; }

    public ShaderBlob? Find(ShaderBlobFormat format) => Blobs.FirstOrDefault(b => b.Format == format);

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
