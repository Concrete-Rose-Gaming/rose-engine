using System.IO.Compression;
using System.Text;

namespace Rose.Tests;

/// <summary>Builds small .aseprite files for tests, following the published file spec.</summary>
internal sealed class AsepriteWriter(int width, int height, int depth = 32)
{
    private readonly List<List<byte[]>> _frames = new();
    private readonly List<int> _durations = new();
    public uint HeaderFlags { get; set; } = 1; // layer opacity valid
    public byte TransparentIndex { get; set; }

    public AsepriteWriter Frame(int durationMs = 100)
    {
        _frames.Add(new List<byte[]>());
        _durations.Add(durationMs);
        return this;
    }

    private AsepriteWriter Chunk(ushort type, byte[] data)
    {
        var c = new byte[6 + data.Length];
        BitConverter.TryWriteBytes(c.AsSpan(0), (uint)c.Length);
        BitConverter.TryWriteBytes(c.AsSpan(4), type);
        data.CopyTo(c, 6);
        _frames[^1].Add(c);
        return this;
    }

    private static byte[] Build(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) write(w);
        return ms.ToArray();
    }

    private static void Str(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write((ushort)b.Length);
        w.Write(b);
    }

    public AsepriteWriter Layer(string name, bool visible = true, int type = 0, int level = 0, int blend = 0, byte opacity = 255, bool background = false, bool reference = false) =>
        Chunk(0x2004, Build(w =>
        {
            w.Write((ushort)((visible ? 1 : 0) | 2 | (background ? 8 : 0) | (reference ? 64 : 0)));
            w.Write((ushort)type);
            w.Write((ushort)level);
            w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)blend);
            w.Write(opacity);
            w.Write(new byte[3]);
            Str(w, name);
            if (type == 2) w.Write(0u);
        }));

    /// <summary>A cel; pixels are bytes in the file's depth (RGBA, gray+alpha, or palette index).</summary>
    public AsepriteWriter Cel(int layer, int x, int y, int w, int h, byte[] pixels, bool compressed = true, byte opacity = 255, short z = 0) =>
        Chunk(0x2005, Build(bw =>
        {
            bw.Write((ushort)layer); bw.Write((short)x); bw.Write((short)y); bw.Write(opacity);
            bw.Write((ushort)(compressed ? 2 : 0)); bw.Write(z); bw.Write(new byte[5]);
            bw.Write((ushort)w); bw.Write((ushort)h);
            if (!compressed) { bw.Write(pixels); return; }
            using var ms = new MemoryStream();
            using (var z2 = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z2.Write(pixels);
            bw.Write(ms.ToArray());
        }));

    public AsepriteWriter LinkedCel(int layer, int frame) =>
        Chunk(0x2005, Build(bw =>
        {
            bw.Write((ushort)layer); bw.Write((short)0); bw.Write((short)0); bw.Write((byte)255);
            bw.Write((ushort)1); bw.Write((short)0); bw.Write(new byte[5]);
            bw.Write((ushort)frame);
        }));

    public AsepriteWriter RawChunk(ushort type, byte[] data) => Chunk(type, data);

    public AsepriteWriter Tags(params (string Name, int From, int To, int Direction, int Repeat)[] tags) =>
        Chunk(0x2018, Build(w =>
        {
            w.Write((ushort)tags.Length);
            w.Write(new byte[8]);
            foreach (var t in tags)
            {
                w.Write((ushort)t.From); w.Write((ushort)t.To); w.Write((byte)t.Direction); w.Write((ushort)t.Repeat);
                w.Write(new byte[6 + 3 + 1]);
                Str(w, t.Name);
            }
        }));

    public AsepriteWriter Palette(params uint[] rgba) =>
        Chunk(0x2019, Build(w =>
        {
            w.Write((uint)rgba.Length); w.Write(0u); w.Write((uint)(rgba.Length - 1)); w.Write(new byte[8]);
            foreach (var c in rgba) { w.Write((ushort)0); w.Write((byte)c); w.Write((byte)(c >> 8)); w.Write((byte)(c >> 16)); w.Write((byte)(c >> 24)); }
        }));

    public AsepriteWriter PivotSlice(string name, int x, int y, int w, int h, (int X, int Y)? pivot) =>
        Chunk(0x2022, Build(bw =>
        {
            bw.Write(1u); bw.Write(pivot is null ? 0u : 2u); bw.Write(0u);
            Str(bw, name);
            bw.Write(0u); bw.Write(x); bw.Write(y); bw.Write((uint)w); bw.Write((uint)h);
            if (pivot is { } p) { bw.Write(p.X); bw.Write(p.Y); }
        }));

    public byte[] ToArray()
    {
        var frames = _frames.Select((chunks, i) => Build(w =>
        {
            var body = chunks.SelectMany(c => c).ToArray();
            w.Write((uint)(16 + body.Length));
            w.Write((ushort)0xF1FA);
            w.Write((ushort)Math.Min(chunks.Count, 0xFFFF));
            w.Write((ushort)_durations[i]);
            w.Write((ushort)0);
            w.Write((uint)chunks.Count);
            w.Write(body);
        })).ToList();
        var total = 128 + frames.Sum(f => f.Length);
        return Build(w =>
        {
            w.Write((uint)total); w.Write((ushort)0xA5E0); w.Write((ushort)frames.Count);
            w.Write((ushort)width); w.Write((ushort)height); w.Write((ushort)depth);
            w.Write(HeaderFlags); w.Write((ushort)100); w.Write(0u); w.Write(0u);
            w.Write(TransparentIndex); w.Write(new byte[3]); w.Write((ushort)0);
            w.Write((byte)1); w.Write((byte)1); w.Write((short)0); w.Write((short)0); w.Write((ushort)16); w.Write((ushort)16);
            w.Write(new byte[84]);
            foreach (var f in frames) w.Write(f);
        });
    }

    public static byte[] Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
        return px;
    }
}
