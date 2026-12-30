namespace Rose.Formats;

/// <summary>One asset in a folder of built content.</summary>
/// <param name="Id">Its id, which stays the same when it is renamed.</param>
/// <param name="Kind">What kind of asset it is.</param>
/// <param name="Name">What it is called, such as <c>Game/player</c>.</param>
/// <param name="File">Its file in the folder.</param>
/// <param name="ContentHash">Changes when what is in it changes.</param>
/// <param name="Bytes">How big the file is.</param>
public sealed record ManifestEntry(AssetId Id, AssetKind Kind, string Name, string File, string ContentHash, long Bytes);

/// <summary>
/// Built/manifest.bin: every compiled asset, its stable id, logical name, output file and content hash.
/// The running game polls this file's timestamp for hot reload (later milestone) and reloads entries
/// whose hash changed.
/// Layout: "RMAN" u32 version, u32 count, then per entry: 16-byte guid, u8 kind, utf8 name,
/// utf8 file, utf8 hash, u32 lo bytes, u32 hi bytes.
/// </summary>
public sealed class Manifest
{
    /// <summary>The first four bytes of a compiled manifest file.</summary>
    public const uint Magic = 0x4E414D52; // "RMAN"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;
    /// <summary>What a manifest is called in its folder.</summary>
    public const string FileName = "manifest.bin";

    /// <summary>Every asset in the folder.</summary>
    public List<ManifestEntry> Entries { get; } = new();

    /// <summary>The entry of an asset, or null when it is not in the folder.</summary>
    /// <param name="id">The id of the asset.</param>
    public ManifestEntry? Find(AssetId id) => Entries.FirstOrDefault(e => e.Id == id);

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)Entries.Count);
        Span<byte> guid = stackalloc byte[16];
        foreach (var e in Entries)
        {
            e.Id.Value.TryWriteBytes(guid);
            w.Write(guid);
            w.Write((byte)e.Kind);
            WriteString(w, e.Name);
            WriteString(w, e.File);
            WriteString(w, e.ContentHash);
            w.Write((uint)(e.Bytes & 0xFFFFFFFF));
            w.Write((uint)(e.Bytes >> 32));
        }
    }

    private static void WriteString(BinaryWriter w, string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        w.Write((uint)bytes.Length);
        w.Write(bytes);
    }

    /// <summary>Read a compiled manifest. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static Manifest Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not a manifest file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"Manifest version {version} unsupported (want {Version})");
        var count = r.U32();
        var m = new Manifest();
        for (var i = 0; i < count; i++)
        {
            var id = new AssetId(new Guid(r.Bytes(16)));
            var kind = (AssetKind)r.U8();
            var name = r.Utf8();
            var file = r.Utf8();
            var hash = r.Utf8();
            long lo = r.U32(), hi = r.U32();
            m.Entries.Add(new ManifestEntry(id, kind, name, file, hash, lo | (hi << 32)));
        }
        return m;
    }
}
