using System.Numerics;
using Hexa.NET.ImGui;
using SDL3;

namespace Rose.Editor;

/// <summary>The help window: the pages of the docs folder, to read beside the work.</summary>
/// <param name="folder">Where the pages are.</param>
internal sealed class HelpWindow(string folder, Toasts toasts)
{
    private const string Title = "Help";
    private IReadOnlyList<HelpPage>? _pages;
    private readonly Stack<string> _before = new();
    private string _page = "index", _search = "";
    private bool _shown;
    private bool? _inProject;
    private int _moves;
    /// <summary>The block to scroll to, and for how many frames: the first has yet to find out how high everything is.</summary>
    private int _scroll = -1, _scrollFrames;

    /// <summary>Open the help, at a heading of a page if there is one to go to.</summary>
    public void Show(string page = "index", string? heading = null)
    {
        _pages ??= HelpPage.ReadAll(folder);
        if (_shown && page != _page) _before.Push(_page);
        (_shown, _page, _search) = (true, page, "");
        var at = -1;
        if (heading is not null && _pages.FirstOrDefault(p => p.Name == page) is { } there)
            for (var i = 0; i < there.Blocks.Count && at < 0; i++)
                if (there.Blocks[i].Kind == HelpPage.Kind.Heading && there.Blocks[i].Text == heading) at = i;
        (_scroll, _scrollFrames) = (Math.Max(0, at), 2);
        ImGui.SetWindowFocus(Title);
    }

    /// <summary>F1 opens it where it was, and closes it.</summary>
    public void Toggle()
    {
        if (_shown) _shown = false;
        else Show(_page);
    }

    /// <param name="projectRight">Where the scene ends on the right, if a project is open.</param>
    public void Draw(float? projectRight)
    {
        if (!_shown || _pages is null) return;
        var k = ImGui.GetStyle().FontScaleDpi;
        var screen = ImGui.GetMainViewport();
        var size = Vector2.Min(new Vector2(520, 640) * k, screen.WorkSize * 0.9f);
        ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
        // Beside the Inspector, which a tutorial speaks of all the time.
        var right = projectRight ?? screen.WorkPos.X + screen.WorkSize.X;
        // Opened from the first page it would lie over the Inspector, so it moves when a project opens.
        // It takes the panels some frames to find their places.
        if (_inProject is { } was && was != projectRight is not null) _moves = 4;
        _inProject = projectRight is not null;
        var moves = _moves > 0 && --_moves == 0;
        ImGui.SetNextWindowPos(new Vector2(right - size.X - 12 * k, screen.WorkPos.Y + 40 * k), moves ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        if (ImGui.Begin(Title, ref _shown, ImGuiWindowFlags.NoCollapse))
        {
            ImGui.BeginDisabled(_before.Count == 0);
            if (Ui.Ghost($"{Icon.Back}  Back")) { (_page, _search) = (_before.Pop(), ""); (_scroll, _scrollFrames) = (0, 2); }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (Ui.Ghost($"{Icon.List}  Contents")) Show();
            ImGui.SameLine();
            Ui.Search("##search", ref _search);
            ImGui.Separator();
            // A page of its own, so each is where it was left only until another is shown.
            if (ImGui.BeginChild("page"))
            {
                if (_search.Trim().Length > 0) DrawFound();
                else if (_pages.FirstOrDefault(p => p.Name == _page) is { } page) DrawPage(page);
                else Ui.Wrapped("The help is missing from this copy of the editor.");
            }
            ImGui.EndChild();
        }
        ImGui.End();
    }

    private void DrawFound()
    {
        var found = HelpPage.Find(_pages!, _search);
        if (found.Count == 0) Ui.Faint("Nothing has all these words.");
        foreach (var (page, at) in found.Take(50))
        {
            var heading = page.Blocks[at].Text;
            if (ImGui.Selectable($"{heading}##{page.Name}{at}")) { Show(page.Name, heading); return; }
            if (heading == page.Title) continue;
            ImGui.SameLine();
            Ui.Faint(page.Title);
        }
    }

    private void DrawPage(HelpPage page)
    {
        var k = ImGui.GetStyle().FontScaleDpi;
        for (var i = 0; i < page.Blocks.Count; i++)
        {
            var block = page.Blocks[i];
            if (i == _scroll && _scrollFrames > 0 && --_scrollFrames >= 0) ImGui.SetScrollHereY(0);
            switch (block.Kind)
            {
                case HelpPage.Kind.Heading:
                    if (i > 0) ImGui.Dummy(new Vector2(1, 6 * k));
                    ImGui.PushFont(Theme.Bold, block.Level switch { 1 => Theme.Title, 2 => Theme.Heading, _ => Theme.Body });
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
                    Ui.Wrapped(block.Text);
                    ImGui.PopStyleColor();
                    ImGui.PopFont();
                    break;
                case HelpPage.Kind.Code:
                    DrawCode(i, block.Text);
                    break;
                case HelpPage.Kind.Bullet or HelpPage.Kind.Step:
                    if (block.Kind == HelpPage.Kind.Bullet) ImGui.Bullet();
                    else ImGui.TextUnformatted($"{block.Level}.");
                    ImGui.SameLine(26 * k);
                    DrawWords(block.Words);
                    break;
                default:
                    DrawWords(block.Words);
                    break;
            }
            ImGui.Spacing();
        }
    }

    private void DrawCode(int id, string code)
    {
        ImGui.PushID(id);
        ImGui.PushFont(Theme.Code, 0);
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
        ImGui.PopFont();
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(start + new Vector2(wide - ImGui.CalcTextSize("Copy").X - style.FramePadding.X * 2 - 4, 4));
        // A window of its own: the code is one too, and would lie over a plain button.
        if (ImGui.BeginChild("copy", new Vector2(0, ImGui.GetFrameHeight()))) if (ImGui.Button("Copy")) { ImGui.SetClipboardText(code); toasts.Done("Copied"); }
        ImGui.EndChild();
        ImGui.SetCursorPos(after);
        ImGui.Dummy(default);
        ImGui.PopID();
    }

    /// <summary>Words of different looks, going on in the next line where the window ends.</summary>
    private void DrawWords(IReadOnlyList<HelpPage.Words> all)
    {
        var left = ImGui.GetCursorPosX();
        var right = left + ImGui.GetContentRegionAvail().X;
        var x = left;
        var first = true;
        string? go = null;
        for (var n = 0; n < all.Count; n++)
        {
            var words = all[n];
            var code = words.Look == HelpPage.Look.Code;
            if (code) ImGui.PushFont(Theme.Code, 0);
            ImGui.PushStyleColor(ImGuiCol.Text, words.Look switch
            {
                HelpPage.Look.Bold => Theme.Text,
                HelpPage.Look.Code => Theme.Warning,
                HelpPage.Look.Link => Theme.Link,
                _ => Theme.Text with { W = 0.86f },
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
        if (go.EndsWith(".md", StringComparison.Ordinal)) Show(go[..^3]);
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
