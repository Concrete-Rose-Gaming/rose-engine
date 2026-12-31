using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The Objects panel: what is in the scene, and what hangs on what.</summary>
internal sealed unsafe partial class EditorApp
{
    private unsafe void DrawObjects()
    {
        var scene = _playing?.Scene ?? _scene!;
        var add = $"{Icon.Plus}  Add";
        Ui.Search("##filter", ref _filter, _playing is null ? -Ui.WidthOf(add) - ImGui.GetStyle().ItemSpacing.X : -1);
        if (_playing is null)
        {
            ImGui.SameLine();
            if (ImGui.Button(add)) ImGui.OpenPopup("add");
            Ui.Tip("Put something new into the scene");
            if (ImGui.BeginPopup("add")) { AddMenu(); ImGui.EndPopup(); }
        }
        var (hung, hangOn) = (false, (SceneObject?)null);
        if (ImGui.BeginChild("list"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 2 * Theme.K));
            var shown = 0;
            var tree = scene.Tree;
            var hidden = int.MaxValue; // what is deeper than this is folded away
            for (var i = 0; i < tree.Length; i++)
            {
                var (o, depth) = tree[i];
                var searching = _filter.Length > 0;
                if (o.IsPart && _playing is null) continue; // the prefab's own business
                if (searching ? !o.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase) : depth > hidden) continue;
                hidden = int.MaxValue;
                ImGui.PushID(o.Id);
                shown++;
                var row = ImGui.GetFrameHeight() * 0.72f;
                var high = ImGui.GetFrameHeight() * 0.9f;
                if (!searching)
                {
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + depth * row);
                    if (HasRowsUnder(i))
                    {
                        var folded = _folded.Contains(o.Id);
                        if (Fold(folded, new Vector2(row, high)) && !_folded.Remove(o.Id)) _folded.Add(o.Id);
                        if (folded) hidden = depth;
                    }
                    else ImGui.Dummy(new Vector2(row, 1));
                    ImGui.SameLine(0, 0);
                }
                var place = ImGui.GetCursorScreenPos();
                var chosen = _selected.Contains(o.Id);
                var pressed = ImGui.Selectable("##row", chosen, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(0, high));
                if (o.Prefab is { } from) ImGui.SetItemTooltip($"From the prefab {from}");
                DrawObjectRow(o, place, high, chosen);
                if (pressed)
                {
                    if (ImGui.GetIO().KeyCtrl) { CommitInspector(); if (!_selected.Remove(o.Id)) _selected.Add(o.Id); }
                    else Select(o);
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null) FocusSelection();
                }
                if (_playing is null && ImGui.BeginDragDropSource())
                {
                    byte any = 0;
                    ImGui.SetDragDropPayload("object", &any, 1);
                    if (!_selected.Contains(o.Id)) Select(o);
                    ImGui.TextUnformatted(_selected.Count > 1 ? $"{_selected.Count} objects" : o.Name);
                    ImGui.EndDragDropSource();
                }
                if (_playing is null && ImGui.BeginDragDropTarget())
                {
                    if (!ImGui.AcceptDragDropPayload("object").IsNull) (hung, hangOn) = (true, o);
                    ImGui.EndDragDropTarget();
                }
                if (_playing is null && ImGui.BeginPopupContextItem("object"))
                {
                    if (!_selected.Contains(o.Id)) Select(o);
                    if (ImGui.MenuItem("Duplicate")) Duplicate();
                    if (ImGui.MenuItem("Delete")) Delete();
                    if (o.Prefab is null)
                    {
                        if (ImGui.MenuItem("Make a prefab")) MakePrefab(o);
                        ImGui.SetItemTooltip("Keep it in Content, to use many times and change in one place");
                    }
                    else if (ImGui.MenuItem("Unlink from prefab")) Unlink(o);
                    if (o.Parent is { } parent && ImGui.MenuItem($"Take off {parent.Name}")) (hung, hangOn) = (true, null);
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
            ImGui.PopStyleVar();
            if (shown == 0)
            {
                if (_filter.Length > 0) Ui.Nothing(Icon.Search, "Nothing found", $"No object is called {_filter}.");
                else Ui.Nothing(Icon.Scene, "An empty scene", "Add something with the button above.");
            }
            if (_playing is null && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) Select(null);
            // Letting go under the list hangs them on nothing.
            var left = ImGui.GetContentRegionAvail();
            if (_playing is null && left.Y > 4)
            {
                ImGui.Dummy(new Vector2(MathF.Max(1, left.X), left.Y));
                if (ImGui.BeginDragDropTarget())
                {
                    if (!ImGui.AcceptDragDropPayload("object").IsNull) (hung, hangOn) = (true, null);
                    ImGui.EndDragDropTarget();
                }
            }
        }
        ImGui.EndChild();
        if (hung) Hang(Selection.ToList(), hangOn);

        bool HasRowsUnder(int row)
        {
            var tree = scene.Tree;
            for (var i = row + 1; i < tree.Length && tree[i].Depth > tree[row].Depth; i++)
                if (_playing is not null || !tree[i].Object.IsPart) return true;
            return false;
        }
    }

    private static void DrawObjectRow(SceneObject o, Vector2 at, float high, bool chosen)
    {
        var (icon, color) = ObjectIcon.Of(o);
        var text = chosen ? Theme.PrimaryText : o.Prefab is not null ? Theme.Link : Theme.Text;
        if (!o.ActiveInScene) (color, text) = (color with { W = 0.45f }, text with { W = 0.45f });
        var draw = ImGui.GetWindowDrawList();
        var y = at.Y + (high - ImGui.GetTextLineHeight()) * 0.5f;
        draw.AddText(new(at.X + Theme.Grid(1), y), Theme.Color(color), icon);
        var from = at.X + Theme.Grid(7);
        Ui.Clipped(draw, new(from, y), ImGui.GetItemRectMax().X - from - Theme.Grid(1), o.Name.Length == 0 ? "(no name)" : o.Name, text);
    }

    private readonly HashSet<int> _folded = new();

    /// <summary>The little triangle before an object that others hang on.</summary>
    private static bool Fold(bool folded, Vector2 size)
    {
        var at = ImGui.GetCursorScreenPos() + size * 0.5f;
        var pressed = Ui.Area("fold", size);
        var r = size.Y * 0.22f;
        var color = ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGuiCol.Text : ImGuiCol.TextDisabled);
        if (folded) ImGui.GetWindowDrawList().AddTriangleFilled(at + new Vector2(-r, -r), at + new Vector2(r, 0), at + new Vector2(-r, r), color);
        else ImGui.GetWindowDrawList().AddTriangleFilled(at + new Vector2(-r, -r), at + new Vector2(r, -r), at + new Vector2(0, r), color);
        return pressed;
    }
}
