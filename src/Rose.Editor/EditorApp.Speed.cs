using System.Diagnostics;
using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>The Speed panel: what each frame of the game costs, and which components cost it.</summary>
internal sealed unsafe partial class EditorApp
{
    private const string SpeedPanel = "Speed";

    private readonly record struct ComponentCost(string Name, bool Script, float Ms, int Calls, long Bytes);

    /// <summary>One frame, in milliseconds. Waiting for the screen is no work, so it is not among them.</summary>
    private sealed class FrameCost
    {
        public float Scripts, Physics, Drawing, Rendering, Editor;
        public long Bytes;
        public int DrawCalls;
        public ComponentCost[] Components = [];
        /// <summary>What the finished game would have to do too.</summary>
        public float Game => Scripts + Physics + Drawing + Rendering;
    }

    private const int FramesKept = 300;
    private readonly List<FrameCost> _frames = new();
    private FrameCost? _frame, _chosenFrame;
    private long _updating, _drawing, _panels;
    private int _measured;
    private bool _speedShown, _frameOver;

    /// <summary>Called by whatever comes first in a frame: the last one is complete now, with what showing it took.</summary>
    private void BeginFrameCost()
    {
        if (!_frameOver) return;
        _frameOver = false;
        if (_frame is { } f && _playing?.Timings is { } timings)
        {
            var (total, waiting) = _context.Renderer.TimeLastFrame;
            f.Physics = Ms(timings.Physics);
            // All of an update or a draw, so that going through the objects counts as well as what they do.
            f.Scripts = MathF.Max(0, Ms(_updating) - f.Physics);
            f.Drawing = Ms(_drawing);
            f.Rendering = (float)((total - waiting) * 1000);
            f.Editor = Ms(_panels);
            f.DrawCalls = _context.Renderer.DrawCallsLastFrame;
            f.Components = timings.Take().Select(c => new ComponentCost(Spaced(c.Component), c.Script, Ms(c.Cost.Ticks), c.Cost.Calls, c.Cost.Bytes)).OrderByDescending(c => c.Ms).ToArray();
            f.Bytes = f.Components.Sum(c => c.Bytes);
            // A game takes longer over its first frames, while everything is loaded and compiled: that says nothing about the rest.
            if (++_measured > 10) _frames.Add(f);
            if (_frames.Count > FramesKept) _frames.RemoveAt(0);
        }
        var measure = _speedShown && _playing is not null && !_paused;
        _frame = measure ? new FrameCost() : null;
        if (_playing is not null) _playing.Timings = measure ? _playing.Timings ?? new SceneTimings() : null;
        (_updating, _drawing, _panels) = (0, 0, 0);

        static float Ms(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);
    }

    /// <summary>Do something and add the time it took to <paramref name="total"/>.</summary>
    private static void Clock(ref long total, Action what)
    {
        var since = Stopwatch.GetTimestamp();
        what();
        total += Stopwatch.GetTimestamp() - since;
    }

    private static readonly (string Name, string Tip, Vector4 Color, Func<FrameCost, float> Of)[] Kinds =
    [
        ("Components", "Updates of scripts and built-in components", new(0.95f, 0.62f, 0.25f, 1), f => f.Scripts),
        ("Physics", "Moving bodies, and finding out what touches what", new(0.45f, 0.80f, 0.45f, 1), f => f.Physics),
        ("Drawing", "Components saying what they look like", new(0.45f, 0.70f, 1f, 1), f => f.Drawing),
        ("Rendering", "Handing the picture to the graphics card. How long the card itself takes is not known here.", new(0.75f, 0.55f, 0.95f, 1), f => f.Rendering),
    ];

    private void DrawSpeed()
    {
        _speedShown = true;
        if (_frames.Count == 0)
        {
            Ui.Nothing(Icon.Speed, _playing is null ? "Nothing measured yet" : "Measuring", _playing is null ? "Play the game with this panel open, and it shows what takes the time." : "It takes a few frames.");
            return;
        }
        if (_chosenFrame is not null && !_frames.Contains(_chosenFrame)) _chosenFrame = null;
        var recent = _frames.Skip(Math.Max(0, _frames.Count - 60)).ToList();
        IReadOnlyList<FrameCost> shown = _chosenFrame is { } one ? [one] : recent;
        var (average, worst) = (shown.Average(f => f.Game), _frames.Max(f => f.Game));
        const float budget = 1000f / 60;
        ImGui.TextUnformatted(_chosenFrame is null
            ? $"{average:0.0} ms of work a frame, {worst:0.0} at worst. {shown[^1].DrawCalls} draw calls, {Bytes(shown.Average(f => f.Bytes))} of new memory."
            : $"{average:0.0} ms of work in this frame. {shown[^1].DrawCalls} draw calls, {Bytes(shown.Average(f => f.Bytes))} of new memory.");
        ImGui.SetItemTooltip("60 frames a second leave 16.7 ms for each: the red line.\nThings of a kind are drawn together in one call: fewer kinds of pictures, models and materials make fewer calls.\nMemory that is thrown away has to be cleaned up now and then, which can show as a hitch.");
        if (_chosenFrame is not null)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Back to the average")) _chosenFrame = null;
        }

        // A bar for each frame, the newest on the right.
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 56 * ImGui.GetStyle().FontScaleDpi);
        Ui.Area("##frames", size);
        var wide = size.X / FramesKept;
        // One slow frame, as when a scene starts, does not flatten all the others.
        var top = MathF.Max(2, _frames.Select(f => f.Game).Order().ElementAt(_frames.Count * 98 / 100) * 1.25f);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(ImGuiCol.FrameBg));
        for (var i = 0; i < _frames.Count; i++)
        {
            var x = at.X + size.X - (_frames.Count - i) * wide;
            var y = at.Y + size.Y;
            if (_frames[i] == _chosenFrame) draw.AddRectFilled(new(x, at.Y), new(x + MathF.Max(2, wide), y), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.35f)));
            foreach (var kind in Kinds)
            {
                var high = MathF.Min(kind.Of(_frames[i]) / top * size.Y, y - at.Y);
                draw.AddRectFilled(new(x, y - high), new(x + wide, y), ImGui.GetColorU32(kind.Color));
                y -= high;
            }
        }
        if (budget < top) draw.AddLine(new(at.X, at.Y + size.Y * (1 - budget / top)), new(at.X + size.X, at.Y + size.Y * (1 - budget / top)), ImGui.GetColorU32(new Vector4(1, 0.4f, 0.4f, 1)));
        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
        {
            var i = _frames.Count - 1 - (int)((at.X + size.X - ImGui.GetIO().MousePos.X) / wide);
            if (i >= 0 && i < _frames.Count)
            {
                ImGui.SetTooltip($"{_frames[i].Game:0.0} ms. Click to see what took it.");
                if (ImGui.IsItemActive()) (_chosenFrame, _paused) = (_frames[i], true);
            }
        }

        foreach (var kind in Kinds)
        {
            var box = ImGui.GetCursorScreenPos() + new Vector2(0, 4);
            draw.AddRectFilled(box, box + new Vector2(10), ImGui.GetColorU32(kind.Color));
            ImGui.Dummy(new Vector2(12, 0));
            ImGui.SameLine(0, 4);
            ImGui.TextUnformatted($"{kind.Name} {shown.Average(kind.Of):0.00}");
            ImGui.SetItemTooltip(kind.Tip);
            ImGui.SameLine(0, 16);
        }
        ImGui.TextDisabled($"(the editor itself {shown.Average(f => f.Editor):0.0})");
        ImGui.SetItemTooltip("Not in the bars: a finished game does not have it");

        if (!ImGui.BeginTable("costs", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Component", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("ms a frame", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("calls", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("new memory", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableHeadersRow();
        var frames = (float)shown.Count;
        foreach (var c in shown.SelectMany(f => f.Components).GroupBy(c => (c.Name, c.Script)).Select(g => (g.Key.Name, g.Key.Script, Ms: g.Sum(c => c.Ms) / frames, Calls: g.Sum(c => c.Calls) / frames, Bytes: g.Sum(c => c.Bytes) / (double)frames)).OrderByDescending(c => c.Ms))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (c.Script) ImGui.TextUnformatted(c.Name);
            else ImGui.TextDisabled(c.Name);
            ImGui.SetItemTooltip(c.Script ? "A script of this project" : "Comes with the engine");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{c.Ms:0.000}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{c.Calls:0.#}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Bytes(c.Bytes));
        }
        ImGui.EndTable();

        static string Bytes(double n) => n < 1 ? "none" : n < 1024 ? $"{n:0} bytes" : n < 1024 * 1024 ? $"{n / 1024:0.0} KB" : $"{n / 1024 / 1024:0.0} MB";
    }

    // ---- over the running game ----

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
            ImGui.TextDisabled(name);
            ImGui.SameLine();
            ImGui.TextUnformatted(value);
        }
        ImGui.TreePop();
    }
}
