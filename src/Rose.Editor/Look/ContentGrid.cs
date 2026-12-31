using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>Cards beside and below each other, each with a picture, a name and what it is.</summary>
internal sealed class ContentGrid(float width)
{
    private readonly float _side = Theme.Grid(24), _gap = Theme.Grid(2);
    private int PerRow => Math.Max(1, (int)((width + _gap) / (_side + _gap)));

    public int Count { get; private set; }

    /// <param name="paint">Draws the picture, if there is one. The icon stands in its place otherwise.</param>
    /// <param name="after">Called while the card is the last item, as for dragging it.</param>
    public bool Tile(string id, string name, string kind, string icon, bool on, bool wrong, Func<ImDrawListPtr, Vector2, float, bool> paint, Action after)
    {
        if (Count++ % PerRow != 0) ImGui.SameLine(0, _gap);
        ImGui.PushID(id);
        var line = ImGui.GetTextLineHeight();
        var pad = Theme.Grid(1.5f);
        var picture = _side - pad * 2;
        var size = new Vector2(_side, pad * 2 + picture + line * 2);
        var at = ImGui.GetCursorScreenPos();
        var clicked = Ui.Area("card", size);
        var (hovered, held) = (ImGui.IsItemHovered(), ImGui.IsItemActive());
        // Of a project with a thousand files, only those that can be seen are painted.
        if (ImGui.IsItemVisible())
        {
            Ui.Tip($"{name}\n{kind}");
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at, at + size, Theme.Color(on ? Theme.Selected : held ? Theme.FieldActive : hovered ? Theme.FieldHovered : Theme.Raised), Theme.Grid(2));
            if (on || wrong) draw.AddRect(at, at + size, Theme.Color(wrong ? Theme.Danger : Theme.Primary), Theme.Grid(2), 0, 1.5f * Theme.K);
            var corner = at + new Vector2(pad);
            if (!paint(draw, corner, picture))
            {
                ImGui.PushFont(null, 32);
                var wide = ImGui.CalcTextSize(icon);
                draw.AddText(corner + (new Vector2(picture) - wide) * 0.5f, Theme.Color(wrong ? Theme.Danger : Theme.Muted), icon);
                ImGui.PopFont();
            }
            var text = corner + new Vector2(0, picture + Theme.Grid(0.5f));
            Ui.Clipped(draw, text, picture, name, on ? Theme.PrimaryText : Theme.Text, middle: true);
            ImGui.PushFont(null, Theme.Small);
            Ui.Clipped(draw, text + new Vector2(0, line), picture, kind, wrong ? Theme.Danger : Theme.Faint, middle: true);
            ImGui.PopFont();
        }
        after();
        ImGui.PopID();
        return clicked || (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left));
    }
}
