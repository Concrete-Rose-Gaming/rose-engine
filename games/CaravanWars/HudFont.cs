using System.Numerics;
using Rose;
using Rose.Gpu;
using Rose.Render;

namespace CaravanWars;

public readonly record struct Glyph(int X, int Y, int Width, float Advance);

/// <summary>
/// One baked size of the HUD font. Positions are screen pixels from the top-left corner with +y down,
/// which is how layouts are written; drawing converts to the engine's bottom-left UI space.
/// </summary>
public sealed partial class HudFont(int height, Glyph[] glyphs)
{
    public int Height => height;

    private Glyph For(char c) => glyphs[c is >= ' ' and <= '~' ? c - ' ' : '?' - ' '];

    public float Measure(string text)
    {
        var w = 0f;
        foreach (var c in text) w += For(c).Advance;
        return w;
    }

    public void Draw(Renderer renderer, Handle<Texture> atlas, string text, Vector2 topLeft, Vector4 color, int layer = 1)
    {
        var x = topLeft.X;
        foreach (var c in text)
        {
            var g = For(c);
            // Whole pixels keep the glyphs sharp.
            if (c != ' ') Quad(renderer, atlas, new Vector2(MathF.Round(x) - 1, MathF.Round(topLeft.Y)), new Vector2(g.Width, height), new Vector2(g.X, g.Y), new Vector2(g.Width, height), color, layer);
            x += g.Advance;
        }
    }

    /// <summary>A filled rectangle, drawn with the atlas's solid white corner.</summary>
    public static void Panel(Renderer renderer, Handle<Texture> atlas, Vector2 topLeft, Vector2 size, Vector4 color, int layer = 0) =>
        Quad(renderer, atlas, topLeft, size, new Vector2(1, 1), new Vector2(2, 2), color, layer);

    private static void Quad(Renderer renderer, Handle<Texture> atlas, Vector2 topLeft, Vector2 size, Vector2 source, Vector2 sourceSize, Vector4 color, int layer)
    {
        var uv = new Vector4(source.X / AtlasWidth, source.Y / AtlasHeight, sourceSize.X / AtlasWidth, sourceSize.Y / AtlasHeight);
        var premultiplied = new Vector4(new Vector3(color.X, color.Y, color.Z) * color.W, color.W);
        renderer.Ui.Draw(atlas, new Vector3(topLeft.X, renderer.Viewport.Height - topLeft.Y - size.Y, 0), size, uv, premultiplied, origin: Vector2.Zero, layer: layer);
    }
}
