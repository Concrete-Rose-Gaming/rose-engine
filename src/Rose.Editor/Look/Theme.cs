using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>
/// The colours, letters and distances of the editor. In the dark, what is nearer is lighter: the window, the panels on it, cards on those,
/// and fields on those. Rose is for what is chosen and for the one thing to press; red, yellow, green and blue only for what they mean.
/// </summary>
internal static unsafe class Theme
{
    public static readonly Vector4
        Window = Rgb(0x121017), Panel = Rgb(0x1A1721), Raised = Rgb(0x231F2C), Field = Rgb(0x2A2535), FieldHovered = Rgb(0x352F43), FieldActive = Rgb(0x40384F),
        Border = Rgb(0x2E2939), Text = Rgb(0xECE9F2), Muted = Rgb(0xA59EB5), Faint = Rgb(0x786F8A),
        Primary = Rgb(0xCC4D6B), PrimaryHovered = Rgb(0xDC6480), PrimaryPressed = Rgb(0xB03C58), PrimaryText = Rgb(0xFFB6C6), OnPrimary = Rgb(0xFFFFFF),
        Selected = Rgb(0x4A2836), SelectedHovered = Rgb(0x5A3142),
        Danger = Rgb(0xF07D76), DangerField = Rgb(0x47262B), Warning = Rgb(0xEBBE62), Success = Rgb(0x6CC799), Link = Rgb(0x8ABAF0);

    /// <summary>Text sizes: small print, everything, headings of a card, the title of a page, and code to work on.</summary>
    public const float Small = 13, Body = 16, Heading = 20, Title = 28, Coding = 18;

    public static ImFontPtr Regular { get; private set; }
    public static ImFontPtr Bold { get; private set; }
    public static ImFontPtr Code { get; private set; }

    /// <summary>How much bigger everything is on this screen than on an ordinary one.</summary>
    public static float K => ImGui.GetStyle().FontScaleDpi;

    /// <summary>A distance in the grid that everything stands on, four pixels wide.</summary>
    public static float Grid(float steps) => steps * 4 * K;

    public static uint Color(Vector4 color) => ImGui.GetColorU32(color);

    /// <summary>The part of Unicode that fonts may use for anything. ImGui reads it as long as the font is there, so it is never freed.</summary>
    private static readonly uint* PrivateLetters = Lasting([0xE000, 0xF8FF, 0]);

    private static uint* Lasting(ReadOnlySpan<uint> values)
    {
        var all = (uint*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)values.Length, sizeof(uint));
        values.CopyTo(new Span<uint>(all, values.Length));
        return all;
    }

    public static void Apply(string fontFolder, float scale)
    {
        Regular = Letters("Inter-Regular.ttf", Body);
        Bold = Letters("Inter-SemiBold.ttf", Body);
        Code = Letters("JetBrainsMono-Regular.ttf", Body);
        var style = ImGui.GetStyle();
        Distances(style);
        style.ScaleAllSizes(scale);
        style.FontScaleDpi = scale;
        Colors(style.Colors);

        ImFontPtr Letters(string file, float size)
        {
            var fonts = ImGui.GetIO().Fonts;
            var path = Path.Combine(fontFolder, file);
            // These fonts have letters of their own where the pictures are.
            var own = ImGui.ImFontConfig();
            own.GlyphExcludeRanges = PrivateLetters;
            var font = File.Exists(path) ? fonts.AddFontFromFileTTF(path, size, own) : fonts.AddFontDefault();
            own.Destroy();
            var icons = Path.Combine(fontFolder, "lucide.ttf");
            if (!File.Exists(icons)) return font;
            // Lucide stands higher on the line than letters do.
            var merge = ImGui.ImFontConfig();
            merge.MergeMode = true;
            merge.GlyphOffset = new Vector2(0, 3);
            merge.GlyphMinAdvanceX = size;
            fonts.AddFontFromFileTTF(icons, size, merge);
            merge.Destroy();
            return font;
        }
    }

    private static void Distances(ImGuiStylePtr style)
    {
        style.WindowMenuButtonPosition = ImGuiDir.None;
        style.WindowPadding = new(12, 12);
        style.FramePadding = new(10, 5);
        style.ItemSpacing = new(8, 6);
        style.ItemInnerSpacing = new(8, 4);
        style.CellPadding = new(8, 4);
        style.IndentSpacing = 16;
        style.ScrollbarSize = 12;
        style.GrabMinSize = 12;
        style.WindowRounding = style.PopupRounding = style.ChildRounding = 8;
        style.FrameRounding = style.TabRounding = style.GrabRounding = 6;
        style.ScrollbarRounding = 6;
        style.WindowBorderSize = style.PopupBorderSize = 1;
        style.ChildBorderSize = style.FrameBorderSize = 0;
        style.TabBarBorderSize = 1;
        style.TabBarOverlineSize = 2;
        style.DockingSeparatorSize = 2;
        style.WindowTitleAlign = new(0, 0.5f);
        style.SeparatorTextBorderSize = 1;
        style.SeparatorTextPadding = new(0, 8);
        style.DisabledAlpha = 0.45f;
        style.HoverDelayShort = 0.35f;
    }

    private static void Colors(Span<Vector4> c)
    {
        var clear = Vector4.Zero;
        void Set(Span<Vector4> all, Vector4 color, params ReadOnlySpan<ImGuiCol> which) { foreach (var w in which) all[(int)w] = color; }
        Set(c, Text, ImGuiCol.Text, ImGuiCol.InputTextCursor);
        Set(c, Faint, ImGuiCol.TextDisabled);
        Set(c, Panel, ImGuiCol.WindowBg);
        Set(c, clear, ImGuiCol.ChildBg, ImGuiCol.BorderShadow, ImGuiCol.ScrollbarBg, ImGuiCol.TableRowBg);
        Set(c, Raised, ImGuiCol.PopupBg, ImGuiCol.TableHeaderBg);
        Set(c, Border, ImGuiCol.Border, ImGuiCol.Separator, ImGuiCol.TableBorderLight, ImGuiCol.TableBorderStrong);
        Set(c, Window, ImGuiCol.TitleBg, ImGuiCol.TitleBgActive, ImGuiCol.TitleBgCollapsed, ImGuiCol.MenuBarBg, ImGuiCol.DockingEmptyBg);
        Set(c, Field, ImGuiCol.FrameBg, ImGuiCol.Button);
        Set(c, FieldHovered, ImGuiCol.FrameBgHovered, ImGuiCol.ButtonHovered, ImGuiCol.ScrollbarGrab);
        Set(c, FieldActive, ImGuiCol.FrameBgActive, ImGuiCol.ButtonActive, ImGuiCol.ScrollbarGrabHovered, ImGuiCol.ScrollbarGrabActive);
        Set(c, Selected, ImGuiCol.Header);
        Set(c, SelectedHovered, ImGuiCol.HeaderActive);
        Set(c, FieldHovered, ImGuiCol.HeaderHovered);
        Set(c, Primary, ImGuiCol.CheckMark, ImGuiCol.SliderGrab, ImGuiCol.TabSelectedOverline, ImGuiCol.SeparatorActive, ImGuiCol.ResizeGripActive, ImGuiCol.DragDropTarget, ImGuiCol.PlotHistogram, ImGuiCol.NavCursor);
        Set(c, PrimaryHovered, ImGuiCol.SliderGrabActive, ImGuiCol.SeparatorHovered, ImGuiCol.ResizeGripHovered);
        Set(c, Window, ImGuiCol.Tab, ImGuiCol.TabDimmed);
        Set(c, Panel, ImGuiCol.TabSelected, ImGuiCol.TabDimmedSelected);
        Set(c, Border, ImGuiCol.ResizeGrip, ImGuiCol.TabDimmedSelectedOverline);
        Set(c, FieldHovered, ImGuiCol.TabHovered);
        Set(c, Primary with { W = 0.4f }, ImGuiCol.TextSelectedBg, ImGuiCol.DockingPreview);
        Set(c, new(1, 1, 1, 0.025f), ImGuiCol.TableRowBgAlt);
        Set(c, new(0.03f, 0.02f, 0.05f, 0.6f), ImGuiCol.ModalWindowDimBg);
        Set(c, Link, ImGuiCol.TextLink);
    }

    private static Vector4 Rgb(uint c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, 1);
}
