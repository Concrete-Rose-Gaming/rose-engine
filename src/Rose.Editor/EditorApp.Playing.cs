using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>What the editor shows of a game that is played: marks over it, and what its scripts remember.</summary>
internal sealed unsafe partial class EditorApp
{
    private bool _showColliders;

    /// <summary>What scripts show with Debug, colliders if they are asked for, and what is selected.</summary>
    private void DrawOverGame()
    {
        var scene = _playing!.Scene;
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(_viewMin, _viewMin + _viewSize);
        if (_showColliders)
            foreach (var o in scene.Objects)
                if (o.ActiveInScene && !_selected.Contains(o.Id))
                    foreach (ref readonly var v in Collisions.VolumesOf(o)) Outline(draw, v, ImGui.GetColorU32(new Vector4(0.35f, 0.95f, 0.5f, 0.6f)));
        foreach (var o in scene.Objects)
            if (_selected.Contains(o.Id)) DrawMarks(draw, o);
        foreach (var l in scene.Debug.Lines) Line3(draw, l.From, l.To, ImGui.GetColorU32(l.Color), 2);
        foreach (var t in scene.Debug.Texts)
            if (InFront(t.At)) Shaded(draw, ToScreen(t.At), t.Text, ImGui.GetColorU32(t.Color));
        if (scene.Debug.Values.Count > 0)
        {
            var line = ImGui.GetTextLineHeightWithSpacing();
            var names = scene.Debug.Values.Keys.Max(k => ImGui.CalcTextSize(k).X);
            var from = _viewMin + new Vector2(12, _viewSize.Y - 12 - line * scene.Debug.Values.Count);
            draw.AddRectFilled(from - new Vector2(6), from + new Vector2(names + 16 + scene.Debug.Values.Values.Max(v => ImGui.CalcTextSize(v).X) + 6, line * scene.Debug.Values.Count + 4), 0xA0000000, 4);
            foreach (var (name, value) in scene.Debug.Values)
            {
                draw.AddText(from, 0xFFB0B0B0, name);
                draw.AddText(from + new Vector2(names + 16, 0), 0xFFFFFFFF, value);
                from.Y += line;
            }
        }
        draw.PopClipRect();
        // The mouse is the game's while it runs, and ours while it stands still.
        var io = ImGui.GetIO();
        if (_paused && !io.WantCaptureMouse && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && io.MousePos.X >= _viewMin.X && io.MousePos.Y >= _viewMin.Y && io.MousePos.X < _viewMin.X + _viewSize.X && io.MousePos.Y < _viewMin.Y + _viewSize.Y)
            Select(Pick(io.MousePos));

        static void Shaded(ImDrawListPtr draw, Vector2 at, string text, uint color)
        {
            draw.AddText(at + Vector2.One, 0xC0000000, text);
            draw.AddText(at, color, text);
        }
    }

    // ---- what a script remembers ----

    /// <summary>The private fields of a script while it runs, to read.</summary>
    private void DrawRemembered(Behaviour b)
    {
        var list = new StateList(_playing!.Scene);
        if (b is Rose.Scripting.LuaBehaviour lua) list.Lines.AddRange(lua.Remembered);
        else b.VisitState(list);
        if (list.Lines.Count == 0 || !ImGui.TreeNodeEx("Remembers")) return;
        foreach (var (name, value) in list.Lines)
        {
            Ui.Faint(name);
            ImGui.SameLine();
            ImGui.TextUnformatted(value);
        }
        ImGui.TreePop();
    }
}
