namespace Rose.Formats;

public enum SoundCodec : byte { Wav = 1, Ogg = 2, Mp3 = 3, Flac = 4 }

/// <summary>
/// Compiled sound (.rsound): the sound file as it was made, checked, with how to play it. Sounds stay compressed on disk.
/// Layout (little endian): "RSND" u32 version, u8 codec, u8 stream (0 or 1), then u32 length and the sound file.
/// </summary>
public sealed class SoundFile
{
    public const uint Magic = 0x444E5352; // "RSND"
    public const uint Version = 1;

    public required SoundCodec Codec { get; init; }
    /// <summary>Unpack it while it plays (music), instead of all at once when it is loaded (short effects, which then start at once).</summary>
    public required bool Stream { get; init; }
    public required byte[] Data { get; init; }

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
