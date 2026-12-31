using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>Short messages that slide up at the bottom of the window and go away: something that was asked for is done.</summary>
internal sealed class Toasts
{
    private const double Stays = 2.6, Moves = 0.18;

    private readonly record struct Toast(string Icon, string Text, Vector4 Color, double At);

    private readonly List<Toast> _all = new();

    public void Done(string text) => Show(Icon.Done, text, Theme.Success);
    public void Failed(string text) => Show(Icon.Error, text, Theme.Danger);

    private void Show(string icon, string text, Vector4 color)
    {
        _all.RemoveAll(t => t.Text == text); // the same again takes the place of the first
        _all.Add(new Toast(icon, text, color, Now));
        if (_all.Count > 3) _all.RemoveAt(0);
    }

    private static double Now => Environment.TickCount64 / 1000.0;

    public void Draw(Vector2 bottomMiddle)
    {
        _all.RemoveAll(t => Now - t.At > Stays);
        var draw = ImGui.GetForegroundDrawList();
        var pad = new Vector2(Theme.Grid(4), Theme.Grid(2.5f));
        var y = bottomMiddle.Y - Theme.Grid(4);
        for (var i = _all.Count - 1; i >= 0; i--)
        {
            var t = _all[i];
            var age = Now - t.At;
            var shown = (float)Math.Clamp(Math.Min(age / Moves, (Stays - age) / Moves), 0, 1);
            var icon = t.Icon + "  ";
            var (wideIcon, wide) = (ImGui.CalcTextSize(icon).X, ImGui.CalcTextSize(t.Text).X);
            var size = new Vector2(wideIcon + wide, ImGui.GetTextLineHeight()) + pad * 2;
            var at = new Vector2(MathF.Round(bottomMiddle.X - size.X * 0.5f), MathF.Round(y - size.Y + (1 - shown) * Theme.Grid(4)));
            // Above everything, so its shadow is the strongest there is.
            for (var s = 1; s <= 4; s++) draw.AddRectFilled(at - new Vector2(s * 2, s), at + size + new Vector2(s * 2, s * 3), Theme.Color(new(0, 0, 0, 0.09f * shown)), Theme.Grid(3));
            draw.AddRectFilled(at, at + size, Theme.Color(Theme.Raised with { W = shown }), Theme.Grid(2));
            draw.AddRect(at, at + size, Theme.Color(Theme.FieldHovered with { W = shown }), Theme.Grid(2));
            draw.AddText(at + pad, Theme.Color(t.Color with { W = shown }), icon);
            draw.AddText(at + pad + new Vector2(wideIcon, 0), Theme.Color(Theme.Text with { W = shown }), t.Text);
            y -= (size.Y + Theme.Grid(2)) * shown;
        }
    }
}
