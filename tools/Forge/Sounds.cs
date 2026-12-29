using System.Buffers.Binary;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>
/// WAV, Ogg Vorbis, MP3 and FLAC to .rsound. The sound itself is kept as it is; what is checked here is that the game will be
/// able to play it, so a wrong file is an error in the build and not silence in the game.
/// Setting: <c>stream = auto|true|false</c>, whether it is unpacked while it plays (auto: when the file is over 256 KB).
/// </summary>
public sealed class SoundImporter : IImporter
{
    public const int StreamOver = 256 * 1024;
    public const int MaxBytes = 64 * 1024 * 1024;

    public string Name => "sound";
    public int Version => 1;
    public AssetKind Kind => AssetKind.Sound;
    public bool Handles(string path) => Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".ogg" or ".mp3" or ".flac";

    public ImportOutput Import(ImportInput input)
    {
        if (input.Source.Length > MaxBytes) throw new InvalidDataException($"the sound is {input.Source.Length / (1024 * 1024)} MB, more than {MaxBytes / (1024 * 1024)}. Save it as Ogg Vorbis.");
        var stream = input.Meta.Get("stream", "auto") switch
        {
            "auto" => input.Source.Length > StreamOver,
            "true" => true,
            "false" => false,
            var other => throw new FormatException($"stream must be auto, true or false, got '{other}'"),
        };
        using var ms = new MemoryStream();
        new SoundFile { Codec = Check(input.Source), Stream = stream, Data = input.Source }.Write(ms);
        return new ImportOutput(ms.ToArray(), ".rsound");
    }

    /// <summary>What kind of sound the bytes are, whatever the file is called. Throws when it is none the engine plays.</summary>
    internal static SoundCodec Check(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 12 && d[..4].SequenceEqual("RIFF"u8) && d.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            CheckWav(d);
            return SoundCodec.Wav;
        }
        if (d.StartsWith("OggS"u8))
        {
            // The first page holds the codec's own header, after 27 bytes and one more for each segment.
            var first = d.Length > 27 ? 27 + d[26] : d.Length;
            var head = first < d.Length ? d[first..] : default;
            if (head.StartsWith("\u0001vorbis"u8)) return SoundCodec.Ogg;
            throw new InvalidDataException(head.StartsWith("OpusHead"u8) ? "this is Ogg Opus, which the engine does not play. Save it as Ogg Vorbis." : "not an Ogg Vorbis sound");
        }
        if (d.StartsWith("fLaC"u8)) return SoundCodec.Flac;
        if (d.StartsWith("ID3"u8) || IsMp3Frame(d)) return SoundCodec.Mp3;
        throw new InvalidDataException("not a WAV, Ogg Vorbis, MP3 or FLAC sound");
    }

    private static bool IsMp3Frame(ReadOnlySpan<byte> d) =>
        d.Length >= 4 && d[0] == 0xFF && (d[1] & 0xE0) == 0xE0
        && (d[1] & 0x18) != 0x08 && (d[1] & 0x06) != 0 // a known version and layer
        && (d[2] & 0xF0) != 0xF0 && (d[2] & 0x0C) != 0x0C; // a known bit rate and sample rate

    private static void CheckWav(ReadOnlySpan<byte> d)
    {
        var format = false;
        for (long at = 12; at + 8 <= d.Length;)
        {
            var name = d.Slice((int)at, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(d[((int)at + 4)..]);
            var body = d[((int)at + 8)..];
            if (name.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body.Length < 16) break;
                var tag = BinaryPrimitives.ReadUInt16LittleEndian(body);
                if (tag == 0xFFFE && body.Length >= 26) tag = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
                var channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                var rate = BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
                // PCM, Microsoft ADPCM, float, A-law, mu-law, IMA ADPCM: what SDL reads.
                if (tag is not (1 or 2 or 3 or 6 or 7 or 0x11)) throw new InvalidDataException($"this WAV is packed in a way (0x{tag:x}) the engine does not play. Save it as 16-bit PCM.");
                if (channels is 0 or > 8 || rate is 0 or > 384_000) throw new InvalidDataException($"bad WAV: {channels} channels at {rate} Hz");
                format = true;
            }
            else if (name.SequenceEqual("data"u8))
            {
                if (!format) break;
                if (size == 0 || body.Length == 0) throw new InvalidDataException("the WAV has no sound in it");
                return;
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("the WAV file is cut short or damaged");
    }
}
