using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>What the panels are made of: buttons that say how much they matter, chips, headings, and what an empty list shows.</summary>
internal static class Ui
{
    private static readonly Vector4 Clear = Vector4.Zero;

    // ---- buttons ----

    private static bool Colored(string label, Vector2 size, Vector4 rest, Vector4 hovered, Vector4 pressed, Vector4 text)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, rest);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, pressed);
        ImGui.PushStyleColor(ImGuiCol.Text, text);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }

    /// <summary>The one thing that a panel or dialog is there for.</summary>
    public static bool Primary(string label, Vector2 size = default) => Colored(label, size, Theme.Primary, Theme.PrimaryHovered, Theme.PrimaryPressed, Theme.OnPrimary);

    /// <summary>One that only shows its shape under the mouse. When it is on, it is lit.</summary>
    public static bool Ghost(string label, string? tip = null, bool on = false, Vector2 size = default)
    {
        var clicked = on
            ? Colored(label, size, Theme.Selected, Theme.SelectedHovered, Theme.Selected, Theme.PrimaryText)
            : Colored(label, size, Clear, Theme.FieldHovered, Theme.FieldActive, Theme.Muted);
        Tip(tip);
        return clicked;
    }

    /// <summary>A square one with only a picture, which always says what it does under the mouse.</summary>
    public static bool Square(string icon, string tip, bool on = false)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(0, ImGui.GetStyle().FramePadding.Y));
        var clicked = Ghost(icon, tip, on, new Vector2(ImGui.GetFrameHeight()));
        ImGui.PopStyleVar();
        return clicked;
    }

    /// <summary>One that takes something away.</summary>
    public static bool Danger(string label, Vector2 size = default) => Colored(label, size, Theme.DangerField, Theme.Danger with { W = 0.45f }, Theme.Danger with { W = 0.6f }, Theme.Danger);

    /// <summary>A switch with rounded ends, for what a list shows.</summary>
    public static bool Chip(string label, bool on, string? tip = null)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight());
        var clicked = on
            ? Colored(label, default, Theme.Selected, Theme.SelectedHovered, Theme.Selected, Theme.PrimaryText)
            : Colored(label, default, Theme.Raised, Theme.FieldHovered, Theme.FieldActive, Theme.Muted);
        ImGui.PopStyleVar();
        Tip(tip);
        return clicked;
    }

    /// <summary>Go on at the right end of this line, where what comes is as wide as <paramref name="width"/>, or here if it is full.</summary>
    public static void AtRight(float width)
    {
        ImGui.SameLine();
        var here = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(MathF.Max(here, here + ImGui.GetContentRegionAvail().X - width));
    }

    public static float WidthOf(string label) => ImGui.CalcTextSize(label, true).X + ImGui.GetStyle().FramePadding.X * 2;

    /// <summary>Tips come with a short wait, also over what is switched off, and wrap.</summary>
    public static void Tip(string? tip)
    {
        if (tip is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.ForTooltip | ImGuiHoveredFlags.AllowWhenDisabled)) TipNow(tip);
    }

    /// <summary>A tip without a wait, for something painted by hand.</summary>
    public static void TipNow(string tip)
    {
        if (!ImGui.BeginTooltip()) return;
        ImGui.PushTextWrapPos(Theme.Grid(80));
        ImGui.TextUnformatted(tip);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    /// <summary>
    /// A part of a panel that reacts to the mouse, for what is painted by hand. A panel can be squeezed until nothing is left of it, and
    /// ImGui ends the whole program when it is asked for a button without a size: this one is never smaller than a pixel.
    /// </summary>
    public static bool Area(string id, Vector2 size) => ImGui.InvisibleButton(id, Vector2.Max(size, Vector2.One));

    // ---- fields ----

    public static bool Search(string id, ref string text, float width = -1)
    {
        ImGui.SetNextItemWidth(width);
        return ImGui.InputTextWithHint(id, Icon.Search + "  Search", ref text, 64);
    }

    /// <summary>Whatever is drawn until <see cref="EndWrong"/> has a red border: what is in it can't stay so.</summary>
    public static void BeginWrong(bool wrong)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, wrong ? MathF.Max(1, Theme.K) : 0);
        ImGui.PushStyleColor(ImGuiCol.Border, wrong ? Theme.Danger : Theme.Border);
    }

    public static void EndWrong()
    {
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    // ---- text ----

    // ImGui.Text, TextWrapped, TextColored, TextDisabled and SetTooltip take a % in their text for the place of a value that is not there,
    // which can end the program. An error message or a name can have one, so the editor writes all of its text through these.

    public static void Faint(string text) => Text(text, Theme.Faint);

    public static void Wrapped(string text) => Wrapped(text, Theme.Text);

    public static void Text(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    public static void Wrapped(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public static void Heading(string text, float size = Theme.Heading)
    {
        ImGui.PushFont(Theme.Bold, size);
        ImGui.TextUnformatted(text);
        ImGui.PopFont();
    }

    public static void Small(string text, Vector4 color)
    {
        ImGui.PushFont(null, Theme.Small);
        Wrapped(text, color);
        ImGui.PopFont();
    }

    /// <summary>In the middle of a panel that has nothing to show: what belongs here, and how it gets here.</summary>
    public static void Nothing(string icon, string title, string how)
    {
        var room = ImGui.GetContentRegionAvail();
        ImGui.Dummy(new Vector2(1, MathF.Max(0, room.Y * 0.5f - Theme.Grid(16))));
        Middle(icon, null, Theme.Title, Theme.Faint);
        Middle(title, Theme.Bold, Theme.Body, Theme.Text);
        if (ImGui.CalcTextSize(how).X < room.X) Middle(how, null, Theme.Body, Theme.Muted);
        else Wrapped(how, Theme.Muted);

        static void Middle(string text, ImFontPtr? font, float size, Vector4 color)
        {
            if (font is { } f) ImGui.PushFont(f, size); else ImGui.PushFont(null, size);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X) * 0.5f));
            Text(text, color);
            ImGui.PopFont();
        }
    }

    /// <summary>A text cut off with dots where it would not fit, in the middle of its room or at the left of it.</summary>
    public static void Clipped(ImDrawListPtr draw, Vector2 at, float room, string text, Vector4 color, bool middle = false)
    {
        var wide = ImGui.CalcTextSize(text).X;
        if (wide > room)
        {
            // Half the letters, then more or fewer of them, until as many as possible fit.
            var (fits, not) = (0, text.Length);
            while (not - fits > 1)
            {
                var half = (fits + not) / 2;
                if (ImGui.CalcTextSize(text[..half] + "...").X <= room) fits = half; else not = half;
            }
            if (fits > 0 && char.IsHighSurrogate(text[fits - 1])) fits--;
            text = text[..fits] + "...";
        }
        else if (middle) at.X += (room - wide) * 0.5f;
        draw.AddText(at, Theme.Color(color), text);
    }

    /// <summary>A ring that goes round while something is being done.</summary>
    public static void Spinner(float radius)
    {
        var side = ImGui.GetTextLineHeight();
        var middle = ImGui.GetCursorScreenPos() + new Vector2(radius, side * 0.5f);
        var from = (float)(ImGui.GetTime() * 6 % (Math.PI * 2));
        var draw = ImGui.GetWindowDrawList();
        draw.PathArcTo(middle, radius, from, from + MathF.PI * 1.4f, 20);
        draw.PathStroke(Theme.Color(Theme.Primary), 0, 2 * Theme.K);
        ImGui.Dummy(new Vector2(radius * 2, side));
    }
}
