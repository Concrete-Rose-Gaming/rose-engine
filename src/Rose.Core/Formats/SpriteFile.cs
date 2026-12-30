namespace Rose.Formats;

/// <summary>How a tag plays its frames (the values match Aseprite's).</summary>
public enum AnimationDirection : byte
{
    /// <summary>From the first frame to the last.</summary>
    Forward = 0,
    /// <summary>From the last frame to the first.</summary>
    Reverse = 1,
    /// <summary>There and back, starting with the first.</summary>
    PingPong = 2,
    /// <summary>There and back, starting with the last.</summary>
    PingPongReverse = 3,
}

/// <summary>A named frame range, e.g. "idle" or "walk".</summary>
/// <param name="Repeat">How many times the range plays before holding its last frame. 0 loops forever.</param>
/// <param name="Name">What it is called.</param>
/// <param name="From">The first frame, from 0.</param>
/// <param name="To">The last frame.</param>
/// <param name="Direction">Which way they are played.</param>
public sealed record SpriteTag(string Name, int From, int To, AnimationDirection Direction, int Repeat)
{
    /// <summary>How many frames it has.</summary>
    public int Length => To - From + 1;
}

/// <summary>
/// One frame as packed in an atlas: a rectangle of a page, trimmed to its visible pixels, and where that
/// rectangle sits on the sprite's untrimmed canvas. A fully transparent frame has a 0x0 rectangle.
/// </summary>
/// <param name="Page">Which picture of the atlas it is in.</param>
/// <param name="X">Its left edge there, in pixels.</param>
/// <param name="Y">Its top edge there, in pixels.</param>
/// <param name="Width">Its width without the empty edges.</param>
/// <param name="Height">Its height without the empty edges.</param>
/// <param name="OffsetX">How far the rectangle is from the left of the whole frame.</param>
/// <param name="OffsetY">How far the rectangle is from the top of the whole frame.</param>
/// <param name="DurationMs">How long it is shown, in thousandths of a second.</param>
public readonly record struct SpriteFrame(int Page, int X, int Y, int Width, int Height, int OffsetX, int OffsetY, int DurationMs)
{
    /// <summary>Nothing of it can be seen.</summary>
    public bool IsEmpty => Width == 0 || Height == 0;
}

/// <summary>
/// Compiled sprite (.rsprite). The pixels live in atlas pages, which are ordinary texture assets
/// referenced by id, so many sprites share one page and draw in one batch.
/// Layout (little endian): "RSPR" u32 version, u32 canvasWidth, u32 canvasHeight, f32 pivotX, f32 pivotY,
/// u32 pageCount, pageCount x 16-byte guid, u32 frameCount, per frame: u32 page, u32 x, u32 y, u32 w, u32 h,
/// u32 offsetX, u32 offsetY, u32 durationMs; u32 tagCount, per tag: utf8 name, u32 from, u32 to,
/// u8 direction, u32 repeat.
/// </summary>
public sealed class SpriteFile
{
    /// <summary>The first four bytes of a compiled sprite file.</summary>
    public const uint Magic = 0x52505352; // "RSPR"
    /// <summary>The version of the format that this engine reads and writes.</summary>
    public const uint Version = 1;
    /// <summary>The most frames that a sprite may have.</summary>
    public const int MaxFrames = 65535;
    /// <summary>The most tags that a sprite may have.</summary>
    public const int MaxTags = 4096;

    /// <summary>Size of the untrimmed frame in pixels (every frame of a sprite shares it).</summary>
    public required int CanvasWidth { get; init; }
    /// <summary>The height of a whole frame in pixels.</summary>
    public required int CanvasHeight { get; init; }
    /// <summary>Pivot as a fraction of the canvas, y down: (0,0) is the top-left corner, (0.5,1) the bottom centre.</summary>
    public required float PivotX { get; init; }
    /// <summary>Where the point that a sprite is placed by is from bottom to top, 0 to 1.</summary>
    public required float PivotY { get; init; }
    /// <summary>The pictures that its frames are packed in.</summary>
    public required IReadOnlyList<AssetId> Pages { get; init; }
    /// <summary>Its frames, in order.</summary>
    public required IReadOnlyList<SpriteFrame> Frames { get; init; }
    /// <summary>Its named animations.</summary>
    public required IReadOnlyList<SpriteTag> Tags { get; init; }

    /// <summary>Write the file in its compiled form.</summary>
    /// <param name="stream">Where to write it. It is left open.</param>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write((uint)CanvasWidth);
        w.Write((uint)CanvasHeight);
        w.Write(PivotX);
        w.Write(PivotY);
        w.Write((uint)Pages.Count);
        Span<byte> guid = stackalloc byte[16];
        foreach (var page in Pages)
        {
            page.Value.TryWriteBytes(guid);
            w.Write(guid);
        }
        w.Write((uint)Frames.Count);
        foreach (var f in Frames)
        {
            w.Write((uint)f.Page);
            w.Write((uint)f.X);
            w.Write((uint)f.Y);
            w.Write((uint)f.Width);
            w.Write((uint)f.Height);
            w.Write((uint)f.OffsetX);
            w.Write((uint)f.OffsetY);
            w.Write((uint)f.DurationMs);
        }
        w.Write((uint)Tags.Count);
        foreach (var t in Tags)
        {
            var name = System.Text.Encoding.UTF8.GetBytes(t.Name);
            w.Write((uint)name.Length);
            w.Write(name);
            w.Write((uint)t.From);
            w.Write((uint)t.To);
            w.Write((byte)t.Direction);
            w.Write((uint)t.Repeat);
        }
    }

    /// <summary>Read a compiled sprite. Throws an InvalidDataException when it is something else, damaged, or of another version.</summary>
    /// <param name="data">The bytes of the file.</param>
    public static SpriteFile Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        if (r.U32() != Magic) throw new InvalidDataException("Not an RSPR file");
        var version = r.U32();
        if (version != Version) throw new InvalidDataException($"RSPR version {version} unsupported (want {Version})");
        var cw = r.U32();
        var ch = r.U32();
        if (cw == 0 || ch == 0 || cw > TextureFile.MaxDimension || ch > TextureFile.MaxDimension)
            throw new InvalidDataException($"Bad sprite canvas {cw}x{ch}");
        var px = r.F32();
        var py = r.F32();
        if (!float.IsFinite(px) || !float.IsFinite(py)) throw new InvalidDataException("Sprite pivot is not a finite number");

        var pageCount = r.U32();
        if (pageCount > (uint)r.Remaining / 16) throw new InvalidDataException($"Page count {pageCount} runs past the end of the file");
        var pages = new AssetId[pageCount];
        for (var i = 0; i < pages.Length; i++) pages[i] = new AssetId(new Guid(r.Bytes(16)));

        var frameCount = r.U32();
        if (frameCount == 0 || frameCount > MaxFrames) throw new InvalidDataException($"Bad frame count {frameCount}");
        if (frameCount > (uint)r.Remaining / 32) throw new InvalidDataException($"Frame count {frameCount} runs past the end of the file");
        var frames = new SpriteFrame[frameCount];
        for (var i = 0; i < frames.Length; i++)
        {
            uint page = r.U32(), x = r.U32(), y = r.U32(), w = r.U32(), h = r.U32(), ox = r.U32(), oy = r.U32(), ms = r.U32();
            var empty = w == 0 || h == 0;
            if (!empty && page >= pageCount) throw new InvalidDataException($"Frame {i} uses page {page} of {pageCount}");
            if (x > TextureFile.MaxDimension || y > TextureFile.MaxDimension || w > TextureFile.MaxDimension || h > TextureFile.MaxDimension
                || x + w > TextureFile.MaxDimension || y + h > TextureFile.MaxDimension)
                throw new InvalidDataException($"Frame {i} rectangle is outside any texture");
            if ((ulong)ox + w > cw || (ulong)oy + h > ch) throw new InvalidDataException($"Frame {i} does not fit its {cw}x{ch} canvas");
            if (ms > ushort.MaxValue) throw new InvalidDataException($"Frame {i} duration {ms} ms is out of range");
            frames[i] = new SpriteFrame((int)page, (int)x, (int)y, (int)w, (int)h, (int)ox, (int)oy, (int)ms);
        }

        var tagCount = r.U32();
        if (tagCount > MaxTags) throw new InvalidDataException($"Bad tag count {tagCount}");
        var tags = new SpriteTag[tagCount];
        for (var i = 0; i < tags.Length; i++)
        {
            var name = r.Utf8();
            uint from = r.U32(), to = r.U32();
            var dir = r.U8();
            var repeat = r.U32();
            if (from > to || to >= frameCount) throw new InvalidDataException($"Tag '{name}' range {from}..{to} is outside 0..{frameCount - 1}");
            if (dir > (byte)AnimationDirection.PingPongReverse) throw new InvalidDataException($"Tag '{name}' has unknown direction {dir}");
            if (repeat > ushort.MaxValue) throw new InvalidDataException($"Tag '{name}' repeat {repeat} is out of range");
            tags[i] = new SpriteTag(name, (int)from, (int)to, (AnimationDirection)dir, (int)repeat);
        }
        if (r.Remaining != 0) throw new InvalidDataException("Trailing bytes after the sprite data");
        return new SpriteFile { CanvasWidth = (int)cw, CanvasHeight = (int)ch, PivotX = px, PivotY = py, Pages = pages, Frames = frames, Tags = tags };
    }
}
