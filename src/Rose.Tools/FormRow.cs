using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Tools;

/// <summary>A row of a form: what it is about on the left, and the field for it on the right, with all fields of a panel below each other.</summary>
public static class FormRow
{
    /// <summary>How much of the width the names get.</summary>
    private const float LabelShare = 0.38f;
    private static readonly uint[] AxisColors = [0xFF6060E0, 0xFF60C070, 0xFFE09050];

    /// <summary>Write the name of the next field and make the field as wide as the rest of the row. Its own label is then hidden with ##.</summary>
    /// <param name="keep">Room to leave free at the end of the row, as for a button.</param>
    public static void Label(string label, string? tip = null, float keep = 0)
    {
        var from = ImGui.GetCursorPosX();
        var right = from + ImGui.GetContentRegionAvail().X;
        // From the edge of the window and not from here, so that rows further in still line up with the others.
        var edge = MathF.Min(from, ImGui.GetStyle().WindowPadding.X);
        var column = MathF.Max(edge + (right - edge) * LabelShare, from + ImGui.GetFontSize() * 2);
        ImGui.AlignTextToFramePadding();
        var at = ImGui.GetCursorScreenPos();
        var space = column - from - ImGui.GetStyle().ItemInnerSpacing.X;
        ImGui.PushClipRect(at, at + new Vector2(space, ImGui.GetFrameHeight() * 2), true);
        ImGui.TextUnformatted(label);
        ImGui.PopClipRect();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.ForTooltip) && (tip is not null || ImGui.CalcTextSize(label).X > space)) TipNow(tip ?? label);
        ImGui.SameLine(column);
        ImGui.SetNextItemWidth(MathF.Max(ImGui.GetFontSize() * 2, right - column - keep));
    }

    /// <summary>What the last item is for, when the mouse rests on it. ImGui's own SetItemTooltip takes a % in a text for the place of a value, which can end the program.</summary>
    internal static void Tip(string tip)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.ForTooltip)) TipNow(tip);
    }

    private static void TipNow(string tip)
    {
        if (!ImGui.BeginTooltip()) return;
        ImGui.TextUnformatted(tip);
        ImGui.EndTooltip();
    }

    /// <summary>How to write a number as short as it can be, with three decimals at most: 1 and not 1.000.</summary>
    internal static string Format(double value)
    {
        value = Math.Abs(value);
        for (var d = 0; d < 3; d++) if (Math.Abs(value - Math.Round(value, d)) < 0.0005) return d switch { 0 => "%.0f", 1 => "%.1f", _ => "%.2f" };
        return "%.3f";
    }

    /// <summary>A number to drag or type. Dragging leaves no more decimals than can be seen.</summary>
    public static bool Drag(string id, ref float value, float speed)
    {
        // Rounding is done here, because ImGui would round to what is shown now: from 1 on only to whole numbers.
        var changed = ImGui.DragFloat(id, ref value, speed, 0, 0, Format(value), ImGuiSliderFlags.NoRoundToFormat);
        if (changed && !ImGui.GetIO().WantTextInput) value = MathF.Round(value, 3);
        return changed;
    }

    public static bool Slider(string id, ref float value, float min, float max)
    {
        var changed = ImGui.SliderFloat(id, ref value, min, max, Format(value), ImGuiSliderFlags.NoRoundToFormat);
        if (changed && !ImGui.GetIO().WantTextInput) value = Math.Clamp(MathF.Round(value, 3), MathF.Min(min, max), MathF.Max(min, max));
        return changed;
    }

    public static bool Drag(string id, ref Vector2 value, float speed)
    {
        Span<float> parts = [value.X, value.Y];
        if (!Parts(id, parts, speed, axes: false)) return false;
        value = new Vector2(parts[0], parts[1]);
        return true;
    }

    /// <summary>Three numbers for a place, a turn or a size, each marked with the colour of its axis.</summary>
    public static bool Axes(string id, ref Vector3 value, float speed)
    {
        Span<float> parts = [value.X, value.Y, value.Z];
        if (!Parts(id, parts, speed, axes: true)) return false;
        value = new Vector3(parts[0], parts[1], parts[2]);
        return true;
    }

    private static bool Parts(string id, Span<float> parts, float speed, bool axes)
    {
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var wide = MathF.Floor((ImGui.CalcItemWidth() - gap * (parts.Length - 1)) / parts.Length);
        var changed = false;
        // One item to the outside, so that a tip or a question about it is about all of them.
        ImGui.PushID(id);
        ImGui.BeginGroup();
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            ImGui.PushID(i);
            ImGui.SetNextItemWidth(wide);
            changed |= Drag("##part", ref parts[i], speed);
            ImGui.PopID();
            if (!axes) continue;
            var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            ImGui.GetWindowDrawList().AddRectFilled(min + new Vector2(3, 6), new(min.X + 5, max.Y - 6), AxisColors[i], 1);
        }
        ImGui.EndGroup();
        ImGui.PopID();
        return changed;
    }

    /// <summary>"BoxCollider" as "Box Collider".</summary>
    public static string Spaced(string name)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }
}
