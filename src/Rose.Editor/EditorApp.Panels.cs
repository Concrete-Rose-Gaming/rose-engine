using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The panels around the scene: menus, toolbar, objects, inspector, content, scripts, console.</summary>
internal sealed unsafe partial class EditorApp
{
    private const string Objects = "Objects", Inspector = "Inspector", ContentPanel = "Content", AnimationPanel = "Animation", ConsoleTitle = "Console";
    private readonly HashSet<AssetId> _unsavedData = new();
    private string? _madeData;
    private AssetId? _selectedData;
    /// <summary>The picture, model or sound from Content that the inspector shows.</summary>
    private AssetId? _selectedAsset;
    private bool _showGrid = true, _showScreen = true, _stopping, _showConsole, _resetLayout = true, _showProject;
    private int _frontContent;
    private string _filter = "", _message = "";
    private AssetId? _draggedAsset;
    private string? _draggedPrefab;

    // Dialogs: the one asked for this frame, and what has been typed in it.
    private string? _dialog;
    private string _newName = "", _newFolder = "";
    private int _newTemplate;
    private bool _new3D, _newLua;
    private Action? _afterSaving;
    // A folder chosen in the system's own dialog, which answers on another thread.
    private string? _chosenFolder;
    private Action<string>? _onFolder;
    private SDL.DialogFileCallback? _folderCallback;

    private static readonly (string Folder, string Title, string About)[] Templates =
    [
        ("2D", "2D starter", "A small platformer: a character to run and jump with, coins to collect and a script to read."),
        ("3D", "3D starter", "A 3D character to walk around a small course, with a camera that follows."),
        ("Online", "Online starter", "A small island where several players collect coins together, with a server and a scene to begin in."),
        ("Adventure", "The Last Lantern", "A whole small 3D adventure to play and take apart: people, a shop, spirits, puzzles, saved games."),
        ("Empty", "Empty", "Just a camera."),
    ];

    private void SetUpLook()
    {
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;
        // Window units are pixels on Windows, where "150%" has to make the text bigger; other systems scale the units.
        Theme.Apply(Path.Combine(AppFolder, "Fonts"), Math.Clamp(SDL.GetWindowDisplayScale(_context.Window.Handle) / _context.Window.PixelDensity, 1, 4));
    }

    private void Shortcuts()
    {
        var io = ImGui.GetIO();
        if (_asksKey is not null) return; // any key may be the answer
        if (ImGui.IsKeyPressed(ImGuiKey.F1, false)) Help.Toggle();
        if (ImGui.IsKeyPressed(ImGuiKey.F2, false)) ShowCode(!_showCode);
        if (ImGui.IsKeyPressed(ImGuiKey.F5, false)) { if (_playing is null) Play(); else Stop(); }
        if (_scene is not null && _showCode)
        {
            // Letters, Delete and undo are for the text here.
            if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S, false)) SaveCode();
            if (!ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup)) Code.Keys();
            return;
        }
        if (_playing is not null)
        {
            // The game's own pause menu needs Escape.
            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false) && (_paused || !_playing.Scene.Menus.TakesEscape)) { Stop(); return; }
            if (ImGui.IsKeyPressed(ImGuiKey.F6, false) && CanPause) _paused = !_paused;
            return;
        }
        if (_scene is null) return;
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S, false)) SaveAll();
        // Text fields have their own undo, copy and delete.
        if (io.WantTextInput || ImGui.IsAnyItemActive() || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup)) return;
        if (io.KeyCtrl)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.Z)) { if (io.KeyShift) Redo(); else Undo(); }
            if (ImGui.IsKeyPressed(ImGuiKey.Y)) Redo();
            if (ImGui.IsKeyPressed(ImGuiKey.D, false)) Duplicate();
            if (ImGui.IsKeyPressed(ImGuiKey.A, false)) foreach (var o in _scene.Objects) if (!o.IsPart) _selected.Add(o.Id);
            return;
        }
        if (ImGui.IsKeyPressed(ImGuiKey.Delete, false) && !DeleteKey()) Delete();
        if (_looking) return; // W and E fly
        if (ImGui.IsKeyPressed(ImGuiKey.W, false)) _tool = Tool.Move;
        if (ImGui.IsKeyPressed(ImGuiKey.E, false)) _tool = Tool.Turn;
        if (ImGui.IsKeyPressed(ImGuiKey.R, false)) _tool = Tool.Scale;
        if (ImGui.IsKeyPressed(ImGuiKey.F, false)) FocusSelection();
    }

    private void Undo() { CommitInspector(); Reselect(_history.Undo()); }
    private void Redo() { CommitInspector(); Reselect(_history.Redo()); }

    private void Reselect(IReadOnlyList<int>? changed)
    {
        if (changed is null) return;
        if (changed.Count > 0) { _selected.Clear(); _selected.UnionWith(changed); }
        else _selected.RemoveWhere(id => _scene!.Objects.All(o => o.Id != id));
    }

    private void Delete()
    {
        CommitInspector();
        var doomed = WithHanging(Selection);
        if (doomed.Count == 0) return;
        _history.Do("Delete", doomed, () => doomed.ForEach(_scene!.RemoveNow));
        _selected.Clear();
    }

    /// <summary>The objects and all that hangs on them, each once, parents first.</summary>
    private List<SceneObject> WithHanging(IEnumerable<SceneObject> objects)
    {
        var chosen = objects.ToHashSet();
        return _scene!.Tree.Select(n => n.Object).Where(o => !o.IsPart && (chosen.Contains(o) || chosen.Any(o.IsUnder))).ToList();
    }

    /// <summary>Hang objects on another one, or on nothing, without them moving.</summary>
    private void Hang(IEnumerable<SceneObject> objects, SceneObject? on)
    {
        CommitInspector();
        var list = objects.Where(o => o != on && o.Parent != on && on?.IsUnder(o) != true).ToList();
        if (list.Count == 0) return;
        _history.Do(on is null ? "Take off" : $"Hang on {on.Name}", list, () =>
        {
            foreach (var o in list)
            {
                // Things of the screen are placed in what they hang on, so "where it was" has no meaning there.
                var screen = o.Get<ScreenItem>() is not null;
                o.SetParent(on, stay: !screen);
            }
        });
    }

    private void Duplicate()
    {
        CommitInspector();
        var chosen = Selection.ToHashSet();
        var from = WithHanging(chosen);
        if (from.Count == 0) return;
        List<SceneObject> copies = [];
        var numbers = new Dictionary<int, int>();
        _history.Do("Duplicate", [], () =>
        {
            foreach (var o in from)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(SceneFile.WriteObject(o));
                var copy = SceneFile.ReadObject(doc.RootElement, _scene!, Log.Warn);
                copy.Id = 0;
                // Copies hang on each other as the originals do.
                if (numbers.TryGetValue(copy.ParentId, out var parent)) copy.ParentId = parent;
                // Beside the original, or it looks as if nothing happened.
                else copy.Position += _scene!.Is3D && copy.Get<ScreenItem>() is null ? new Vector3(1, 0, 0) : new Vector3(32, -32, 0);
                _scene!.Insert(_scene.Objects.Count, copy);
                numbers[o.Id] = copy.Id;
                _scene.Fill(copy, Log.Warn);
                copies.Add(copy);
            }
            return copies;
        });
        _selected.Clear();
        _selected.UnionWith(from.Where(chosen.Contains).Select(o => numbers[o.Id]));
    }

    private void Add(string name, Vector3 position, params Behaviour[] components) => AddOn(null, name, position, components);

    private void AddOn(SceneObject? parent, string name, Vector3 position, params Behaviour[] components)
    {
        CommitInspector();
        SceneObject? made = null;
        _history.Do($"Add {name}", [], () =>
        {
            made = _scene!.Add(Unique(name));
            made.SetParent(parent, stay: false);
            made.Position = position;
            foreach (var c in components) made.Add(c);
            return [made];
        });
        Select(made);
    }

    private string Unique(string name)
    {
        var result = name;
        for (var n = 2; _scene!.Objects.Any(o => o.Name == result); n++) result = $"{name} {n}";
        return result;
    }

    private void AddAsset(AssetId id, Vector3 at)
    {
        if (_host.Assets.Manifest.Find(id) is not { } entry) return;
        var name = entry.Name[(entry.Name.LastIndexOf('/') + 1)..];
        if (entry.Kind is AssetKind.Sprite or AssetKind.Texture) Add(name, at, new Sprite { Picture = id });
        else if (entry.Kind == AssetKind.Model) Add(name, at, new Model3D { Model = id });
        else if (entry.Kind == AssetKind.Font) Add("Text", at, new Label { Font = id, Size = _scene!.Is3D ? 0.5f : 32 });
        else if (entry.Kind == AssetKind.Sound) Add(name, at, new SoundSource { Sound = id });
        else Log.Warn($"{name} is not something that can stand in a scene.");
    }

    /// <summary>Put a use of a prefab into the scene.</summary>
    private void AddPrefab(string prefab, Vector3 at) => Attempt(() =>
    {
        if (_isPrefab && prefab == _scene!.Name) throw new InvalidDataException("A prefab cannot have itself inside it.");
        CommitInspector();
        SceneObject? made = null;
        _history.Do($"Add {prefab}", [], () =>
        {
            made = _scene!.Spawn(prefab, at);
            made.Name = Unique(made.Name);
            return [made];
        });
        Select(made);
    });

    /// <summary>The middle of the scene view, on the ground in 3D.</summary>
    private Vector3 InFrontOfView()
    {
        var p = MouseInWorld(_viewMin + _viewSize * 0.5f);
        return _scene!.Is3D ? new Vector3(MathF.Round(p.X * 2) / 2, 0, MathF.Round(p.Z * 2) / 2) : new Vector3(MathF.Round(p.X), MathF.Round(p.Y), 0);
    }

    // ---- layout ----

    private void DrawLayout()
    {
        if (_scene is null || !Code.Whole) DrawMenu();
        if (_scene is null || _project is null)
        {
            _context.Renderer.View = null;
            DrawWelcome();
            Help.Draw(null);
            Dialogs();
            return;
        }
        if (!Code.Whole)
        {
            Guarded("The toolbar", DrawToolbar);
            Guarded("The status bar", DrawStatus);
        }
        var viewport = ImGui.GetMainViewport();
        var dock = ImGui.GetID("dock");
        if (_resetLayout) ArrangePanels(dock, viewport.WorkSize);
        // The panels keep their places while the code is there instead of them.
        var alive = _showCode ? ImGuiDockNodeFlags.KeepAliveOnly : 0;
        ImGui.DockSpaceOverViewport(dock, viewport, ImGuiDockNodeFlags.PassthruCentralNode | ImGuiDockNodeFlags.NoDockingOverCentralNode | alive);
        if (_showCode)
        {
            // An error in a script stands beside its line, so it needs no list. Others do.
            if (_showConsole && !AllProblems.Any()) Code.ShowConsole();
            _showConsole = false;
            Guarded("Code", () => Code.Draw(viewport.WorkPos, viewport.WorkSize));
        }
        else DrawPanels(dock);
        Guarded("Tools", DrawTools);
        Guarded("Help", () => Help.Draw(_viewMin.X + _viewSize.X));
        Dialogs();
        _toasts.Draw(viewport.WorkPos + viewport.WorkSize with { X = viewport.WorkSize.X * 0.5f });
    }

    private void DrawPanels(uint dock)
    {
        var middle = ImGuiP.DockBuilderGetCentralNode(dock);
        (_viewMin, _viewSize) = (middle.Pos, Vector2.Max(middle.Size, new Vector2(16)));
        var k = ImGui.GetIO().DisplayFramebufferScale;
        _context.Renderer.View = ((int)(_viewMin.X * k.X), (int)(_viewMin.Y * k.Y), (int)(_viewSize.X * k.X), (int)(_viewSize.Y * k.Y));

        // A panel that fails must not take the unsaved scene with it.
        Panel(Objects, DrawObjects);
        Panel(Inspector, DrawInspector);
        Panel(ContentPanel, DrawContent);
        _animationShown = false;
        Panel(AnimationPanel, DrawAnimation);
        if (!_animationShown) CommitAnimation();
        Panel(ConsoleTitle, DrawConsole);
        Panel(SpeedPanel.Title, () => _paused |= _speed.Draw(_playing is not null));
        if (_frontContent > 0 && --_frontContent == 0) ImGui.SetWindowFocus(_below);
        if (_frontAnimation) { ImGui.SetWindowFocus(AnimationPanel); _frontAnimation = false; }
        if (_showConsole)
        {
            // Never take the keyboard from someone typing: what they type next would be shortcuts.
            if (!ImGui.GetIO().WantTextInput) ImGui.SetWindowFocus(ConsoleTitle);
            _showConsole = false;
        }
        if (_playing is null) DrawSceneView();
        else { DrawOverGame(); DrawPlayingFrame(); }
        DropAsset();
    }

    /// <summary>Which of the panels below the scene is in front.</summary>
    private string _below = ContentPanel;

    private void Panel(string title, Action content)
    {
        if (ImGui.Begin(title))
        {
            if (_frontContent == 0 && title is (ContentPanel or AnimationPanel or ConsoleTitle or SpeedPanel.Title)) _below = title;
            if (Guarded(title, content) is { } wrong) Ui.Wrapped(wrong, Theme.Danger);
        }
        ImGui.End();
    }

    private readonly Dictionary<string, string> _failed = new();

    /// <summary>Draw something, and if that fails go on without it: no fault in it may take unsaved work along. Returns what went wrong.</summary>
    private string? Guarded(string what, Action draw)
    {
        var state = new ImGuiErrorRecoveryState();
        ImGuiP.ErrorRecoveryStoreState(&state);
        try
        {
            draw();
            _failed.Remove(what);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ImGuiP.ErrorRecoveryTryToRecoverState(&state);
            // It fails again in every frame, and is said once.
            if (_failed.GetValueOrDefault(what) != ex.Message) Log.Error($"{what} could not be shown: {ex}");
            _failed[what] = ex.Message;
            return ex.Message;
        }
    }

    private void ArrangePanels(uint dock, Vector2 size)
    {
        // Docked windows are all there from the next frame on: only then can one be put in front.
        (_resetLayout, _frontContent, _below) = (false, 2, ContentPanel);
        ImGuiP.DockBuilderRemoveNode(dock);
        ImGuiP.DockBuilderAddNode(dock, (ImGuiDockNodeFlags)(1 << 10)); // a dock space, which has a central node
        ImGuiP.DockBuilderSetNodeSize(dock, size);
        uint left, right, bottom, rest = dock;
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Left, 0.18f, &left, &rest);
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Right, 0.30f, &right, &rest);
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Down, 0.30f, &bottom, &rest);
        ImGuiP.DockBuilderDockWindow(Objects, left);
        ImGuiP.DockBuilderDockWindow(Inspector, right);
        ImGuiP.DockBuilderDockWindow(ContentPanel, bottom);
        ImGuiP.DockBuilderDockWindow(AnimationPanel, bottom);
        ImGuiP.DockBuilderDockWindow(ConsoleTitle, bottom);
        ImGuiP.DockBuilderDockWindow(SpeedPanel.Title, bottom);
        ImGuiP.DockBuilderFinish(dock);
    }
}
