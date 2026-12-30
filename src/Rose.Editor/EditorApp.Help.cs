using System.Numerics;
using Hexa.NET.ImGui;
using SDL3;

namespace Rose.Editor;

/// <summary>The help window: the pages of the docs folder, to read beside the work.</summary>
internal sealed partial class EditorApp
{
    private const string HelpWindow = "Help";
    private IReadOnlyList<HelpPage>? _helpPages;
    private readonly Stack<string> _helpBefore = new();
    private string _helpPage = "index", _helpSearch = "";
    private bool _showHelp;
    private bool? _helpInProject;
    private int _helpMoves;
    /// <summary>The block to scroll to, and for how many frames: the first has yet to find out how high everything is.</summary>
    private int _helpScroll = -1, _helpScrollFrames;

    /// <summary>Open the help, at a heading of a page if there is one to go to.</summary>
    private void ShowHelp(string page = "index", string? heading = null)
    {
        _helpPages ??= HelpPage.ReadAll(Path.Combine(AppFolder, "Help"));
        if (_showHelp && page != _helpPage) _helpBefore.Push(_helpPage);
        (_showHelp, _helpPage, _helpSearch) = (true, page, "");
        var at = -1;
        if (heading is not null && _helpPages.FirstOrDefault(p => p.Name == page) is { } there)
            for (var i = 0; i < there.Blocks.Count && at < 0; i++)
                if (there.Blocks[i].Kind == HelpPage.Kind.Heading && there.Blocks[i].Text == heading) at = i;
        (_helpScroll, _helpScrollFrames) = (Math.Max(0, at), 2);
        ImGui.SetWindowFocus(HelpWindow);
    }

    private void DrawHelp()
    {
        if (!_showHelp || _helpPages is null) return;
        var k = ImGui.GetStyle().FontScaleDpi;
        var screen = ImGui.GetMainViewport();
        var size = Vector2.Min(new Vector2(480, 600) * k, screen.WorkSize * 0.9f);
        ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
        // Beside the Inspector, which a tutorial speaks of all the time.
        var right = _scene is null ? screen.WorkPos.X + screen.WorkSize.X : _viewMin.X + _viewSize.X;
        // Opened from the first page it would lie over the Inspector, so it moves when a project opens.
        // It takes the panels some frames to find their places.
        if (_helpInProject is { } was && was != _scene is not null) _helpMoves = 4;
        _helpInProject = _scene is not null;
        var moves = _helpMoves > 0 && --_helpMoves == 0;
        ImGui.SetNextWindowPos(new Vector2(right - size.X - 12 * k, screen.WorkPos.Y + 40 * k), moves ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        if (ImGui.Begin(HelpWindow, ref _showHelp, ImGuiWindowFlags.NoCollapse))
        {
            ImGui.BeginDisabled(_helpBefore.Count == 0);
            if (ImGui.Button("Back")) { (_helpPage, _helpSearch) = (_helpBefore.Pop(), ""); (_helpScroll, _helpScrollFrames) = (0, 2); }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Contents")) ShowHelp();
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search", "search", ref _helpSearch, 100);
            ImGui.Separator();
            // A page of its own, so each is where it was left only until another is shown.
            if (ImGui.BeginChild("page"))
            {
                if (_helpSearch.Trim().Length > 0) DrawHelpFound();
                else if (_helpPages.FirstOrDefault(p => p.Name == _helpPage) is { } page) DrawHelpPage(page);
                else ImGui.TextWrapped("The help is missing from this copy of the editor.");
            }
            ImGui.EndChild();
        }
        ImGui.End();
    }

    private void DrawHelpFound()
    {
        var found = HelpPage.Find(_helpPages!, _helpSearch);
        if (found.Count == 0) ImGui.TextDisabled("Nothing has all these words.");
        foreach (var (page, at) in found.Take(50))
        {
            var heading = page.Blocks[at].Text;
            if (ImGui.Selectable($"{heading}##{page.Name}{at}")) { ShowHelp(page.Name, heading); return; }
            if (heading == page.Title) continue;
            ImGui.SameLine();
            ImGui.TextDisabled(page.Title);
        }
    }

    private void DrawHelpPage(HelpPage page)
    {
        var k = ImGui.GetStyle().FontScaleDpi;
        for (var i = 0; i < page.Blocks.Count; i++)
        {
            var block = page.Blocks[i];
            if (i == _helpScroll && _helpScrollFrames > 0 && --_helpScrollFrames >= 0) ImGui.SetScrollHereY(0);
            switch (block.Kind)
            {
                case HelpPage.Kind.Heading:
                    if (i > 0) ImGui.Dummy(new Vector2(1, 6 * k));
                    ImGui.PushFont(null, block.Level switch { 1 => 26, 2 => 20, _ => 17 });
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, 0.72f, 0.78f, 1));
                    ImGui.TextWrapped(block.Text);
                    ImGui.PopStyleColor();
                    ImGui.PopFont();
                    break;
                case HelpPage.Kind.Code:
                    DrawHelpCode(i, block.Text);
                    break;
                case HelpPage.Kind.Bullet or HelpPage.Kind.Step:
                    if (block.Kind == HelpPage.Kind.Bullet) ImGui.Bullet();
                    else ImGui.TextUnformatted($"{block.Level}.");
                    ImGui.SameLine(26 * k);
                    DrawHelpWords(block.Words);
                    break;
                default:
                    DrawHelpWords(block.Words);
                    break;
            }
            ImGui.Spacing();
        }
    }

    private void DrawHelpCode(int id, string code)
    {
        ImGui.PushID(id);
        if (!_codeFont.IsNull) ImGui.PushFont(_codeFont, 0);
        var lines = code.AsSpan().Count('\n') + 1;
        var style = ImGui.GetStyle();
        ImGui.PushStyleColor(ImGuiCol.ChildBg, style.Colors[(int)ImGuiCol.FrameBg]);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, style.FramePadding);
        var high = lines * ImGui.GetTextLineHeight() + style.FramePadding.Y * 2 + style.ScrollbarSize;
        var start = ImGui.GetCursorScreenPos();
        var wide = ImGui.GetContentRegionAvail().X;
        // The wheel is for the page, not for the piece of code that happens to be under the pointer.
        if (ImGui.BeginChild("code", new Vector2(0, high), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            ImGui.TextUnformatted(code);
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if (!_codeFont.IsNull) ImGui.PopFont();
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(start + new Vector2(wide - ImGui.CalcTextSize("Copy").X - style.FramePadding.X * 2 - 4, 4));
        // A window of its own: the code is one too, and would lie over a plain button.
        if (ImGui.BeginChild("copy", new Vector2(0, ImGui.GetFrameHeight()))) if (ImGui.Button("Copy")) ImGui.SetClipboardText(code);
        ImGui.EndChild();
        ImGui.SetCursorPos(after);
        ImGui.Dummy(default);
        ImGui.PopID();
    }

    /// <summary>Words of different looks, going on in the next line where the window ends.</summary>
    private void DrawHelpWords(IReadOnlyList<HelpPage.Words> all)
    {
        var left = ImGui.GetCursorPosX();
        var right = left + ImGui.GetContentRegionAvail().X;
        var x = left;
        var first = true;
        string? go = null;
        for (var n = 0; n < all.Count; n++)
        {
            var words = all[n];
            var code = words.Look == HelpPage.Look.Code && !_codeFont.IsNull;
            if (code) ImGui.PushFont(_codeFont, 0);
            ImGui.PushStyleColor(ImGuiCol.Text, words.Look switch
            {
                HelpPage.Look.Bold => new Vector4(1, 1, 1, 1),
                HelpPage.Look.Code => new Vector4(1, 0.82f, 0.55f, 1),
                HelpPage.Look.Link => new Vector4(0.55f, 0.75f, 1, 1),
                _ => new Vector4(0.80f, 0.79f, 0.83f, 1),
            });
            foreach (var word in Pieces(words.Text))
            {
                // What follows without a space, like a full stop after a name, stays with it: a line never begins with one.
                var wide = ImGui.CalcTextSize(word.TrimEnd()).X;
                if (!first && x + wide > right && !".,:;)".Contains(word[0])) x = left;
                else if (!first) ImGui.SameLine(x, 0);
                first = false;
                if (x == left) ImGui.SetCursorPosX(left);
                ImGui.TextUnformatted(word);
                if (words.Look == HelpPage.Look.Link)
                {
                    var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                    ImGui.GetWindowDrawList().AddLine(new(min.X, max.Y), max, ImGui.GetColorU32(ImGuiCol.Text));
                    if (ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    if (ImGui.IsItemClicked()) go = words.To;
                }
                x += ImGui.CalcTextSize(word).X;
            }
            ImGui.PopStyleColor();
            if (code) ImGui.PopFont();
        }
        if (go is null) return;
        if (go.EndsWith(".md", StringComparison.Ordinal)) ShowHelp(go[..^3]);
        else if (go.StartsWith("https://", StringComparison.Ordinal)) SDL.OpenURL(go);
    }

    /// <summary>Each word with the spaces after it.</summary>
    private static IEnumerable<string> Pieces(string text)
    {
        for (var at = 0; at < text.Length;)
        {
            var end = at;
            while (end < text.Length && text[end] != ' ') end++;
            while (end < text.Length && text[end] == ' ') end++;
            yield return text[at..end];
            at = end;
        }
    }
}
