using System.Security.Cryptography;
using System.Text;
using Rose.Formats;

namespace Rose.Forge;

/// <summary>
/// MaxRects bin packing (best short side fit), after Jukka Jylänki's "A Thousand Ways to Pack the Bin".
/// Deterministic: the same rectangles in the same order always land in the same places.
/// </summary>
public sealed class MaxRectsPacker
{
    private readonly List<Rect> _free = new();
    public int Width { get; }
    public int Height { get; }

    public readonly record struct Rect(int X, int Y, int W, int H)
    {
        public int Right => X + W;
        public int Bottom => Y + H;
        public bool Contains(Rect o) => o.X >= X && o.Y >= Y && o.Right <= Right && o.Bottom <= Bottom;
        public bool Overlaps(Rect o) => o.X < Right && o.Right > X && o.Y < Bottom && o.Bottom > Y;
    }

    public MaxRectsPacker(int width, int height)
    {
        Width = width;
        Height = height;
        _free.Add(new Rect(0, 0, width, height));
    }

    /// <summary>Place a w x h rectangle, or return null when it does not fit anywhere.</summary>
    public Rect? Insert(int w, int h)
    {
        Rect? best = null;
        int bestShort = int.MaxValue, bestLong = int.MaxValue;
        foreach (var f in _free)
        {
            if (f.W < w || f.H < h) continue;
            int dx = f.W - w, dy = f.H - h;
            int shortFit = Math.Min(dx, dy), longFit = Math.Max(dx, dy);
            if (shortFit < bestShort || (shortFit == bestShort && longFit < bestLong))
            {
                best = new Rect(f.X, f.Y, w, h);
                bestShort = shortFit;
                bestLong = longFit;
            }
        }
        if (best is not { } placed) return null;

        var count = _free.Count;
        for (var i = 0; i < count; i++)
        {
            if (!_free[i].Overlaps(placed)) continue;
            Split(_free[i], placed);
            _free.RemoveAt(i);
            i--;
            count--;
        }
        Prune();
        return placed;
    }

    private void Split(Rect f, Rect used)
    {
        if (used.X > f.X) _free.Add(new Rect(f.X, f.Y, used.X - f.X, f.H));
        if (used.Right < f.Right) _free.Add(new Rect(used.Right, f.Y, f.Right - used.Right, f.H));
        if (used.Y > f.Y) _free.Add(new Rect(f.X, f.Y, f.W, used.Y - f.Y));
        if (used.Bottom < f.Bottom) _free.Add(new Rect(f.X, used.Bottom, f.W, f.Bottom - used.Bottom));
    }

    private void Prune()
    {
        for (var i = 0; i < _free.Count; i++)
        {
            for (var j = i + 1; j < _free.Count; j++)
            {
                if (_free[j].Contains(_free[i])) { _free.RemoveAt(i--); break; }
                if (_free[i].Contains(_free[j])) _free.RemoveAt(j--);
            }
        }
    }
}

/// <summary>One sprite going into an atlas group.</summary>
public sealed record AtlasMember(AssetId Id, string Name, SpriteSource Source, (float X, float Y) Pivot);

/// <summary>What packing a group produced: the page textures and one compiled sprite per member.</summary>
public sealed record AtlasResult(IReadOnlyList<(AssetId Id, string Name, TextureFile Texture)> Pages,
    IReadOnlyList<(AssetId Id, SpriteFile Sprite)> Sprites);

/// <summary>
/// Packs the frames of several sprites into shared texture pages: trims each frame to its visible pixels,
/// stores identical frames once, extrudes each rectangle's edge by one pixel so filtering and rounding
/// never pull in a neighbour, and fills pages of up to <c>maxSize</c> square (power of two sides).
/// </summary>
public static class AtlasBuilder
{
    /// <summary>Bump when the packed output would change for the same input.</summary>
    public const int Version = 1;
    public const int Extrude = 1;
    public const int DefaultMaxSize = 2048;

    private sealed record Image(int W, int H, byte[] Pixels, int Hash)
    {
        public int Page;
        public int X, Y;
    }

    public static AtlasResult Build(string group, IReadOnlyList<AtlasMember> members, int maxSize = DefaultMaxSize)
    {
        if (maxSize < 16 || maxSize > TextureFile.MaxDimension || (maxSize & (maxSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(maxSize), $"atlas size {maxSize} must be a power of two from 16 to {TextureFile.MaxDimension}");

        // 1. Trim every frame and dedupe identical images.
        var unique = new List<Image>();
        var byHash = new Dictionary<int, List<Image>>();
        var placements = new List<(Image? Image, int OffsetX, int OffsetY)[]>();
        foreach (var m in members)
        {
            var src = m.Source;
            if (src.Frames.Count == 0) throw new InvalidDataException($"{m.Name}: no frames");
            if (src.Frames.Count > SpriteFile.MaxFrames) throw new InvalidDataException($"{m.Name}: {src.Frames.Count} frames is more than {SpriteFile.MaxFrames}");
            if (src.Tags.Count > SpriteFile.MaxTags) throw new InvalidDataException($"{m.Name}: {src.Tags.Count} tags is more than {SpriteFile.MaxTags}");
            var list = new (Image?, int, int)[src.Frames.Count];
            for (var f = 0; f < src.Frames.Count; f++)
            {
                var trimmed = Trim(src.Frames[f], src.Width, src.Height, out var ox, out var oy);
                if (trimmed is null) { list[f] = (null, 0, 0); continue; }
                if (trimmed.W + 2 * Extrude > maxSize || trimmed.H + 2 * Extrude > maxSize)
                    throw new InvalidDataException($"{m.Name}: frame {f} is {trimmed.W}x{trimmed.H}, too big for a {maxSize} atlas page");
                if (!byHash.TryGetValue(trimmed.Hash, out var bucket)) byHash[trimmed.Hash] = bucket = new List<Image>();
                var same = bucket.FirstOrDefault(b => b.W == trimmed.W && b.H == trimmed.H && b.Pixels.AsSpan().SequenceEqual(trimmed.Pixels));
                if (same is null) { bucket.Add(trimmed); unique.Add(trimmed); same = trimmed; }
                list[f] = (same, ox, oy);
            }
            placements.Add(list);
        }

        // 2. Pack: biggest first (stable on ties), filling one page at a time, then shrink each page.
        var order = unique.Select((img, i) => (img, i))
            .OrderByDescending(p => Math.Max(p.img.W, p.img.H)).ThenByDescending(p => p.img.W * p.img.H).ThenBy(p => p.i)
            .Select(p => p.img).ToList();
        var pageSizes = new List<(int W, int H)>();
        var remaining = order;
        while (remaining.Count > 0)
        {
            var page = pageSizes.Count;
            // Smallest page (by area, then squarest) that takes everything left; else fill a full-size page.
            var area = remaining.Sum(i => (long)(i.W + 2 * Extrude) * (i.H + 2 * Extrude));
            (int W, int H)? fit = null;
            foreach (var (w, h) in Candidates(area, maxSize))
            {
                if (TryPack(remaining, w, h, page, out _)) { fit = (w, h); break; }
            }
            if (fit is { } size)
            {
                pageSizes.Add(size);
                remaining = [];
            }
            else
            {
                TryPack(remaining, maxSize, maxSize, page, out var left);
                pageSizes.Add(Shrink(remaining.Except(left).ToList(), maxSize));
                remaining = left;
            }
        }

        // 3. Blit pages (premultiplied, like every other texture).
        var pages = new List<(AssetId, string, TextureFile)>();
        var pixels = pageSizes.Select(s => new byte[s.W * s.H * 4]).ToArray();
        foreach (var img in unique) Blit(img, pixels[img.Page], pageSizes[img.Page].W, pageSizes[img.Page].H);
        for (var p = 0; p < pageSizes.Count; p++)
        {
            TextureImporter.Premultiply(pixels[p]);
            var texture = new TextureFile { Format = TexturePixelFormat.Rgba8Premultiplied, Width = pageSizes[p].W, Height = pageSizes[p].H, Mips = [pixels[p]] };
            pages.Add((PageId(group, p), PageName(group, p), texture));
        }

        // 4. One sprite file per member, listing only the pages it uses.
        var sprites = new List<(AssetId, SpriteFile)>();
        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            var used = placements[i].Where(p => p.Image is not null).Select(p => p.Image!.Page).Distinct().Order().ToList();
            var frames = new SpriteFrame[placements[i].Length];
            for (var f = 0; f < frames.Length; f++)
            {
                var (img, ox, oy) = placements[i][f];
                var ms = Math.Clamp(m.Source.DurationsMs[f], 0, ushort.MaxValue);
                frames[f] = img is null
                    ? new SpriteFrame(0, 0, 0, 0, 0, 0, 0, ms)
                    : new SpriteFrame(used.IndexOf(img.Page), img.X, img.Y, img.W, img.H, ox, oy, ms);
            }
            var file = new SpriteFile
            {
                CanvasWidth = m.Source.Width, CanvasHeight = m.Source.Height, PivotX = m.Pivot.X, PivotY = m.Pivot.Y,
                Pages = used.Select(p => pages[p].Item1).ToList(), Frames = frames, Tags = m.Source.Tags,
            };
            sprites.Add((m.Id, file));
        }
        return new AtlasResult(pages, sprites);
    }

    /// <summary>Stable id of an atlas page, derived from the group name so references survive rebuilds.</summary>
    public static AssetId PageId(string group, int page)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"rose-atlas-page\0{group}\0{page}"));
        return new AssetId(new Guid(hash.AsSpan(0, 16)));
    }

    public static string PageName(string group, int page) => $"Atlases/{group}/{page}";

    private static bool TryPack(List<Image> images, int w, int h, int page, out List<Image> left)
    {
        var packer = new MaxRectsPacker(w, h);
        left = new List<Image>();
        foreach (var img in images)
        {
            if (packer.Insert(img.W + 2 * Extrude, img.H + 2 * Extrude) is { } r) { img.X = r.X + Extrude; img.Y = r.Y + Extrude; img.Page = page; }
            else left.Add(img);
        }
        return left.Count == 0;
    }

    /// <summary>Power-of-two page sizes below the maximum with at least this area, smallest and squarest first.</summary>
    private static IEnumerable<(int W, int H)> Candidates(long area, int maxSize)
    {
        var sizes = new List<(int W, int H)>();
        for (var w = 16; w <= maxSize; w *= 2)
            for (var h = 16; h <= maxSize; h *= 2)
                if ((long)w * h >= area && !(w == maxSize && h == maxSize)) sizes.Add((w, h));
        return sizes.OrderBy(s => (long)s.W * s.H).ThenBy(s => Math.Abs(BitOperationsLog(s.W) - BitOperationsLog(s.H))).ThenByDescending(s => s.W);
    }

    private static int BitOperationsLog(int v) => System.Numerics.BitOperations.Log2((uint)v);

    /// <summary>Smallest power-of-two page that still holds these images where they are (they are packed toward the origin).</summary>
    private static (int W, int H) Shrink(List<Image> placed, int maxSize)
    {
        int right = 1, bottom = 1;
        foreach (var img in placed) { right = Math.Max(right, img.X + img.W + Extrude); bottom = Math.Max(bottom, img.Y + img.H + Extrude); }
        return (Math.Min(maxSize, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)right)),
                Math.Min(maxSize, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)bottom)));
    }

    private static Image? Trim(byte[] rgba, int w, int h, out int ox, out int oy)
    {
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (rgba[(y * w + x) * 4 + 3] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        ox = oy = 0;
        if (maxX < 0) return null;
        ox = minX;
        oy = minY;
        int tw = maxX - minX + 1, th = maxY - minY + 1;
        var px = new byte[tw * th * 4];
        for (var y = 0; y < th; y++)
            rgba.AsSpan(((minY + y) * w + minX) * 4, tw * 4).CopyTo(px.AsSpan(y * tw * 4));
        // Fully transparent pixels compare equal whatever colour they carried.
        for (var i = 0; i < px.Length; i += 4) if (px[i + 3] == 0) px[i] = px[i + 1] = px[i + 2] = 0;
        var hash = new HashCode();
        hash.Add(tw);
        hash.Add(th);
        hash.AddBytes(px);
        return new Image(tw, th, px, hash.ToHashCode());
    }

    private static void Blit(Image img, byte[] page, int pw, int ph)
    {
        for (var y = -Extrude; y < img.H + Extrude; y++)
        {
            var sy = Math.Clamp(y, 0, img.H - 1);
            var dy = img.Y + y;
            if (dy < 0 || dy >= ph) continue;
            for (var x = -Extrude; x < img.W + Extrude; x++)
            {
                var sx = Math.Clamp(x, 0, img.W - 1);
                var dx = img.X + x;
                if (dx < 0 || dx >= pw) continue;
                img.Pixels.AsSpan((sy * img.W + sx) * 4, 4).CopyTo(page.AsSpan((dy * pw + dx) * 4));
            }
        }
    }
}
