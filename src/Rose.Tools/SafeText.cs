using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Tools;

/// <summary>
/// Text that comes from somewhere else: a name, an error, a file. ImGui's own Text, TextColored, TextWrapped, TextDisabled, LabelText and
/// tooltips take theirs for a pattern to fill in, as printf does, so a "100% sure" in it reads memory that is not there and ends the
/// program without a word. Those are for words written in the code and nothing else.
/// </summary>
public static class SafeText
{
    /// <summary>In a colour.</summary>
    /// <param name="color">The colour.</param>
    /// <param name="text">What to show.</param>
    public static void Colored(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Faint, for what matters less.</summary>
    /// <param name="text">What to show.</param>
    public static void Faint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    /// <summary>In as many lines as it takes.</summary>
    /// <param name="text">What to show.</param>
    public static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>Beside the mouse while it is over the last thing drawn.</summary>
    /// <param name="text">What to show.</param>
    public static void ItemTooltip(string text)
    {
        if (!ImGui.BeginItemTooltip()) return;
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    /// <summary>A name and its value, where a field would be.</summary>
    /// <param name="label">The name.</param>
    /// <param name="text">The value.</param>
    public static void Labelled(string label, string text)
    {
        var from = ImGui.GetCursorPosX();
        ImGui.TextUnformatted(text);
        ImGui.SameLine(from + ImGui.CalcItemWidth() + ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.TextUnformatted(label);
    }
}
