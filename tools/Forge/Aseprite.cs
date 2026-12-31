using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>
/// Reads .aseprite / .ase files (the documented binary format,
/// https://github.com/aseprite/aseprite/blob/main/docs/ase-file-specs.md) and flattens every frame to
/// straight-alpha RGBA the way Aseprite's own export does: visible layers only (a hidden group hides its
/// children), layer and cel opacity, blend modes, linked cels and cel z-index. Tags and a "pivot" slice
/// come along. Tilemap layers are rejected with a clear error rather than drawn wrong.
/// </summary>
public static class Aseprite
{
    public const ushort FileMagic = 0xA5E0;
    public const ushort FrameMagic = 0xF1FA;
    /// <summary>Refuse files that would decode to more than this many pixels in total (all frames).</summary>
    public const long MaxTotalPixels = 64L * 1024 * 1024;
    /// <summary>Refuse canvases bigger than this (4096x4096); flattening holds a 16-byte-per-pixel float canvas.</summary>
    public const long MaxCanvasPixels = 4096L * 4096;
    /// <summary>Hard cap on decoded cel pixels across the file, however large the canvas.</summary>
    public const long MaxCelPixels = 128L * 1024 * 1024;

    public sealed record Layer(string Name, int Flags, int Type, int ChildLevel, int BlendMode, int Opacity, int Parent)
    {
        public bool Visible => (Flags & 1) != 0;
        public bool IsBackground => (Flags & 8) != 0;
        public bool IsReference => (Flags & 64) != 0;
        public bool IsGroup => Type == 1;
    }

    public sealed record Cel(int Layer, int X, int Y, int Opacity, int ZIndex, int Width, int Height, byte[] Pixels);

    public sealed record Frame(int DurationMs, List<Cel> Cels);

    /// <param name="GroupsComposite">Header flag 2: groups are composited on their own first, so their
    /// opacity and blend mode apply to the whole group. Without it children draw straight onto the canvas.</param>
    public sealed record Document(int Width, int Height, int Depth, int TransparentIndex, IReadOnlyList<Layer> Layers,
        IReadOnlyList<Frame> Frames, IReadOnlyList<SpriteTag> Tags, uint[] Palette, (float X, float Y)? Pivot,
        bool GroupsComposite = false);

    /// <summary>Parse the file. Throws <see cref="InvalidDataException"/> with a reason on anything malformed.</summary>
    public static Document Parse(ReadOnlySpan<byte> file)
    {
        var r = new Reader(file, 0, file.Length);
        if (file.Length < 128) throw new InvalidDataException("too short for an Aseprite header");
        r.U32(); // file size; trust the actual length instead
        if (r.U16() != FileMagic) throw new InvalidDataException("not an Aseprite file (bad magic)");
        int frameCount = r.U16(), width = r.U16(), height = r.U16(), depth = r.U16();
        var flags = r.U32();
        r.U16(); r.U32(); r.U32(); // speed (deprecated), reserved
        int transparent = r.U8();
        r.Skip(3);
        r.U16(); // number of colors
        r.Skip(128 - r.Pos); // pixel ratio, grid, reserved

        if (depth is not (32 or 16 or 8)) throw new InvalidDataException($"unsupported color depth {depth} (want 32, 16 or 8)");
        if (width == 0 || height == 0 || width > TextureFile.MaxDimension || height > TextureFile.MaxDimension)
            throw new InvalidDataException($"canvas {width}x{height} is outside the supported 1..{TextureFile.MaxDimension} per side");
        if (frameCount == 0) throw new InvalidDataException("the file has no frames");
        if ((long)width * height > MaxCanvasPixels)
            throw new InvalidDataException($"canvas {width}x{height} is more than {MaxCanvasPixels} pixels");
        if ((long)width * height * frameCount > MaxTotalPixels)
            throw new InvalidDataException($"{frameCount} frames of {width}x{height} is more than {MaxTotalPixels} pixels");
        var layerOpacityValid = (flags & 1) != 0;
        // Older files leave group opacity at 0; it only counts when the file says groups composite.
        var groupOpacityValid = (flags & 2) != 0;
        var layersHaveUuid = (flags & 4) != 0;
        var bpp = depth / 8;
        // Cels may overlap or overhang the canvas, but a sane file never decodes to many times its canvas.
        // The budget stops a tiny file of huge compressed cels from eating gigabytes.
        var celBudget = Math.Clamp(8L * width * height * frameCount, 1L << 20, MaxCelPixels);

        var layers = new List<Layer>();
        var frames = new List<Frame>();
        var tags = new List<SpriteTag>();
        var palette = new uint[256];
        (float, float)? pivot = null;
        var parents = new List<int>(); // open group per child level while reading layers

        for (var f = 0; f < frameCount; f++)
        {
            var frameStart = r.Pos;
            var frameBytes = r.U32();
            if (frameBytes < 16 || frameBytes > (uint)(file.Length - frameStart))
                throw new InvalidDataException($"frame {f}: size {frameBytes} runs past the end of the file");
            if (r.U16() != FrameMagic) throw new InvalidDataException($"frame {f}: bad frame magic");
            int oldChunks = r.U16();
            int duration = r.U16();
            r.Skip(2);
            var newChunks = r.U32();
            var chunks = newChunks != 0 ? newChunks : (uint)oldChunks;
            var frame = new Frame(duration, new List<Cel>());
            frames.Add(frame);
            var frameEnd = frameStart + (int)frameBytes;

            for (var c = 0u; c < chunks; c++)
            {
                var chunkStart = r.Pos;
                if (frameEnd - chunkStart < 6) throw new InvalidDataException($"frame {f}: chunk {c} header runs past the frame");
                var size = r.U32();
                if (size < 6 || size > (uint)(frameEnd - chunkStart)) throw new InvalidDataException($"frame {f}: chunk {c} size {size} runs past the frame");
                int type = r.U16();
                var body = new Reader(file, r.Pos, chunkStart + (int)size);
                switch (type)
                {
                    case 0x0004: case 0x0011: ReadOldPalette(ref body, palette, sixBit: type == 0x0011); break;
                    case 0x2019: ReadPalette(ref body, palette); break;
                    case 0x2004:
                        layers.Add(ReadLayer(ref body, layerOpacityValid, groupOpacityValid, layersHaveUuid, parents, layers.Count));
                        break;
                    case 0x2005:
                        var cel = ReadCel(ref body, f, frames, bpp, layers.Count, ref celBudget);
                        if (cel is not null) frame.Cels.Add(cel);
                        break;
                    case 0x2018: ReadTags(ref body, tags, frameCount); break;
                    case 0x2022: pivot ??= ReadPivotSlice(ref body, width, height); break;
                    // Color profile, user data, mask, path, tileset, external files: nothing to draw.
                }
                r.Seek(chunkStart + (int)size);
            }
            r.Seek(frameEnd);
        }

        foreach (var fr in frames)
            foreach (var cel in fr.Cels)
                if (layers[cel.Layer].Type == 2)
                    throw new InvalidDataException($"layer '{layers[cel.Layer].Name}' is a tilemap layer, which Forge does not import yet");
        return new Document(width, height, depth, transparent, layers, frames, tags, palette, pivot, groupOpacityValid);
    }

    private static void ReadOldPalette(ref Reader r, uint[] palette, bool sixBit)
    {
        int packets = r.U16();
        var index = 0;
        for (var p = 0; p < packets; p++)
        {
            index += r.U8();
            int count = r.U8();
            if (count == 0) count = 256;
            for (var i = 0; i < count; i++, index++)
            {
                int cr = r.U8(), cg = r.U8(), cb = r.U8();
                if (sixBit) { cr = cr * 255 / 63; cg = cg * 255 / 63; cb = cb * 255 / 63; }
                if (index < 256) palette[index] = Pack(cr, cg, cb, 255);
            }
        }
    }

    private static void ReadPalette(ref Reader r, uint[] palette)
    {
        r.U32(); // new palette size
        var first = r.U32();
        var last = r.U32();
        r.Skip(8);
        if (last < first || last - first > 65535) throw new InvalidDataException($"palette range {first}..{last} is invalid");
        for (var i = first; i <= last; i++)
        {
            int entryFlags = r.U16();
            int cr = r.U8(), cg = r.U8(), cb = r.U8(), ca = r.U8();
            if ((entryFlags & 1) != 0) r.Str();
            if (i < 256) palette[i] = Pack(cr, cg, cb, ca);
        }
    }

    internal const int MostNested = 256;

    private static Layer ReadLayer(ref Reader r, bool opacityValid, bool groupOpacityValid, bool hasUuid, List<int> parents, int index)
    {
        int flags = r.U16(), type = r.U16(), level = r.U16();
        r.U16(); r.U16(); // default width/height (ignored)
        int blend = r.U16();
        int opacity = r.U8();
        r.Skip(3);
        var name = r.Str();
        if (type == 2) r.U32(); // tileset index
        if (hasUuid) r.Skip(16);
        if (!opacityValid || (type == 1 && !groupOpacityValid)) opacity = 255;
        // Groups are drawn by a function that calls itself, and one that is called too deep ends the program.
        if (level > MostNested) throw new InvalidDataException($"layer '{name}' is in more than {MostNested} groups inside each other");
        if (level > parents.Count) throw new InvalidDataException($"layer '{name}' is nested deeper than its parent group");
        var parent = level == 0 ? -1 : parents[level - 1];
        if (parent >= 0 && parent >= index) throw new InvalidDataException($"layer '{name}' has an invalid parent");
        // Remember this layer as the open group at its level; deeper levels close.
        if (parents.Count > level) parents.RemoveRange(level, parents.Count - level);
        parents.Add(index);
        return new Layer(name, flags, type, level, blend, opacity, parent);
    }

    private static Cel? ReadCel(ref Reader r, int frameIndex, List<Frame> frames, int bpp, int layerCount, ref long budget)
    {
        int layer = r.U16();
        int x = r.S16(), y = r.S16();
        int opacity = r.U8();
        int type = r.U16();
        int z = r.S16();
        r.Skip(5);
        if (layer >= layerCount) throw new InvalidDataException($"frame {frameIndex}: a cel refers to layer {layer}, but only {layerCount} exist");
        switch (type)
        {
            case 0: // raw
            {
                int w = r.U16(), h = r.U16();
                CheckCelSize(w, h, frameIndex, ref budget);
                var pixels = r.Bytes(checked(w * h * bpp)).ToArray();
                return new Cel(layer, x, y, opacity, z, w, h, pixels);
            }
            case 1: // linked to the cel of the same layer in another frame
            {
                int target = r.U16();
                if (target >= frameIndex) throw new InvalidDataException($"frame {frameIndex}: a linked cel points at frame {target}, which is not before it");
                var source = frames[target].Cels.FirstOrDefault(c => c.Layer == layer)
                    ?? throw new InvalidDataException($"frame {frameIndex}: a linked cel points at frame {target}, which has no cel on layer {layer}");
                // Linked cels share position, opacity and pixels with their source; the z-index is the cel's own.
                return source with { ZIndex = z };
            }
            case 2: // zlib-compressed image
            {
                int w = r.U16(), h = r.U16();
                CheckCelSize(w, h, frameIndex, ref budget);
                var expected = checked(w * h * bpp);
                var pixels = Inflate(r.Rest(), expected, frameIndex);
                return new Cel(layer, x, y, opacity, z, w, h, pixels);
            }
            case 3:
                throw new InvalidDataException($"frame {frameIndex}: tilemap cels are not supported yet");
            default:
                throw new InvalidDataException($"frame {frameIndex}: unknown cel type {type}");
        }
    }

    private static void CheckCelSize(int w, int h, int frame, ref long budget)
    {
        if (w > TextureFile.MaxDimension || h > TextureFile.MaxDimension)
            throw new InvalidDataException($"frame {frame}: a {w}x{h} cel is larger than {TextureFile.MaxDimension} per side");
        budget -= (long)w * h;
        if (budget < 0)
            throw new InvalidDataException($"frame {frame}: the cels decode to far more pixels than the canvas holds; the file looks corrupt");
    }

    /// <summary>Inflate exactly <paramref name="expected"/> bytes; never more (a zip bomb can't blow up memory).</summary>
    private static byte[] Inflate(ReadOnlySpan<byte> compressed, int expected, int frame)
    {
        var output = new byte[expected];
        using var input = new MemoryStream(compressed.ToArray());
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        var read = 0;
        try
        {
            while (read < expected)
            {
                var n = z.Read(output, read, expected - read);
                if (n == 0) break;
                read += n;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new InvalidDataException($"frame {frame}: cel data is not valid zlib ({ex.Message})");
        }
        if (read != expected) throw new InvalidDataException($"frame {frame}: cel data inflates to {read} bytes, expected {expected}");
        return output;
    }

    private static void ReadTags(ref Reader r, List<SpriteTag> tags, int frameCount)
    {
        int count = r.U16();
        if (tags.Count + count > SpriteFile.MaxTags) throw new InvalidDataException($"{tags.Count + count} tags is more than {SpriteFile.MaxTags}");
        r.Skip(8);
        for (var i = 0; i < count; i++)
        {
            int from = r.U16(), to = r.U16();
            int dir = r.U8();
            int repeat = r.U16();
            r.Skip(6 + 3 + 1);
            var name = r.Str();
            if (from > to || to >= frameCount) throw new InvalidDataException($"tag '{name}' covers frames {from}..{to}, outside 0..{frameCount - 1}");
            if (dir > 3) throw new InvalidDataException($"tag '{name}' has unknown direction {dir}");
            tags.Add(new SpriteTag(name, from, to, (AnimationDirection)dir, repeat));
        }
    }

    /// <summary>A slice named "pivot" gives the sprite's pivot: its pivot point if it has one, else its centre.</summary>
    private static (float, float)? ReadPivotSlice(ref Reader r, int width, int height)
    {
        var keys = r.U32();
        var flags = r.U32();
        r.U32();
        var name = r.Str();
        if (!name.Equals("pivot", StringComparison.OrdinalIgnoreCase) || keys == 0) return null;
        r.U32(); // frame of the first key
        int x = r.S32(), y = r.S32();
        uint w = r.U32(), h = r.U32();
        if ((flags & 1) != 0) { r.S32(); r.S32(); r.U32(); r.U32(); }
        float px, py;
        if ((flags & 2) != 0) { px = x + r.S32(); py = y + r.S32(); }
        else { px = x + w / 2f; py = y + h / 2f; }
        return (px / width, py / height);
    }

    // ---- flattening ----

    /// <summary>Every frame flattened to straight-alpha RGBA8 at canvas size.</summary>
    public static List<byte[]> Flatten(Document doc)
    {
        var layers = doc.Layers;
        var children = new List<int>[layers.Count + 1]; // [0] is the root, [i + 1] is layer i's children
        for (var i = 0; i < children.Length; i++) children[i] = new List<int>();
        var visible = new bool[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var l = layers[i];
            children[l.Parent + 1].Add(i);
            visible[i] = l.Visible && !l.IsReference && (l.Parent < 0 || visible[l.Parent]);
        }
        foreach (var l in layers.Where((l, i) => visible[i] && (!l.IsGroup || doc.GroupsComposite)))
            if (!IsSupportedBlend(l.BlendMode))
                throw new InvalidDataException($"layer '{l.Name}' uses blend mode {BlendName(l.BlendMode)}, which Forge does not support yet");

        var pixels = doc.Width * doc.Height * 4;
        var result = new List<byte[]>(doc.Frames.Count);
        var canvas = new float[pixels];
        var scratch = new List<float[]>(); // one buffer per group nesting level, made on first use
        var celOf = new Cel?[layers.Count];
        foreach (var frame in doc.Frames)
        {
            Array.Clear(canvas);
            Array.Clear(celOf);
            foreach (var cel in frame.Cels) celOf[cel.Layer] = cel;

            if (doc.GroupsComposite)
            {
                RenderGroup(-1, canvas, 0);
            }
            else
            {
                // Groups only organise: every visible image layer draws onto the canvas in one stack ordered by
                // layer index + z-index, ties to the larger z-index (Aseprite's rule).
                var cels = frame.Cels.Where(c => visible[c.Layer] && !layers[c.Layer].IsGroup)
                    .OrderBy(c => c.Layer + c.ZIndex).ThenBy(c => c.ZIndex);
                foreach (var cel in cels)
                {
                    var layer = layers[cel.Layer];
                    Composite(doc, cel, layer, layer.Opacity / 255f * cel.Opacity / 255f, canvas);
                }
            }

            var rgba = new byte[pixels];
            for (var i = 0; i < pixels; i += 4)
            {
                var a = canvas[i + 3];
                if (a <= 0) continue; // fully transparent pixels stay 0,0,0,0 so trimming and dedupe agree
                rgba[i] = ToByte(canvas[i]);
                rgba[i + 1] = ToByte(canvas[i + 1]);
                rgba[i + 2] = ToByte(canvas[i + 2]);
                rgba[i + 3] = ToByte(a);
            }
            result.Add(rgba);
        }
        return result;

        // Isolated groups: each group renders into its own buffer, which then blends onto its parent with the
        // group's mode and opacity. Siblings order by position + z-index, ties to the larger z-index.
        void RenderGroup(int group, float[] target, int depth)
        {
            var kids = children[group + 1];
            var order = new List<(int Layer, int Key, int Z)>(kids.Count);
            for (var k = 0; k < kids.Count; k++)
            {
                var li = kids[k];
                if (!visible[li]) continue;
                if (layers[li].IsGroup) order.Add((li, k, 0));
                else if (celOf[li] is { } c) order.Add((li, k + c.ZIndex, c.ZIndex));
            }
            foreach (var (li, _, _) in order.OrderBy(o => o.Key).ThenBy(o => o.Z))
            {
                var layer = layers[li];
                if (!layer.IsGroup)
                {
                    var cel = celOf[li]!;
                    Composite(doc, cel, layer, layer.Opacity / 255f * cel.Opacity / 255f, target);
                    continue;
                }
                if (layer.Opacity == 0) continue;
                if (scratch.Count <= depth) scratch.Add(new float[pixels]);
                var buffer = scratch[depth];
                Array.Clear(buffer);
                RenderGroup(li, buffer, depth + 1);
                var opacity = layer.Opacity / 255f;
                for (var i = 0; i < pixels; i += 4)
                {
                    var sa = buffer[i + 3] * opacity;
                    if (sa > 0) BlendPixel(target, i, layer.BlendMode, buffer[i], buffer[i + 1], buffer[i + 2], sa);
                }
            }
        }
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private static void Composite(Document doc, Cel cel, Layer layer, float opacity, float[] canvas)
    {
        if (opacity <= 0) return;
        var bpp = doc.Depth / 8;
        var x0 = Math.Max(0, cel.X);
        var y0 = Math.Max(0, cel.Y);
        var x1 = Math.Min(doc.Width, cel.X + cel.Width);
        var y1 = Math.Min(doc.Height, cel.Y + cel.Height);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var si = ((y - cel.Y) * cel.Width + (x - cel.X)) * bpp;
                float sr, sg, sb, sa;
                switch (doc.Depth)
                {
                    case 32:
                        sr = cel.Pixels[si] / 255f; sg = cel.Pixels[si + 1] / 255f; sb = cel.Pixels[si + 2] / 255f; sa = cel.Pixels[si + 3] / 255f;
                        break;
                    case 16:
                        sr = sg = sb = cel.Pixels[si] / 255f; sa = cel.Pixels[si + 1] / 255f;
                        break;
                    default:
                        int index = cel.Pixels[si];
                        if (index == doc.TransparentIndex && !layer.IsBackground) continue;
                        var c = doc.Palette[index];
                        sr = (c & 0xFF) / 255f; sg = (c >> 8 & 0xFF) / 255f; sb = (c >> 16 & 0xFF) / 255f; sa = (c >> 24) / 255f;
                        break;
                }
                sa *= opacity;
                if (sa > 0) BlendPixel(canvas, (y * doc.Width + x) * 4, layer.BlendMode, sr, sg, sb, sa);
            }
        }
    }

    /// <summary>W3C compositing of one straight-alpha source pixel onto a straight-alpha float canvas.</summary>
    private static void BlendPixel(float[] canvas, int di, int mode, float sr, float sg, float sb, float sa)
    {
        float br = canvas[di], bg = canvas[di + 1], bb = canvas[di + 2], ba = canvas[di + 3];
        // Mix the blended colour in by the backdrop's alpha, then source-over.
        var mr = (1 - ba) * sr + ba * Blend(mode, br, sr);
        var mg = (1 - ba) * sg + ba * Blend(mode, bg, sg);
        var mb = (1 - ba) * sb + ba * Blend(mode, bb, sb);
        var oa = sa + ba * (1 - sa);
        canvas[di] = (mr * sa + br * ba * (1 - sa)) / oa;
        canvas[di + 1] = (mg * sa + bg * ba * (1 - sa)) / oa;
        canvas[di + 2] = (mb * sa + bb * ba * (1 - sa)) / oa;
        canvas[di + 3] = oa;
    }

    internal static bool IsSupportedBlend(int mode) => mode is >= 0 and <= 11 or >= 16 and <= 18;

    internal static string BlendName(int mode) => mode switch
    {
        12 => "Hue", 13 => "Saturation", 14 => "Color", 15 => "Luminosity",
        _ => mode.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Separable blend functions, b = backdrop, s = source, both 0..1.</summary>
    internal static float Blend(int mode, float b, float s) => mode switch
    {
        0 => s,
        1 => b * s,                                                     // multiply
        2 => b + s - b * s,                                             // screen
        3 => HardLight(s, b),                                           // overlay = hard light with swapped args
        4 => MathF.Min(b, s),                                           // darken
        5 => MathF.Max(b, s),                                           // lighten
        6 => b <= 0 ? 0 : s >= 1 ? 1 : MathF.Min(1, b / (1 - s)),       // color dodge
        7 => b >= 1 ? 1 : s <= 0 ? 0 : 1 - MathF.Min(1, (1 - b) / s),   // color burn
        8 => HardLight(b, s),                                           // hard light
        9 => SoftLight(b, s),                                           // soft light
        10 => MathF.Abs(b - s),                                         // difference
        11 => b + s - 2 * b * s,                                        // exclusion
        16 => MathF.Min(1, b + s),                                      // addition
        17 => MathF.Max(0, b - s),                                      // subtract
        18 => s <= 0 ? (b <= 0 ? 0 : 1) : MathF.Min(1, b / s),          // divide
        _ => s,
    };

    private static float HardLight(float b, float s) => s <= 0.5f ? b * 2 * s : b + (2 * s - 1) - b * (2 * s - 1);

    private static float SoftLight(float b, float s)
    {
        if (s <= 0.5f) return b - (1 - 2 * s) * b * (1 - b);
        var d = b <= 0.25f ? ((16 * b - 12) * b + 4) * b : MathF.Sqrt(b);
        return b + (2 * s - 1) * (d - b);
    }

    private static uint Pack(int r, int g, int b, int a) => (uint)r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;

    /// <summary>Bounds-checked little-endian reader over [start, end) of the file.</summary>
    private ref struct Reader(ReadOnlySpan<byte> data, int start, int end)
    {
        private readonly ReadOnlySpan<byte> _data = data[..end];
        public int Pos = start;

        public void Seek(int pos) => Pos = pos;
        public void Skip(int n) => Bytes(n);
        public ReadOnlySpan<byte> Rest() => Bytes(_data.Length - Pos);

        public ReadOnlySpan<byte> Bytes(int n)
        {
            if (n < 0 || Pos + n > _data.Length) throw new InvalidDataException("unexpected end of data");
            var s = _data.Slice(Pos, n);
            Pos += n;
            return s;
        }

        public byte U8() => Bytes(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
        public short S16() => BinaryPrimitives.ReadInt16LittleEndian(Bytes(2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        public int S32() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        public string Str() => Encoding.UTF8.GetString(Bytes(U16()));
    }
}
