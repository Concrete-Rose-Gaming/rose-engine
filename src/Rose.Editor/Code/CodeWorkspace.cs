using System.Numerics;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>Files of code of one kind, such as all scripts.</summary>
/// <param name="New">The dialog that makes another one.</param>
internal sealed record CodeGroup(string Title, string Icon, string New, IReadOnlyList<string> Files);

/// <summary>What the code editor has to know of the project, and can ask of the editor around it.</summary>
internal interface ICodeProject
{
    IReadOnlyList<CodeGroup> Groups { get; }
    IEnumerable<ScriptProblem> Problems { get; }
    /// <summary>Do something with files. What goes wrong is said to the user, and false returned.</summary>
    bool Attempt(Action action);
    void New(string dialog);
    void OpenOutside(string path);
}

/// <summary>Everything for writing code, in the whole window: the project's files, those that are open, and what went wrong.</summary>
internal sealed class CodeWorkspace(ICodeProject project, Action drawConsole)
{
    private sealed class Tab(CodeDocument document)
    {
        public readonly CodeDocument Document = document;
        public readonly CodeView View = new(document);
        public bool Open = true;
    }

    private readonly List<Tab> _tabs = new();
    private readonly CodeSearch _search = new();
    private Tab? _shown;
    private string? _front;
    private bool _searching, _focusSearch, _showConsole;
    private string _filter = "";
    private float _filesWide, _consoleHigh;

    public IEnumerable<CodeDocument> Documents => _tabs.Select(t => t.Document);
    public bool Unsaved => _tabs.Any(t => t.Document.Unsaved);
    /// <summary>Only the code, without the lists around it.</summary>
    public bool Whole { get; set; }

    public void Open(string path, int line = 0) => project.Attempt(() =>
    {
        var tab = _tabs.FirstOrDefault(t => t.Document.Path == path);
        if (tab is null) _tabs.Add(tab = new Tab(new CodeDocument(path)));
        _front = path;
        if (line > 0) tab.View.GoToLine(line);
    });

    /// <summary>Changes that were lost otherwise, in a file that may be gone by now.</summary>
    public void BringBack(string path, string text)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, text);
        }
        var tab = _tabs.FirstOrDefault(t => t.Document.Path == path);
        if (tab is null) _tabs.Add(tab = new Tab(new CodeDocument(path)));
        tab.Document.BringBack(text);
    }

    public void CloseAll()
    {
        _tabs.Clear();
        (_shown, _front, _searching) = (null, null, false);
    }

    public void ShowConsole() => _showConsole = true;

    /// <summary>The keys that are for the code and not for the scene.</summary>
    public void Keys()
    {
        var io = ImGui.GetIO();
        if (ImGui.IsKeyPressed(ImGuiKey.F11, false)) Whole = !Whole;
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.F, false) && _shown is not null) (_searching, _focusSearch) = (true, true);
        if (_searching && ImGui.IsKeyPressed(ImGuiKey.Escape, false)) EndSearch();
    }

    public void Draw(Vector2 at, Vector2 size)
    {
        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Window);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoScrollWithMouse;
        var visible = ImGui.Begin("Code", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if (visible)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            if (!Whole)
            {
                if (_filesWide == 0) _filesWide = Theme.Grid(60);
                // A small window makes it narrower only for as long as the window is small.
                var wide = Math.Clamp(_filesWide, Theme.Grid(36), Math.Max(Theme.Grid(36), size.X * 0.4f));
                if (Side("files", new Vector2(wide, 0))) DrawFiles();
                ImGui.EndChild();
                ImGui.SameLine();
                if (Divider("files edge", upright: true, size.Y) is var moved and not 0) _filesWide = wide + moved;
                ImGui.SameLine();
            }
            ImGui.BeginGroup();
            DrawOpen();
            ImGui.EndGroup();
            ImGui.PopStyleVar();
        }
        ImGui.End();
    }

    /// <summary>Begin a part of the window that has the distances of a panel again.</summary>
    private static bool Side(string id, Vector2 size)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Panel);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * Theme.K);
        var visible = ImGui.BeginChild(id, size, ImGuiChildFlags.AlwaysUseWindowPadding);
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
        return visible;
    }

    /// <summary>An edge between two parts, to drag. Returns how far it was moved in this frame.</summary>
    private static float Divider(string id, bool upright, float length)
    {
        var thick = Theme.Grid(1);
        Ui.Area(id, upright ? new Vector2(thick, length) : new Vector2(length, thick));
        var (hovered, active) = (ImGui.IsItemHovered(), ImGui.IsItemActive());
        if (hovered || active) ImGui.SetMouseCursor(upright ? ImGuiMouseCursor.ResizeEw : ImGuiMouseCursor.ResizeNs);
        if (hovered || active) ImGui.GetWindowDrawList().AddRectFilled(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), Theme.Color(active ? Theme.Primary : Theme.FieldActive));
        return active ? upright ? ImGui.GetIO().MouseDelta.X : ImGui.GetIO().MouseDelta.Y : 0;
    }

    // ---- the files of the project ----

    private void DrawFiles()
    {
        // The parts are made without distances between them; what is in them has the usual ones.
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * Theme.K);
        Ui.Search("##filter", ref _filter);
        var problems = project.Problems.Select(p => p.File).ToHashSet();
        foreach (var group in project.Groups)
        {
            ImGui.PushID(group.Title);
            ImGui.Dummy(new Vector2(1, Theme.Grid(1)));
            ImGui.AlignTextToFramePadding();
            Ui.Text(group.Title, Theme.Muted);
            Ui.AtRight(ImGui.GetFrameHeight());
            if (Ui.Square(Icon.Plus, group.New + "...")) project.New(group.New);
            if (group.Files.Count == 0) Ui.Small("None yet", Theme.Faint);
            foreach (var file in group.Files)
            {
                var name = Path.GetFileName(file);
                if (_filter.Length > 0 && !name.Contains(_filter, StringComparison.OrdinalIgnoreCase)) continue;
                var tab = _tabs.FirstOrDefault(t => t.Document.Path == file);
                var wrong = problems.Contains(file);
                if (Row(file, group.Icon, name, tab is not null && tab == _shown, wrong ? Theme.Danger : tab is null ? Theme.Muted : Theme.Text, wrong ? Icon.Error : tab?.Document.Unsaved == true ? "*" : "")) Open(file);
            }
            ImGui.PopID();
        }
        ImGui.PopStyleVar();
    }

    private static bool Row(string id, string icon, string name, bool on, Vector4 color, string mark)
    {
        ImGui.PushID(id);
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight());
        var clicked = ImGui.Selectable("##row", on, ImGuiSelectableFlags.None, size);
        var draw = ImGui.GetWindowDrawList();
        var y = at.Y + ImGui.GetStyle().FramePadding.Y;
        draw.AddText(new(at.X + Theme.Grid(1), y), Theme.Color(on ? Theme.PrimaryText : color), icon);
        Ui.Clipped(draw, new(at.X + Theme.Grid(7), y), size.X - Theme.Grid(13), name, on ? Theme.PrimaryText : color);
        if (mark.Length > 0) draw.AddText(new(at.X + size.X - Theme.Grid(5), y), Theme.Color(color), mark);
        ImGui.PopID();
        return clicked;
    }

    // ---- those that are open ----

    private void DrawOpen()
    {
        var room = ImGui.GetContentRegionAvail();
        DrawTabs();
        if (_shown is null)
        {
            if (Side("empty", Vector2.Zero)) Ui.Nothing(Icon.Code, "No file is open", "Choose one on the left, or make a new one with +.");
            ImGui.EndChild();
            return;
        }
        if (_searching) DrawSearch();
        var status = ImGui.GetFrameHeight();
        var console = 0f;
        if (_showConsole && !Whole)
        {
            if (_consoleHigh == 0) _consoleHigh = room.Y * 0.25f;
            console = Math.Clamp(_consoleHigh, Theme.Grid(24), Math.Max(Theme.Grid(24), room.Y * 0.6f));
        }
        var (tab, document) = (_shown, _shown.Document);
        ImGui.PushID(document.Path);
        tab.View.Draw(new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetContentRegionAvail().Y - status - (console == 0 ? 0 : console + Theme.Grid(1))), project.Problems.Where(p => p.File == document.Path).ToList(), _searching ? _search : null);
        ImGui.PopID();
        DrawStatus(tab);
        if (console == 0) return;
        if (Divider("console edge", upright: false, room.X) is var moved and not 0) _consoleHigh = console - moved;
        if (Side("console", new Vector2(0, console)))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * Theme.K);
            drawConsole();
            ImGui.PopStyleVar();
        }
        ImGui.EndChild();
    }

    private void DrawTabs()
    {
        var buttons = ImGui.GetFrameHeight() * 4 + Theme.Grid(4);
        var from = ImGui.GetCursorPos();
        var room = ImGui.GetContentRegionAvail().X;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12, 8) * Theme.K);
        var high = ImGui.GetFrameHeight();
        var before = _shown;
        if (ImGui.BeginChild("tabs", new Vector2(room - buttons, high), ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) && _tabs.Count > 0 && ImGui.BeginTabBar("open", ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.FittingPolicyScroll))
        {
            foreach (var tab in _tabs.ToList())
            {
                var document = tab.Document;
                project.Attempt(document.Refresh);
                var flags = (document.Unsaved ? ImGuiTabItemFlags.UnsavedDocument : 0) | (_front == document.Path ? ImGuiTabItemFlags.SetSelected : 0);
                if (ImGui.BeginTabItem($"{Path.GetFileName(document.Path)}###{document.Path}", ref tab.Open, flags))
                {
                    _shown = tab;
                    ImGui.EndTabItem();
                }
                if (tab.Open) continue;
                // Closing a tab keeps the work: an unsaved script is saved.
                if (!document.Unsaved || project.Attempt(document.Save)) _tabs.Remove(tab);
                else tab.Open = true;
            }
            ImGui.EndTabBar();
            _front = null;
        }
        ImGui.EndChild();
        if (_shown is not null && !_tabs.Contains(_shown)) _shown = null;
        if (_shown != before && _searching) EndSearch(select: false);
        ImGui.PopStyleVar();
        ImGui.SetCursorPos(from + new Vector2(room - buttons, (high - ImGui.GetFrameHeight()) * 0.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Theme.Grid(1), 0));
        ImGui.BeginDisabled(_shown is null);
        if (Ui.Square(Icon.Search, "Find in this file (Ctrl+F)", _searching)) { if (_searching) EndSearch(); else (_searching, _focusSearch) = (true, true); }
        ImGui.SameLine();
        if (Ui.Square(Icon.Outside, "Open in another program. Scripts open with the whole project, so that Visual Studio Code or Visual Studio knows the engine.")) project.OpenOutside(_shown!.Document.Path);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (Ui.Square(Icon.Console, "Console", _showConsole && !Whole)) (_showConsole, Whole) = (!_showConsole || Whole, false);
        ImGui.SameLine();
        if (Ui.Square(Whole ? Icon.Minimize : Icon.Maximize, Whole ? "Show the lists again (F11)" : "Only the code (F11)", Whole)) Whole = !Whole;
        ImGui.PopStyleVar();
        ImGui.SetCursorPos(from + new Vector2(0, high));
        ImGui.Dummy(Vector2.Zero);
    }

    private void DrawStatus(Tab tab)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(16, 0) * Theme.K);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Theme.Grid(3));
        ImGui.AlignTextToFramePadding();
        var document = tab.Document;
        var problems = project.Problems.Count(p => p.File == document.Path);
        if (problems > 0) Ui.Text($"{Icon.Error}  {(problems == 1 ? "1 error" : $"{problems} errors")}", Theme.Danger);
        else if (document.Unsaved) Ui.Text($"{Icon.Info}  Not saved. Ctrl+S saves and compiles it.", Theme.Warning);
        else Ui.Text($"{Icon.Done}  Saved", Theme.Success);
        var place = $"Line {tab.View.Cursor.Line}, column {tab.View.Cursor.Column}     {document.Language.Name}";
        Ui.AtRight(ImGui.CalcTextSize(place).X + Theme.Grid(4));
        Ui.Text(place, Theme.Muted);
        ImGui.PopStyleVar();
    }

    // ---- finding ----

    private void DrawSearch()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Theme.Grid(1), 0));
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(Theme.Grid(2), Theme.Grid(2)));
        if (_focusSearch) { ImGui.SetKeyboardFocusHere(); _focusSearch = false; }
        ImGui.SetNextItemWidth(Theme.Grid(70));
        var none = _search.Wanted.Length > 0 && _search.Places.Count == 0;
        Ui.BeginWrong(none);
        var entered = ImGui.InputTextWithHint("##find", Icon.Search + "  Find in this file", ref _search.Wanted, 200, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        Ui.EndWrong();
        var changed = _search.Look(_shown!.Document.Text);
        if (entered) { _search.Go(ImGui.GetIO().KeyShift ? -1 : 1); _focusSearch = true; }
        ImGui.SameLine();
        if (Ui.Ghost("Previous", "Shift+Enter")) { _search.Go(-1); entered = true; }
        ImGui.SameLine();
        if (Ui.Ghost("Next", "Enter")) { _search.Go(1); entered = true; }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (_search.Wanted.Length > 0) Ui.Text(none ? "  Not in this file" : $"  {_search.Current + 1} of {_search.Places.Count}", none ? Theme.Danger : Theme.Muted);
        ImGui.PopStyleVar();
        ImGui.Dummy(new Vector2(1, Theme.Grid(1)));
        if ((entered || changed) && !_shown.View.Typed && _search.At is { } at) _shown.View.Reveal(at);
    }

    private void EndSearch(bool select = true)
    {
        _searching = false;
        if (select && _shown is not null && _search.At is { } at && _search.Wanted.Length > 0) _shown.View.Select(at, at + _search.Wanted.Length);
        _search.Wanted = "";
    }
}
