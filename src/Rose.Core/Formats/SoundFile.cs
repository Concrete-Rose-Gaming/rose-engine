namespace Rose.Formats;

/// <summary>How a sound is stored.</summary>
public enum SoundCodec : byte
{
    /// <summary>Every sample as it is, for short sounds.</summary>
    Wav = 1,
    /// <summary>Ogg Vorbis: small, for music and long sounds.</summary>
    Ogg = 2,
    /// <summary>MP3: small, for music and long sounds.</summary>
    Mp3 = 3,
    /// <summary>FLAC: smaller, and nothing is lost.</summary>
    Flac = 4,
}

/// <summary>
/// Compiled sound (.rsound): the sound file as it was made, checked, with how to play it. Sounds stay compressed on disk.
/// Layout (little endian): "RSND" u32 version, u8 codec, u8 stream (0 or 1), then u32 length and the sound file.
/// </summary>
public sealed class SoundFile
{
    /// <summary>The first four bytes of a compiled sound file.</summary>
    public const uint Magic = 0x444E5352; // "RSND"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;

    /// <summary>How the sound is stored.</summary>
    public required SoundCodec Codec { get; init; }
    /// <summary>Unpack it while it plays (music), instead of all at once when it is loaded (short effects, which then start at once).</summary>
    public required bool Stream { get; init; }
    /// <summary>The sound file as it was.</summary>
    public required byte[] Data { get; init; }

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((byte)Codec);
        w.Write((byte)(Stream ? 1 : 0));
        w.Write((uint)Data.Length);
        w.Write(Data);
    }

    /// <summary>Read a compiled sound. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static SoundFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RSND file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RSND version {version} unsupported (want {Version})");
        var codec = (SoundCodec)r.U8();
        if (codec is < SoundCodec.Wav or > SoundCodec.Flac) throw new InvalidDataException($"Unknown sound codec {(byte)codec}");
        var stream = r.U8();
        if (stream > 1) throw new InvalidDataException($"Bad stream flag {stream}");
        var bytes = r.Bytes(r.Length()).ToArray();
        if (r.Remaining != 0) throw new InvalidDataException($"{r.Remaining} stray bytes after the sound");
        return new SoundFile { Codec = codec, Stream = stream == 1, Data = bytes };
    }
}
