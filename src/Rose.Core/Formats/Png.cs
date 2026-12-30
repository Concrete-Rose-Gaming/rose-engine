using System.Buffers.Binary;
using System.IO.Compression;

namespace Rose.Formats;

/// <summary>
/// A small PNG decoder (no SDL), so model textures can stay compressed on disk and be decoded where the engine loads
/// them. Reads 8-bit greyscale, grey with alpha, RGB, RGBA and palette images, and 16-bit ones by their high byte;
/// interlaced (Adam7) files are refused with a message.
/// </summary>
public static class Png
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Whether this begins as a PNG picture does.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static bool IsPng(ReadOnlySpan<byte> data) => data.Length > 8 && data[..8].SequenceEqual(Signature);

    /// <summary>Decode to RGBA8 (straight alpha), rows top to bottom.</summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="pathForErrors">What to call it in an error.</param>
    public static (int Width, int Height, byte[] Rgba) Decode(byte[] data, string pathForErrors)
    {
        try { return DecodeCore(data); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException($"{pathForErrors}: {(ex is InvalidDataException ? ex.Message : "the PNG is cut short or damaged")}");
        }
    }

    private static (int, int, byte[]) DecodeCore(byte[] d)
    {
        if (!IsPng(d)) throw new InvalidDataException("not a PNG file");
        int width = 0, height = 0, depth = 0, color = 0;
        byte[]? palette = null, paletteAlpha = null;
        using var idat = new MemoryStream();
        var pos = 8;
        while (pos + 8 <= d.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(d, pos + 4, 4);
            if (length < 0 || pos + 12 + length > d.Length) throw new InvalidDataException("a PNG chunk runs past the end");
            var body = d.AsSpan(pos + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(body);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                    depth = body[8];
                    color = body[9];
                    if (body[12] != 0) throw new InvalidDataException("interlaced PNGs are not supported; save it without interlacing");
                    if (width <= 0 || height <= 0 || width > TextureFile.MaxDimension || height > TextureFile.MaxDimension)
                        throw new InvalidDataException($"{width}x{height} is not a supported size");
                    if (depth is not (8 or 16) && !(color == 3 && depth == 8)) throw new InvalidDataException($"{depth}-bit PNGs are not supported");
                    break;
                case "PLTE": palette = body.ToArray(); break;
                case "tRNS": paletteAlpha = body.ToArray(); break;
                case "IDAT": idat.Write(body); break;
                case "IEND": pos = d.Length; continue;
            }
            pos += 12 + length;
        }
        if (width == 0) throw new InvalidDataException("no image header");
        var channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"PNG colour type {color} is not supported") };
        var bytesPerPixel = channels * depth / 8;
        var stride = width * bytesPerPixel;
        // Deflate shrinks at most about 1032 times: a header that promises more than the data can hold is damaged, and
        // must not get gigabytes set aside for it.
        var size = ((long)stride + 1) * height;
        if (size > Array.MaxLength || size > idat.Length * 1032 + 1024) throw new InvalidDataException("the image data is cut short");
        var raw = new byte[size];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var read = 0;
            while (read < raw.Length)
            {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0) throw new InvalidDataException("the image data is cut short");
                read += n;
            }
        }
        var rows = new byte[stride * height];
        var prev = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = rows.AsSpan(y * stride, stride);
            raw.AsSpan(y * (stride + 1) + 1, stride).CopyTo(line);
            for (var x = 0; x < stride; x++)
            {
                int a = x >= bytesPerPixel ? line[x - bytesPerPixel] : 0, b = prev[x], c = x >= bytesPerPixel ? prev[x - bytesPerPixel] : 0;
                line[x] = filter switch
                {
                    0 => line[x],
                    1 => (byte)(line[x] + a),
                    2 => (byte)(line[x] + b),
                    3 => (byte)(line[x] + (a + b) / 2),
                    4 => (byte)(line[x] + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"unknown PNG row filter {filter}"),
                };
            }
            line.CopyTo(prev);
        }
        var rgba = new byte[width * height * 4];
        var step = depth / 8; // 16-bit samples: take the high byte
        for (var i = 0; i < width * height; i++)
        {
            var s = i * bytesPerPixel;
            var o = i * 4;
            switch (color)
            {
                case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = rows[s]; rgba[o + 3] = 255; break;
                case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = rows[s]; rgba[o + 3] = rows[s + step]; break;
                case 2: rgba[o] = rows[s]; rgba[o + 1] = rows[s + step]; rgba[o + 2] = rows[s + 2 * step]; rgba[o + 3] = 255; break;
                case 6: rgba[o] = rows[s]; rgba[o + 1] = rows[s + step]; rgba[o + 2] = rows[s + 2 * step]; rgba[o + 3] = rows[s + 3 * step]; break;
                case 3:
                    var p = rows[s];
                    if (palette is null || p * 3 + 2 >= palette.Length) throw new InvalidDataException("palette index out of range");
                    rgba[o] = palette[p * 3]; rgba[o + 1] = palette[p * 3 + 1]; rgba[o + 2] = palette[p * 3 + 2];
                    rgba[o + 3] = paletteAlpha is not null && p < paletteAlpha.Length ? paletteAlpha[p] : (byte)255;
                    break;
            }
        }
        return (width, height, rgba);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>The full mip chain of an RGBA8 image, each level a 2x2 box filter of the one above.</summary>
    /// <param name="w">The width in pixels.</param>
    /// <param name="h">The height in pixels.</param>
    /// <param name="top">The full picture, four bytes for each pixel.</param>
    public static byte[][] Mips(int w, int h, byte[] top)
    {
        var levels = new List<byte[]> { top };
        while (w > 1 || h > 1)
        {
            int nw = Math.Max(1, w >> 1), nh = Math.Max(1, h >> 1);
            var src = levels[^1];
            var dst = new byte[nw * nh * 4];
            for (var y = 0; y < nh; y++)
            {
                int y0 = Math.Min(y * 2, h - 1), y1 = Math.Min(y * 2 + 1, h - 1);
                for (var x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(x * 2, w - 1), x1 = Math.Min(x * 2 + 1, w - 1);
                    for (var c = 0; c < 4; c++)
                    {
                        var sum = src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] + src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c];
                        dst[(y * nw + x) * 4 + c] = (byte)((sum + 2) / 4);
                    }
                }
            }
            levels.Add(dst);
            (w, h) = (nw, nh);
        }
        return levels.ToArray();
    }
}
