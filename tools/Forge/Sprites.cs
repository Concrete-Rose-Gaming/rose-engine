using System.Globalization;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>A decoded sprite before packing: every frame at canvas size, straight-alpha RGBA8.</summary>
public sealed record SpriteSource(int Width, int Height, IReadOnlyList<byte[]> Frames, IReadOnlyList<int> DurationsMs,
    IReadOnlyList<SpriteTag> Tags, (float X, float Y)? Pivot);

/// <summary>
/// Importers whose output is packed into an atlas with other sprites instead of being written on its own.
/// Like <see cref="IImporter"/>, a pure function of (source bytes, settings); bump <see cref="Version"/>
/// whenever the decoded frames would change.
/// </summary>
public interface ISpriteImporter
{
    string Name { get; }
    int Version { get; }
    /// <summary>Could this file be a sprite? Used to decide which files get a .meta sidecar.</summary>
    bool HandlesExtension(string path);
    /// <summary>Is this file a sprite, given its settings?</summary>
    bool Handles(string path, MetaFile meta);
    SpriteSource Decode(ImportInput input);
}

/// <summary>.aseprite and .ase files: every frame, the tags, and an optional "pivot" slice.</summary>
public sealed class AsepriteImporter : ISpriteImporter
{
    public string Name => "aseprite";
    public int Version => 1;
    public bool HandlesExtension(string path) =>
        path.EndsWith(".aseprite", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ase", StringComparison.OrdinalIgnoreCase);
    public bool Handles(string path, MetaFile meta) => HandlesExtension(path);

    public SpriteSource Decode(ImportInput input)
    {
        var doc = Aseprite.Parse(input.Source);
        var frames = Aseprite.Flatten(doc);
        return new SpriteSource(doc.Width, doc.Height, frames, doc.Frames.Select(f => f.DurationMs).ToList(), doc.Tags, doc.Pivot);
    }
}

/// <summary>
/// A PNG becomes a sprite (instead of a plain texture) when its .meta names an <c>atlas</c> or slices it
/// into frames with <c>frame_width</c> / <c>frame_height</c> (row by row, left to right). Every frame
/// lasts <c>frame_ms</c> (default 100).
/// </summary>
public sealed class PngSpriteImporter : ISpriteImporter
{
    public string Name => "png-sprite";
    public int Version => 1;
    public bool HandlesExtension(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    public bool Handles(string path, MetaFile meta) =>
        HandlesExtension(path) && (meta.Settings.ContainsKey("atlas") || meta.Settings.ContainsKey("frame_width") || meta.Settings.ContainsKey("frame_height"));

    public SpriteSource Decode(ImportInput input)
    {
        TextureImporter.CheckPngHeader(input.Source, input.SourcePath);
        var (w, h, rgba) = TextureImporter.DecodePng(input.Source, input.SourcePath);
        var fw = SpriteSettings.Int(input.Meta, "frame_width", w, 1, w);
        var fh = SpriteSettings.Int(input.Meta, "frame_height", h, 1, h);
        var ms = SpriteSettings.Int(input.Meta, "frame_ms", 100, 1, ushort.MaxValue);
        if (w % fw != 0 || h % fh != 0)
            throw new InvalidDataException($"{w}x{h} is not a whole number of {fw}x{fh} frames");
        if ((long)(w / fw) * (h / fh) > SpriteFile.MaxFrames)
            throw new InvalidDataException($"{(long)(w / fw) * (h / fh)} frames of {fw}x{fh} is more than {SpriteFile.MaxFrames}");
        var frames = new List<byte[]>();
        for (var fy = 0; fy < h / fh; fy++)
        {
            for (var fx = 0; fx < w / fw; fx++)
            {
                var frame = new byte[fw * fh * 4];
                for (var y = 0; y < fh; y++)
                    rgba.AsSpan(((fy * fh + y) * w + fx * fw) * 4, fw * 4).CopyTo(frame.AsSpan(y * fw * 4));
                frames.Add(frame);
            }
        }
        return new SpriteSource(fw, fh, frames, Enumerable.Repeat(ms, frames.Count).ToList(), [], null);
    }
}

internal static class SpriteSettings
{
    public static int Int(MetaFile meta, string key, int fallback, int min, int max)
    {
        if (!meta.Settings.TryGetValue(key, out var raw)) return fallback;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) || v < min || v > max)
            throw new FormatException($"{key} must be a whole number from {min} to {max}, got '{raw}'");
        return v;
    }

    /// <summary>"x, y" as fractions of the canvas (y down), e.g. "0.5, 1" for bottom centre.</summary>
    public static (float X, float Y)? Pivot(MetaFile meta)
    {
        if (!meta.Settings.TryGetValue("pivot", out var raw)) return null;
        var parts = raw.Split(',');
        if (parts.Length == 2
            && float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && float.IsFinite(x) && float.IsFinite(y))
            return (x, y);
        throw new FormatException($"pivot must be 'x, y' (fractions of the canvas, y down), got '{raw}'");
    }

    /// <summary>The atlas a sprite packs into. Names are path-like: letters, digits, '_', '-', '.', '/'.</summary>
    public static string? Atlas(MetaFile meta)
    {
        if (!meta.Settings.TryGetValue("atlas", out var raw)) return null;
        if (raw.Length == 0 || raw.Length > 64 || raw.StartsWith('/') || raw.EndsWith('/') || raw.Contains("//") || raw.Contains("..")
            || !raw.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '/'))
            throw new FormatException($"atlas must be a short name of letters, digits, '_', '-', '.' or '/', got '{raw}'");
        return raw;
    }
}
