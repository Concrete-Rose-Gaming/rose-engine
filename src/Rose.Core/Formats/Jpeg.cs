namespace Rose.Formats;

/// <summary>
/// A small baseline JPEG decoder for textures inside glTF files (SDL has no JPEG loader without SDL_image).
/// Handles Huffman-coded baseline, extended sequential and progressive images, 1 or 3 components, any sampling
/// factors, and restart markers. Lossless and arithmetic-coded files are refused with a clear message.
/// </summary>
public static class Jpeg
{
    private sealed class Component
    {
        public int Id, H, V, Quant, DcTable, AcTable, Pred;
        public int BlocksW, BlocksH;
        public short[] Coefficients = []; // 64 per block, in natural order, not yet multiplied by the quantization table
        public byte[] Pixels = [];
    }

    private sealed class Huffman
    {
        // Codes by length: for each length, the first code and where its symbols start.
        public readonly int[] MaxCode = new int[18];
        public readonly int[] ValPtr = new int[17];
        public readonly int[] MinCode = new int[17];
        public byte[] Values = [];

        public Huffman(ReadOnlySpan<byte> counts, byte[] values)
        {
            Values = values;
            int code = 0, k = 0;
            for (var len = 1; len <= 16; len++)
            {
                ValPtr[len] = k;
                MinCode[len] = code;
                code += counts[len - 1];
                k += counts[len - 1];
                MaxCode[len] = counts[len - 1] > 0 ? code - 1 : -1;
                code <<= 1;
            }
            MaxCode[17] = int.MaxValue;
        }
    }

    private static readonly byte[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21,
        28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61,
        54, 47, 55, 62, 63,
    ];

    /// <summary>Whether this begins as a JPEG picture does.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    /// <summary>Decode to RGBA8 (alpha 255), rows top to bottom.</summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="pathForErrors">What to call it in an error.</param>
    public static (int Width, int Height, byte[] Rgba) Decode(byte[] data, string pathForErrors)
    {
        try { return DecodeCore(data); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException) { throw new InvalidDataException($"{pathForErrors}: the JPEG is cut short or damaged"); }
        catch (InvalidDataException ex) { throw new InvalidDataException($"{pathForErrors}: {ex.Message}"); }
    }

    private static (int, int, byte[]) DecodeCore(byte[] d)
    {
        if (!IsJpeg(d)) throw new InvalidDataException("not a JPEG file");
        var quant = new int[4][];
        var dc = new Huffman?[4];
        var ac = new Huffman?[4];
        Component[] comps = [];
        int width = 0, height = 0, restart = 0, hMax = 1, vMax = 1;
        var progressive = false;
        var pos = 2;
        while (pos < d.Length)
        {
            if (d[pos] != 0xFF) throw new InvalidDataException("bad marker");
            var marker = d[pos + 1];
            pos += 2;
            if (marker == 0xD8 || marker is >= 0xD0 and <= 0xD7 || marker == 0x01 || marker == 0xFF) { if (marker == 0xFF) pos--; continue; }
            if (marker == 0xD9) break;
            var len = (d[pos] << 8) | d[pos + 1];
            var seg = pos + 2;
            var end = pos + len;
            switch (marker)
            {
                case 0xDB: // quantization tables
                    while (seg < end)
                    {
                        var pq = d[seg] >> 4;
                        var tq = d[seg] & 15;
                        seg++;
                        var table = new int[64];
                        for (var i = 0; i < 64; i++)
                        {
                            table[ZigZag[i]] = pq == 0 ? d[seg] : (d[seg] << 8) | d[seg + 1];
                            seg += pq == 0 ? 1 : 2;
                        }
                        quant[tq & 3] = table;
                    }
                    break;
                case 0xC4: // Huffman tables
                    while (seg < end)
                    {
                        var tc = d[seg] >> 4;
                        var th = d[seg] & 3;
                        var counts = d.AsSpan(seg + 1, 16);
                        var total = 0;
                        foreach (var c in counts) total += c;
                        var values = d.AsSpan(seg + 17, total).ToArray();
                        var h = new Huffman(counts, values);
                        if (tc == 0) dc[th] = h; else ac[th] = h;
                        seg += 17 + total;
                    }
                    break;
                case 0xC0:
                case 0xC1:
                case 0xC2:
                    progressive = marker == 0xC2;
                    if (d[seg] != 8) throw new InvalidDataException($"{d[seg]}-bit samples are not supported");
                    height = (d[seg + 1] << 8) | d[seg + 2];
                    width = (d[seg + 3] << 8) | d[seg + 4];
                    var n = d[seg + 5];
                    if (n is not (1 or 3)) throw new InvalidDataException($"{n} colour components are not supported");
                    if (width == 0 || height == 0 || width > Rose.Formats.TextureFile.MaxDimension || height > Rose.Formats.TextureFile.MaxDimension)
                        throw new InvalidDataException($"{width}x{height} is not a supported size");
                    comps = new Component[n];
                    for (var i = 0; i < n; i++)
                    {
                        var b = seg + 6 + i * 3;
                        comps[i] = new Component { Id = d[b], H = Math.Max(1, d[b + 1] >> 4), V = Math.Max(1, d[b + 1] & 15), Quant = d[b + 2] & 3 };
                    }
                    hMax = comps.Max(c => c.H);
                    vMax = comps.Max(c => c.V);
                    var mcuW = (width + 8 * hMax - 1) / (8 * hMax);
                    var mcuH = (height + 8 * vMax - 1) / (8 * vMax);
                    // Every block takes at least a bit: a header that promises more than the file can hold is damaged, and must
                    // not get gigabytes set aside for it.
                    if (comps.Sum(c => (long)mcuW * c.H * mcuH * c.V) > 8L * d.Length) throw new InvalidDataException("the image data is cut short");
                    foreach (var c in comps)
                    {
                        c.BlocksW = mcuW * c.H;
                        c.BlocksH = mcuH * c.V;
                        c.Coefficients = new short[c.BlocksW * c.BlocksH * 64];
                    }
                    break;
                case >= 0xC3 and <= 0xCF when marker != 0xC4 && marker != 0xC8 && marker != 0xCC:
                    throw new InvalidDataException("lossless, hierarchical and arithmetic-coded JPEGs are not supported; save it as PNG");
                case 0xDD:
                    restart = (d[seg] << 8) | d[seg + 1];
                    break;
                case 0xDA:
                    if (comps.Length == 0) throw new InvalidDataException("image data before the frame header");
                    var ns = d[seg];
                    var scan = new Component[ns];
                    for (var i = 0; i < ns; i++)
                    {
                        var id = d[seg + 1 + i * 2];
                        var c = comps.FirstOrDefault(x => x.Id == id) ?? throw new InvalidDataException($"scan names unknown component {id}");
                        c.DcTable = d[seg + 2 + i * 2] >> 4;
                        c.AcTable = d[seg + 2 + i * 2] & 15;
                        scan[i] = c;
                    }
                    var after = seg + 1 + ns * 2;
                    var spec = new Spectral(d[after], d[after + 1], d[after + 2] >> 4, d[after + 2] & 15, progressive);
                    pos = DecodeScan(d, end, scan, dc, ac, restart, hMax, vMax, width, height, spec);
                    continue;
            }
            pos = end;
        }
        if (comps.Length == 0) throw new InvalidDataException("no image in the file");
        foreach (var c in comps)
        {
            var q = quant[c.Quant] ?? throw new InvalidDataException("missing quantization table");
            c.Pixels = new byte[c.BlocksW * 8 * c.BlocksH * 8];
            var block = new int[64];
            for (var by = 0; by < c.BlocksH; by++)
            for (var bx = 0; bx < c.BlocksW; bx++)
            {
                var at = (by * c.BlocksW + bx) * 64;
                for (var k = 0; k < 64; k++) block[k] = c.Coefficients[at + k] * q[k];
                Idct(block, c.Pixels, c.BlocksW * 8, bx * 8, by * 8);
            }
        }
        return (width, height, ToRgba(comps, width, height, hMax, vMax));
    }

    private ref struct Bits(byte[] data, int pos)
    {
        public readonly byte[] Data = data;
        public int Pos = pos;
        private uint _buffer;
        private int _count;
        private bool _hitMarker;

        public int Bit()
        {
            if (_count == 0) Fill();
            _count--;
            return (int)(_buffer >> _count) & 1;
        }

        public int Receive(int n)
        {
            var v = 0;
            for (var i = 0; i < n; i++) v = (v << 1) | Bit();
            return v;
        }

        private void Fill()
        {
            if (_hitMarker || Pos >= Data.Length) { _buffer = 0; _count = 8; return; } // pad with zeros past the end
            var b = Data[Pos];
            if (b == 0xFF)
            {
                var next = Pos + 1 < Data.Length ? Data[Pos + 1] : (byte)0;
                if (next == 0x00) Pos += 2;
                else { _hitMarker = true; _buffer = 0; _count = 8; return; }
            }
            else Pos++;
            _buffer = b;
            _count = 8;
        }

        /// <summary>Drop leftover bits and step over an RSTn marker.</summary>
        public void Restart()
        {
            _count = 0;
            _hitMarker = false;
            while (Pos + 1 < Data.Length && !(Data[Pos] == 0xFF && Data[Pos + 1] is >= 0xD0 and <= 0xD7)) Pos++;
            Pos += 2;
        }

        /// <summary>The position after the scan: the next marker that is not a restart.</summary>
        public int End()
        {
            var p = Pos;
            while (p + 1 < Data.Length && !(Data[p] == 0xFF && Data[p + 1] != 0 && Data[p + 1] is not (>= 0xD0 and <= 0xD7))) p++;
            return p;
        }
    }

    private static int Decode(ref Bits bits, Huffman h)
    {
        var code = 0;
        for (var len = 1; len <= 16; len++)
        {
            code = (code << 1) | bits.Bit();
            if (h.MaxCode[len] >= 0 && code <= h.MaxCode[len] && code >= h.MinCode[len])
                return h.Values[h.ValPtr[len] + code - h.MinCode[len]];
        }
        throw new InvalidDataException("bad Huffman code");
    }

    private static int Extend(int v, int t) => t == 0 ? 0 : v < 1 << (t - 1) ? v - (1 << t) + 1 : v;

    /// <summary>What a scan carries: coefficients Start..End, and for progressive files which bits (High, Low).</summary>
    private readonly record struct Spectral(int Start, int End, int High, int Low, bool Progressive);

    private static int DecodeScan(byte[] d, int start, Component[] scan, Huffman?[] dc, Huffman?[] ac,
        int restart, int hMax, int vMax, int width, int height, Spectral spec)
    {
        var bits = new Bits(d, start);
        foreach (var c in scan) c.Pred = 0;
        var eobRun = 0;
        var single = scan.Length == 1;
        int mcusX, mcusY;
        if (single)
        {
            // A lone component in its own scan is not interleaved: it walks its own blocks, only those inside the image.
            var c = scan[0];
            mcusX = (int)Math.Ceiling(Math.Ceiling(width * (double)c.H / hMax) / 8);
            mcusY = (int)Math.Ceiling(Math.Ceiling(height * (double)c.V / vMax) / 8);
        }
        else
        {
            mcusX = (width + 8 * hMax - 1) / (8 * hMax);
            mcusY = (height + 8 * vMax - 1) / (8 * vMax);
        }
        var total = mcusX * mcusY;
        for (var m = 0; m < total; m++)
        {
            if (restart > 0 && m > 0 && m % restart == 0)
            {
                bits.Restart();
                foreach (var c in scan) c.Pred = 0;
                eobRun = 0;
            }
            var mx = m % mcusX;
            var my = m / mcusX;
            foreach (var c in scan)
            {
                var hs = single ? 1 : c.H;
                var vs = single ? 1 : c.V;
                for (var v = 0; v < vs; v++)
                for (var h = 0; h < hs; h++)
                {
                    var bx = single ? mx : mx * c.H + h;
                    var by = single ? my : my * c.V + v;
                    if (bx >= c.BlocksW || by >= c.BlocksH) continue;
                    var block = c.Coefficients.AsSpan((by * c.BlocksW + bx) * 64, 64);
                    var dcTable = dc[c.DcTable & 3];
                    var acTable = ac[c.AcTable & 3];
                    if (!spec.Progressive)
                        Baseline(ref bits, c, block, dcTable ?? throw new InvalidDataException("missing DC table"), acTable ?? throw new InvalidDataException("missing AC table"));
                    else if (spec.Start == 0)
                    {
                        if (spec.High == 0)
                        {
                            var t = Decode(ref bits, dcTable ?? throw new InvalidDataException("missing DC table"));
                            c.Pred += Extend(bits.Receive(t), t);
                            block[0] = (short)(c.Pred * (1 << spec.Low));
                        }
                        else if (bits.Bit() != 0) block[0] |= (short)(1 << spec.Low);
                    }
                    else if (spec.High == 0)
                        AcFirst(ref bits, block, acTable ?? throw new InvalidDataException("missing AC table"), spec, ref eobRun);
                    else
                        AcRefine(ref bits, block, acTable ?? throw new InvalidDataException("missing AC table"), spec, ref eobRun);
                }
            }
        }
        return bits.End();
    }

    private static void Baseline(ref Bits bits, Component c, Span<short> block, Huffman dc, Huffman ac)
    {
        var t = Decode(ref bits, dc);
        c.Pred += Extend(bits.Receive(t), t);
        block[0] = (short)c.Pred;
        for (var k = 1; k < 64;)
        {
            var rs = Decode(ref bits, ac);
            var s = rs & 15;
            var r = rs >> 4;
            if (s == 0)
            {
                if (r != 15) break; // end of block
                k += 16;
                continue;
            }
            k += r;
            if (k > 63) break;
            block[ZigZag[k]] = (short)Extend(bits.Receive(s), s);
            k++;
        }
    }

    private static void AcFirst(ref Bits bits, Span<short> block, Huffman ac, Spectral spec, ref int eobRun)
    {
        if (eobRun > 0) { eobRun--; return; }
        for (var k = spec.Start; k <= spec.End;)
        {
            var rs = Decode(ref bits, ac);
            var s = rs & 15;
            var r = rs >> 4;
            if (s == 0)
            {
                if (r < 15)
                {
                    eobRun = (1 << r) - 1 + (r > 0 ? bits.Receive(r) : 0);
                    break;
                }
                k += 16;
                continue;
            }
            k += r;
            if (k > 63) break;
            block[ZigZag[k]] = (short)(Extend(bits.Receive(s), s) * (1 << spec.Low));
            k++;
        }
    }

    /// <summary>Successive approximation: one more bit for coefficients already seen, and new ones of magnitude 1.</summary>
    private static void AcRefine(ref Bits bits, Span<short> block, Huffman ac, Spectral spec, ref int eobRun)
    {
        var bit = (short)(1 << spec.Low);
        var k = spec.Start;
        if (eobRun > 0)
        {
            eobRun--;
            for (; k <= spec.End; k++) Refine(ref bits, block, ZigZag[k], bit);
            return;
        }
        while (k <= spec.End)
        {
            var rs = Decode(ref bits, ac);
            var s = rs & 15;
            var r = rs >> 4;
            short value = 0;
            if (s == 0)
            {
                if (r < 15)
                {
                    eobRun = (1 << r) - 1 + (r > 0 ? bits.Receive(r) : 0);
                    r = 64; // the rest of this block only refines
                }
            }
            else
            {
                if (s != 1) throw new InvalidDataException("bad refinement code");
                value = bits.Bit() != 0 ? bit : (short)-bit;
            }
            while (k <= spec.End)
            {
                var z = ZigZag[k++];
                if (block[z] != 0) Refine(ref bits, block, z, bit);
                else
                {
                    if (r == 0)
                    {
                        block[z] = value;
                        break;
                    }
                    r--;
                }
            }
        }
    }

    private static void Refine(ref Bits bits, Span<short> block, int z, short bit)
    {
        if (block[z] == 0 || bits.Bit() == 0 || (block[z] & bit) != 0) return;
        block[z] += block[z] > 0 ? bit : (short)-bit;
    }

    private static readonly float[] Cos = BuildCos();

    private static float[] BuildCos()
    {
        var c = new float[64];
        for (var x = 0; x < 8; x++)
        for (var u = 0; u < 8; u++)
            c[x * 8 + u] = (u == 0 ? MathF.Sqrt(0.5f) : 1f) * MathF.Cos((2 * x + 1) * u * MathF.PI / 16f);
        return c;
    }

    /// <summary>Separable inverse DCT: textures are small, clarity beats speed here.</summary>
    private static void Idct(int[] block, byte[] dest, int stride, int x0, int y0)
    {
        Span<float> tmp = stackalloc float[64];
        for (var y = 0; y < 8; y++)
        for (var u = 0; u < 8; u++)
        {
            float s = 0;
            for (var v = 0; v < 8; v++) s += Cos[y * 8 + v] * block[v * 8 + u];
            tmp[y * 8 + u] = s;
        }
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
        {
            float s = 0;
            for (var u = 0; u < 8; u++) s += Cos[x * 8 + u] * tmp[y * 8 + u];
            var value = (int)MathF.Round(s / 4f + 128f);
            dest[(y0 + y) * stride + x0 + x] = (byte)Math.Clamp(value, 0, 255);
        }
    }

    private static byte[] ToRgba(Component[] comps, int width, int height, int hMax, int vMax)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            float Sample(Component c)
            {
                var sx = x * c.H / hMax;
                var sy = y * c.V / vMax;
                return c.Pixels[sy * c.BlocksW * 8 + sx];
            }
            var o = (y * width + x) * 4;
            if (comps.Length == 1)
            {
                var g = (byte)Sample(comps[0]);
                rgba[o] = rgba[o + 1] = rgba[o + 2] = g;
            }
            else
            {
                float Y = Sample(comps[0]), cb = Sample(comps[1]) - 128f, cr = Sample(comps[2]) - 128f;
                rgba[o] = Clamp(Y + 1.402f * cr);
                rgba[o + 1] = Clamp(Y - 0.344136f * cb - 0.714136f * cr);
                rgba[o + 2] = Clamp(Y + 1.772f * cb);
            }
            rgba[o + 3] = 255;
        }
        return rgba;
    }

    private static byte Clamp(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
}
