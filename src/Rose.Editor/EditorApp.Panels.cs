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
    /// <summary>A script open in the editor's own text editor.</summary>
    private sealed class OpenScript(string path)
    {
        public string Path { get; } = path;
        public string Text = File.ReadAllText(path);
        public bool Unsaved { get; set; }
        public bool Open = true;
        public DateTime ReadAt { get; private set; } = File.GetLastWriteTimeUtc(path);

        public void Save()
        {
            File.WriteAllText(Path, Text);
            ReadAt = File.GetLastWriteTimeUtc(Path);
            Unsaved = false;
        }

        /// <summary>Changed by another program, and not here: show that version.</summary>
        public void Refresh()
        {
            if (Unsaved || !File.Exists(Path) || File.GetLastWriteTimeUtc(Path) == ReadAt) return;
            Text = File.ReadAllText(Path);
            ReadAt = File.GetLastWriteTimeUtc(Path);
        }
    }

    private const string Objects = "Objects", Inspector = "Inspector", ContentPanel = "Content", AnimationPanel = "Animation", ConsolePanel = "Console", ScriptsPanel = "Script";
    private readonly List<OpenScript> _openScripts = new();
    private string? _focusScript;
    private (string Path, int Line)? _goTo;
    private int _goToFrames;
    private bool _scriptsFocused;
    private readonly HashSet<AssetId> _unsavedData = new();
    private string? _madeData;
    private AssetId? _selectedData;
    /// <summary>The picture, model or sound from Content that the inspector shows.</summary>
    private AssetId? _selectedAsset;
    private bool _showGrid = true, _showScreen = true, _stopping, _showConsole, _resetLayout = true, _showProject;
    private int _frontContent;
    private ImFontPtr _codeFont;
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
        // The system's own interface font, if it is where it usually is; ImGui's built-in one otherwise.
        string[] fonts = [@"C:\Windows\Fonts\segoeui.ttf", "/System/Library/Fonts/SFNS.ttf", "/usr/share/fonts/truetype/ubuntu/Ubuntu-R.ttf",
            "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"];
        if (fonts.FirstOrDefault(File.Exists) is { } font) io.Fonts.AddFontFromFileTTF(font, 16);
        // Code reads best with every letter as wide as the next.
        string[] codeFonts = [@"C:\Windows\Fonts\consola.ttf", "/System/Library/Fonts/SFNSMono.ttf", "/System/Library/Fonts/Menlo.ttc",
            "/usr/share/fonts/truetype/ubuntu/UbuntuMono-R.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf"];
        if (codeFonts.FirstOrDefault(File.Exists) is { } codeFont) _codeFont = io.Fonts.AddFontFromFileTTF(codeFont, 15);
        var style = ImGui.GetStyle();
        // Window units are pixels on Windows, where "150%" has to make the text bigger; other systems scale the units.
        var scale = Math.Clamp(SDL.GetWindowDisplayScale(_context.Window.Handle) / _context.Window.PixelDensity, 1, 4);
        style.ScaleAllSizes(scale);
        style.FontScaleDpi = scale;
        style.WindowMenuButtonPosition = ImGuiDir.None;
        style.FramePadding = new Vector2(8, 5) * scale;
        style.FrameRounding = 3 * scale;
        var c = style.Colors;
        var rose = new Vector4(0.80f, 0.30f, 0.42f, 1);
        c[(int)ImGuiCol.WindowBg] = new(0.13f, 0.12f, 0.15f, 1);
        c[(int)ImGuiCol.PopupBg] = new(0.15f, 0.14f, 0.18f, 1);
        c[(int)ImGuiCol.TitleBg] = c[(int)ImGuiCol.TitleBgActive] = c[(int)ImGuiCol.MenuBarBg] = new(0.10f, 0.09f, 0.12f, 1);
        c[(int)ImGuiCol.FrameBg] = new(0.21f, 0.19f, 0.25f, 1);
        c[(int)ImGuiCol.FrameBgHovered] = new(0.29f, 0.26f, 0.34f, 1);
        c[(int)ImGuiCol.FrameBgActive] = new(0.35f, 0.31f, 0.41f, 1);
        c[(int)ImGuiCol.Button] = new(0.27f, 0.24f, 0.32f, 1);
        c[(int)ImGuiCol.ButtonHovered] = rose with { W = 0.75f };
        c[(int)ImGuiCol.ButtonActive] = rose;
        c[(int)ImGuiCol.Header] = rose with { W = 0.45f };
        c[(int)ImGuiCol.HeaderHovered] = rose with { W = 0.6f };
        c[(int)ImGuiCol.HeaderActive] = rose with { W = 0.8f };
        c[(int)ImGuiCol.CheckMark] = c[(int)ImGuiCol.SliderGrab] = c[(int)ImGuiCol.SliderGrabActive] = new(0.95f, 0.45f, 0.55f, 1);
        c[(int)ImGuiCol.Tab] = c[(int)ImGuiCol.TabDimmed] = new(0.16f, 0.14f, 0.19f, 1);
        c[(int)ImGuiCol.TabSelected] = c[(int)ImGuiCol.TabDimmedSelected] = new(0.30f, 0.22f, 0.30f, 1);
        c[(int)ImGuiCol.TabHovered] = rose with { W = 0.6f };
        c[(int)ImGuiCol.TabSelectedOverline] = rose;
    }

    private void Shortcuts()
    {
        var io = ImGui.GetIO();
        if (_asksKey is not null) return; // any key may be the answer
        if (ImGui.IsKeyPressed(ImGuiKey.F1, false)) { if (_showHelp) _showHelp = false; else ShowHelp(_helpPage); }
        if (ImGui.IsKeyPressed(ImGuiKey.F5, false)) { if (_playing is null) Play(); else Stop(); }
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
        DrawMenu();
        if (_scene is null || _project is null)
        {
            _context.Renderer.View = null;
            DrawWelcome();
            DrawHelp();
            Dialogs();
            return;
        }
        DrawToolbar();
        var viewport = ImGui.GetMainViewport();
        var dock = ImGui.GetID("dock");
        if (_resetLayout) ArrangePanels(dock, viewport.WorkSize);
        ImGui.DockSpaceOverViewport(dock, viewport, ImGuiDockNodeFlags.PassthruCentralNode | ImGuiDockNodeFlags.NoDockingOverCentralNode);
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
        Panel(ConsolePanel, DrawConsole);
        _speedShown = false;
        Panel(SpeedPanel, DrawSpeed);
        DrawScripts();
        DrawTools();
        if (_frontContent > 0 && --_frontContent == 0) ImGui.SetWindowFocus(ContentPanel);
        if (_frontAnimation) { ImGui.SetWindowFocus(AnimationPanel); _frontAnimation = false; }
        if (_showConsole)
        {
            // Never take the keyboard from someone typing: what they type next would be shortcuts.
            if (!ImGui.GetIO().WantTextInput) ImGui.SetWindowFocus(ConsolePanel);
            _showConsole = false;
        }
        if (_playing is null) DrawSceneView();
        else { DrawOverGame(); DrawPlayingFrame(); }
        DropAsset();
        DrawHelp();
        Dialogs();
    }

    private static void Panel(string title, Action content)
    {
        if (ImGui.Begin(title))
        {
            var state = new ImGuiErrorRecoveryState();
            ImGuiP.ErrorRecoveryStoreState(&state);
            try { content(); }
            catch (Exception ex) when (ex is DataException or IOException or InvalidDataException or KeyNotFoundException or UnauthorizedAccessException)
            {
                ImGuiP.ErrorRecoveryTryToRecoverState(&state);
                ImGui.TextWrapped(ex.Message);
            }
        }
        ImGui.End();
    }

    private void ArrangePanels(uint dock, Vector2 size)
    {
        // Docked windows are all there from the next frame on: only then can one be put in front.
        (_resetLayout, _frontContent) = (false, 2);
        ImGuiP.DockBuilderRemoveNode(dock);
        ImGuiP.DockBuilderAddNode(dock, (ImGuiDockNodeFlags)(1 << 10)); // a dock space, which has a central node
        ImGuiP.DockBuilderSetNodeSize(dock, size);
        uint left, right, bottom, rest = dock;
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Left, 0.17f, &left, &rest);
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Right, 0.30f, &right, &rest);
        ImGuiP.DockBuilderSplitNode(rest, ImGuiDir.Down, 0.30f, &bottom, &rest);
        ImGuiP.DockBuilderDockWindow(Objects, left);
        ImGuiP.DockBuilderDockWindow(Inspector, right);
        ImGuiP.DockBuilderDockWindow(ContentPanel, bottom);
        ImGuiP.DockBuilderDockWindow(AnimationPanel, bottom);
        ImGuiP.DockBuilderDockWindow(ConsolePanel, bottom);
        ImGuiP.DockBuilderDockWindow(SpeedPanel, bottom);
        ImGuiP.DockBuilderDockWindow(ScriptsPanel, bottom);
        ImGuiP.DockBuilderFinish(dock);
    }

    private void DrawMenu()
    {
        if (!ImGui.BeginMainMenuBar()) return;
        var editing = _scene is not null && _playing is null;
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("New project...")) Ask("New project");
            if (ImGui.MenuItem("Open project...")) ChooseFolder(folder => AskToSave(() => Attempt(() => OpenProject(EditorProject.Open(folder)))));
            if (ImGui.BeginMenu("Open recent", _settings.Recent.Count > 0))
            {
                foreach (var folder in _settings.Recent.ToList())
                    if (ImGui.MenuItem(folder)) AskToSave(() => Attempt(() => OpenProject(EditorProject.Open(folder))));
                ImGui.EndMenu();
            }
            ImGui.Separator();
            if (ImGui.MenuItem("New scene...", "", false, editing)) Ask("New scene");
            if (ImGui.BeginMenu("Open scene", editing))
            {
                foreach (var name in _project!.SceneNames)
                    if (ImGui.MenuItem(name, "", !_isPrefab && name == _scene!.Name)) AskToSave(() => Attempt(() => OpenScene(name)));
                ImGui.EndMenu();
            }
            if (ImGui.MenuItem("Save all", "Ctrl+S", false, editing)) SaveAll();
            ImGui.Separator();
            if (ImGui.MenuItem("Export game...", "", false, editing && _exporting is null)) ChooseFolder(Export);
            ImGui.SetItemTooltip("Make a folder with the finished game in it, to give to people");
            if (ImGui.BeginMenu("Export server", editing && _exporting is null))
            {
                void For(string system, string player)
                {
                    if (ImGui.MenuItem(system + "...", "", false, Directory.Exists(player))) ChooseFolder(folder => ExportServer(folder, player));
                }
                For("For this computer", PlayerFolder);
                if (!OperatingSystem.IsLinux()) For("For Linux", Path.Combine(ServersFolder, "linux-x64"));
                For("For a Raspberry Pi", Path.Combine(ServersFolder, "linux-arm64"));
                ImGui.EndMenu();
            }
            ImGui.SetItemTooltip("For a game online: make a folder with the program that all players connect to");
            ImGui.Separator();
            if (ImGui.MenuItem("Quit")) AskToSave(_context.Quit);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Edit", editing))
        {
            if (ImGui.MenuItem($"Undo {_history.UndoLabel}", "Ctrl+Z", false, _history.UndoLabel is not null)) Undo();
            if (ImGui.MenuItem($"Redo {_history.RedoLabel}", "Ctrl+Y", false, _history.RedoLabel is not null)) Redo();
            ImGui.Separator();
            if (ImGui.MenuItem("Duplicate", "Ctrl+D", false, _selected.Count > 0)) Duplicate();
            if (ImGui.MenuItem("Delete", "Del", false, _selected.Count > 0)) Delete();
            ImGui.Separator();
            ImGui.MenuItem("Snap to grid", "hold Ctrl", ref _snap);
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Add", editing)) { AddMenu(); ImGui.EndMenu(); }
        if (ImGui.BeginMenu("Project", editing))
        {
            if (ImGui.MenuItem("Settings...")) _showProject = true;
            if (ImGui.MenuItem("New script...")) Ask("New script");
            if (ImGui.MenuItem("Open in a code editor")) OpenInCodeEditor();
            ImGui.SetItemTooltip("Visual Studio Code or Visual Studio: point at something of the engine there to read what it does");
            if (ImGui.MenuItem("Open folder")) SDL.OpenURL(new Uri(_project!.Root).AbsoluteUri);
            if (ImGui.MenuItem("Build", "", false, _building is null)) StartBuild();
            ImGui.SetItemTooltip("Happens by itself when a file in Content or Scripts changes");
            if (ImGui.MenuItem("Delete saved games", "", false, _host.Saves.All.Count > 0))
                foreach (var game in _host.Saves.All.ToList()) _host.Saves.Delete(game.Name);
            ImGui.SetItemTooltip("Those saved while playing here in the editor");
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Tools", editing)) { ToolsMenu(); ImGui.EndMenu(); }
        if (ImGui.BeginMenu("View", _scene is not null))
        {
            ImGui.MenuItem("Grid", "", ref _showGrid);
            ImGui.MenuItem("Things on the screen", "", ref _showScreen);
            ImGui.SetItemTooltip("Scores, buttons and other things that stay on the screen while the game moves behind them");
            ImGui.MenuItem("Colliders while playing", "", ref _showColliders);
            ImGui.SetItemTooltip("The spaces that things take up, as green lines over the running game");
            if (ImGui.MenuItem("Look at selection", "F", false, editing && _selected.Count > 0)) FocusSelection();
            if (ImGui.MenuItem("Reset panels")) _resetLayout = true;
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Help"))
        {
            if (ImGui.MenuItem("Contents", "F1")) ShowHelp();
            if (ImGui.MenuItem("Your first 2D game")) ShowHelp("first-2d-game");
            if (ImGui.MenuItem("Your first 3D game")) ShowHelp("first-3d-game");
            if (ImGui.MenuItem("Scripts")) ShowHelp("scripts");
            if (ImGui.MenuItem("Every component")) ShowHelp("components");
            if (ImGui.MenuItem("Keys of the editor")) ShowHelp("keys");
            if (ImGui.MenuItem("Versions")) ShowHelp("versions");
            ImGui.Separator();
            ImGui.TextDisabled($"Rose Engine {EngineVersion.Text}");
            ImGui.EndMenu();
        }
        if (_project is not null)
        {
            var state = _building is not null ? "Building..." : _exporting is not null ? "Exporting..." : _problems.Count > 0 ? "Scripts have errors, see Console" : "";
            var text = $"{state}   {_project.Info.Name} / {_scene?.Name}{(UnsavedWork ? " *" : "")}";
            ImGui.SetCursorPosX(ImGui.GetWindowWidth() - ImGui.CalcTextSize(text).X - 16);
            ImGui.TextDisabled(text);
        }
        ImGui.EndMainMenuBar();
    }

    private void AddMenu()
    {
        var at = InFrontOfView();
        if (_scene!.Is3D)
        {
            foreach (var kind in Enum.GetValues<ShapeKind>())
                if (ImGui.MenuItem(kind.ToString()))
                {
                    var ground = kind == ShapeKind.Ground;
                    Add(kind.ToString(), at + (ground ? default : new Vector3(0, 0.5f, 0)), new Shape3D { Shape = kind },
                        kind switch
                        {
                            ShapeKind.Ground => new BoxCollider { Size = new(1, 0.2f, 1), Offset = new(0, -0.1f, 0) },
                            ShapeKind.Ball => new BallCollider { Radius = 0.5f },
                            ShapeKind.Ramp => new RampCollider { Size = Vector3.One },
                            _ => new BoxCollider { Size = Vector3.One },
                        });
                    if (ground) _scene.Objects[^1].Scale = new Vector3(20, 1, 20);
                }
            if (ImGui.MenuItem("3D model")) Add("Model", at, new Model3D());
            if (ImGui.MenuItem("Crate to push")) Add("Crate", at + new Vector3(0, 0.5f, 0), new Shape3D { Color = new(0.72f, 0.52f, 0.33f, 1) }, new BoxCollider { Size = Vector3.One }, new Body());
            // An evening, so that it shows what it does.
            if (ImGui.MenuItem("Daylight")) Add("Daylight", at, new Daylight { SunColor = new(1, 0.72f, 0.5f), SunStrength = 0.7f, SkyStrength = 0.6f, FogTo = 120 });
        }
        else
        {
            if (ImGui.MenuItem("Sprite")) Add("Sprite", at, new Sprite());
            if (ImGui.MenuItem("Wall or floor")) Add("Wall", at, new Sprite { Color = new(0.45f, 0.42f, 0.55f, 1), Size = new(256, 48) }, new BoxCollider { Size = new(256, 48, 1) });
            if (ImGui.MenuItem("Crate to push")) Add("Crate", at, new Sprite { Color = new(0.72f, 0.52f, 0.33f, 1), Size = new(64, 64) }, new BoxCollider(), new Body());
        }
        if (ImGui.MenuItem("Player"))
        {
            if (_scene.Is3D) Add("Player", at + new Vector3(0, 0.5f, 0), new Shape3D { Shape = ShapeKind.Cylinder, Color = new(0.9f, 0.45f, 0.55f, 1) }, new CapsuleCollider { Radius = 0.5f, Height = 1 }, new PlayerControl { Speed = 5, JumpHeight = 1.5f, Gravity = 20, StepHeight = 0.3f });
            else Add("Player", at, new Sprite { Color = new(0.9f, 0.45f, 0.55f, 1) }, new BoxCollider(), new PlayerControl());
        }
        if (ImGui.MenuItem("Camera")) Add("Camera", at + (_scene.Is3D ? new Vector3(0, 3, -8) : default), new GameCamera());
        if (ImGui.MenuItem("Camera picture"))
        {
            // Of the selected camera, or else of one that is there for pictures.
            var camera = Selection.Select(o => o.Get<GameCamera>()).FirstOrDefault(c => c is not null) ?? _scene.All<GameCamera>().OrderByDescending(c => c.ShowsOn == CameraShowsOn.Pictures).FirstOrDefault();
            Add("Camera picture", at + (_scene.Is3D ? new Vector3(0, 0.5f, 0) : default), new CameraPicture { Camera = camera?.Object.Name ?? "" });
        }
        if (ImGui.MenuItem("Text")) Add("Text", at + (_scene.Is3D ? new Vector3(0, 1, 0) : default), new Label { Size = _scene.Is3D ? 0.5f : 32 });
        if (ImGui.BeginMenu("On the screen")) { AddScreenMenu(); ImGui.EndMenu(); }
        if (ImGui.BeginMenu("Particles"))
        {
            foreach (var (name, particles, above) in ParticleKinds.All(_scene.Is3D))
                if (ImGui.MenuItem(name)) Add(name, at + above, particles);
            ImGui.EndMenu();
        }
        if (ImGui.MenuItem("Sound")) Add("Sound", at, new SoundSource());
        if (ImGui.MenuItem("Empty object")) Add("Object", at);
    }

    /// <summary>What is added goes into the menu that is showing, so a menu can be filled one thing after another.</summary>
    private void AddScreenMenu()
    {
        _showScreen = true;
        var menu = _scene!.Menus.Preview?.Object;
        if (menu is not null) ImGui.TextDisabled($"In {menu.Name}");
        if (ImGui.MenuItem("Text##screen")) AddOnScreen("Text", new ScreenText { Spot = ScreenSpot.Top }, new Vector3(0, -40, 0));
        if (ImGui.MenuItem("Button")) AddOnScreen("Button", new Rose.Scenes.Button { Spot = ScreenSpot.Middle }, default);
        if (ImGui.MenuItem("Text box")) AddOnScreen("Text box", new Rose.Scenes.TextBox { Spot = ScreenSpot.Middle }, default);
        if (ImGui.MenuItem("Slider or bar")) AddOnScreen("Slider", new Rose.Scenes.Slider { Spot = ScreenSpot.Middle }, default);
        if (ImGui.MenuItem("Panel or picture")) AddOnScreen("Panel", new Panel { Spot = ScreenSpot.Middle }, default);
        ImGui.Separator();
        if (!ImGui.MenuItem("Pause menu")) return;
        // References are by name, so a second one needs a name of its own.
        var name = "Pause menu";
        for (var i = 2; _scene.Objects.Any(o => o.Name == name); i++) name = $"Pause menu {i}";
        CommitInspector();
        _history.Do("Add " + name, [], () =>
        {
            var first = _scene.Objects.Count;
            var on = Make(name, new Menu { Escape = true }, null);
            Make("Paused", new ScreenText { Spot = ScreenSpot.Middle, Text = "Paused", Size = 56 }, on, 150);
            Make("Resume button", new Rose.Scenes.Button { Spot = ScreenSpot.Middle, Text = "Resume", Does = ButtonAction.CloseMenu }, on, 60);
            Make("Restart button", new Rose.Scenes.Button { Spot = ScreenSpot.Middle, Text = "Start again", Does = ButtonAction.RestartScene }, on, -10);
            Make("Quit button", new Rose.Scenes.Button { Spot = ScreenSpot.Middle, Text = "Quit", Does = ButtonAction.Quit }, on, -80);
            return _scene.Objects.Skip(first).ToList();

            SceneObject Make(string called, Behaviour what, SceneObject? parent, float up = 0)
            {
                var o = _scene.Add(called);
                o.SetParent(parent, stay: false);
                o.Position = new Vector3(0, up, 0);
                o.Add(what);
                return o;
            }
        });
        Select(_scene.Objects.First(o => o.Name == name));

        void AddOnScreen(string called, ScreenItem item, Vector3 place) => AddOn(menu, called, place, item);
    }

    private void DrawToolbar()
    {
        var flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.MenuBar;
        if (ImGuiP.BeginViewportSideBar("toolbar", ImGui.GetMainViewport(), ImGuiDir.Up, ImGui.GetFrameHeight(), flags) && ImGui.BeginMenuBar())
        {
            if (_playing is null)
            {
                if (ToolButton("Move", _tool == Tool.Move, "Move what is selected (W)")) _tool = Tool.Move;
                if (ToolButton("Turn", _tool == Tool.Turn, "Turn it (E)")) _tool = Tool.Turn;
                if (ToolButton("Scale", _tool == Tool.Scale, "Make it bigger or smaller (R)")) _tool = Tool.Scale;
                if (ToolButton("Snap", _snap, "Move in steps on the grid. Holding Ctrl does the opposite while you drag.")) _snap = !_snap;
            }
            var width = ImGui.CalcTextSize("Play  1 player  Stop  Pause").X + ImGui.GetStyle().FramePadding.X * 6;
            ImGui.SetCursorPosX((ImGui.GetWindowWidth() - width) * 0.5f);
            if (_playing is null) { if (ToolButton("Play", false, "Play this scene (F5)")) Play(); ChoosePlayers(); }
            else
            {
                if (ToolButton("Stop", true, "Back to editing, with everything as it was (F5, or Esc if the game does not use it)")) Stop();
                // A server and the other players don't wait.
                ImGui.BeginDisabled(!CanPause);
                if (ToolButton("Pause", _paused, "F6")) _paused = !_paused;
                if (ToolButton("Step", false, "One frame at a time")) (_paused, _step) = (true, true);
                ImGui.EndDisabled();
            }
            var hint = _playing is not null ? "Playing. Changes made now are not kept."
                : _scene!.Is3D ? "Right mouse: look, with WASD to fly   Middle: slide   Wheel: closer" : "Right mouse: slide   Wheel: zoom";
            ImGui.SetCursorPosX(ImGui.GetWindowWidth() - ImGui.CalcTextSize(hint).X - 16);
            ImGui.TextDisabled(hint);
            ImGui.EndMenuBar();
        }
        ImGui.End();
    }

    private bool CanPause => _host.Connection is null or { State: ConnectionState.Offline };

    private void ChoosePlayers()
    {
        if (ToolButton(_players == 1 ? "1 player" : $"{_players} players", _players > 1, "How many try the game. With more than one, a server starts too, and a window opens for each of the others.")) ImGui.OpenPopup("players");
        if (!ImGui.BeginPopup("players")) return;
        for (var n = 1; n <= Trial.MostPlayers; n++)
            if (ImGui.MenuItem(n == 1 ? "1 player" : $"{n} players, on a server", "", n == _players)) _players = n;
        ImGui.EndPopup();
    }

    private static bool ToolButton(string label, bool on, string tip)
    {
        if (on) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.80f, 0.30f, 0.42f, 1));
        var pressed = ImGui.Button(label);
        if (on) ImGui.PopStyleColor();
        ImGui.SetItemTooltip(tip);
        return pressed;
    }

    private void DrawPlayingFrame()
    {
        var color = _paused ? new Vector4(0.95f, 0.75f, 0.3f, 1) : new Vector4(0.80f, 0.30f, 0.42f, 1);
        ImGui.GetBackgroundDrawList().AddRect(_viewMin, _viewMin + _viewSize, ImGui.GetColorU32(color), 0, 0, 3);
    }

    // ---- objects ----

    private unsafe void DrawObjects()
    {
        var scene = _playing?.Scene ?? _scene!;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "search", ref _filter, 64);
        if (_playing is null)
        {
            if (ImGui.Button("+ Add", new Vector2(-1, 0))) ImGui.OpenPopup("add");
            if (ImGui.BeginPopup("add")) { AddMenu(); ImGui.EndPopup(); }
        }
        var (hung, hangOn) = (false, (SceneObject?)null);
        if (ImGui.BeginChild("list"))
        {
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
                var row = ImGui.GetFrameHeight() * 0.8f;
                if (!searching)
                {
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + depth * row);
                    if (HasRowsUnder(i))
                    {
                        var folded = _folded.Contains(o.Id);
                        if (Fold(folded, new Vector2(row, ImGui.GetTextLineHeight())) && !_folded.Remove(o.Id)) _folded.Add(o.Id);
                        if (folded) hidden = depth;
                    }
                    else ImGui.Dummy(new Vector2(row, 1));
                    ImGui.SameLine(0, 0);
                }
                var on = o.ActiveInScene;
                var blue = o.Prefab is not null && on;
                if (blue) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.55f, 0.78f, 1, 1));
                if (!on) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                if (ImGui.Selectable(o.Name.Length == 0 ? "(no name)" : o.Name, _selected.Contains(o.Id), ImGuiSelectableFlags.AllowDoubleClick))
                {
                    if (ImGui.GetIO().KeyCtrl) { CommitInspector(); if (!_selected.Remove(o.Id)) _selected.Add(o.Id); }
                    else Select(o);
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null) FocusSelection();
                }
                if (!on || blue) ImGui.PopStyleColor();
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

    private readonly HashSet<int> _folded = new();

    /// <summary>The little triangle before an object that others hang on.</summary>
    private static bool Fold(bool folded, Vector2 size)
    {
        var at = ImGui.GetCursorScreenPos() + size * 0.5f;
        var pressed = ImGui.InvisibleButton("fold", size);
        var r = size.Y * 0.22f;
        var color = ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGuiCol.Text : ImGuiCol.TextDisabled);
        if (folded) ImGui.GetWindowDrawList().AddTriangleFilled(at + new Vector2(-r, -r), at + new Vector2(r, 0), at + new Vector2(-r, r), color);
        else ImGui.GetWindowDrawList().AddTriangleFilled(at + new Vector2(-r, -r), at + new Vector2(r, -r), at + new Vector2(0, r), color);
        return pressed;
    }

    // ---- inspector ----

    private bool _inspecting;
    private string _inspectLabel = "Edit";

    /// <summary>An edit in the inspector is one step from the first change until the mouse or the field is let go.</summary>
    private void CommitInspector()
    {
        CommitAnimation();
        CommitData();
        if (!_inspecting) return;
        _inspecting = false;
        _history.End(_inspectLabel);
    }

    private void DrawInspector()
    {
        ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X * 0.58f);
        if (_selectedData is { } data && _host.Data.Contains(data)) DrawData(_host.Data.Load(data));
        else if (_selectedAsset is { } chosen && _host.Assets.Manifest.Find(chosen) is { } entry) DrawAsset(entry);
        else if (_playing is not null)
        {
            // The running copy: look, and try things. Stopping puts it all back.
            if (_playing.Scene.Objects.FirstOrDefault(o => _selected.Contains(o.Id)) is { } live) DrawObject(live);
            else ImGui.TextWrapped("Select an object to watch it. While the game is paused, click it in the picture.");
        }
        else
        {
            var target = Selection.LastOrDefault();
            // Remember how things are before any widget can change them.
            if (!_inspecting && !_history.IsOpen) _history.Begin(target is null ? [] : RecordsInto(target) is { } root ? new[] { target, root }.Distinct() : [target]);
            var mine = _history.IsOpen && _handle is null && !_animating;
            var changed = target is null ? DrawSceneSettings() : DrawObject(target);
            if (mine)
            {
                if (changed && !_inspecting) (_inspecting, _inspectLabel) = (true, target is null ? "Scene settings" : $"Edit {target.Name}");
                if (_inspecting && !ImGui.IsAnyItemActive()) CommitInspector();
                else if (!_inspecting) _history.Cancel();
            }
        }
        ImGui.PopItemWidth();
    }

    private bool DrawSceneSettings()
    {
        var s = _scene!;
        ImGui.TextUnformatted($"{(_isPrefab ? "Prefab" : "Scene")}: {s.Name}");
        ImGui.Separator();
        var changed = ImGui.ColorEdit3("Background", ref s.Background);
        if (s.Is3D)
        {
            changed |= ImGui.Checkbox("Realistic light", ref s.Realistic);
            ImGui.SetItemTooltip("Lights things like the real world, with shadows, instead of in flat cel-shaded steps");
            changed |= ImGui.DragFloat2("Sun", ref s.Sun, 0.5f);
            ImGui.SetItemTooltip("Degrees above the horizon, then around");
        }
        ImGui.Spacing();
        ImGui.TextDisabled("Select an object to change it.");
        return changed;
    }

    private bool DrawObject(SceneObject o)
    {
        ImGui.PushID(o.Id);
        var changed = ImGui.Checkbox("##active", ref o.Active);
        ImGui.SetItemTooltip("Off: not in the game until a script switches it on or makes a copy of it");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        changed |= ImGui.InputText("##name", ref o.Name, 128);
        if (_selected.Count > 1) ImGui.TextDisabled($"{_selected.Count} selected; this changes {o.Name}");
        var is3D = o.Scene.Is3D;
        var onScreen = o.Get<ScreenItem>() is not null;
        var step = is3D && !onScreen ? 0.05f : 1;
        if (RecordsInto(o) is { } root) changed |= DrawRecordedPlace(o, root, step);
        else
        {
            changed |= ImGui.DragFloat3("Position", ref o.Position, step);
            if (onScreen) ImGui.SetItemTooltip("Right and up from its spot on the screen, which counts as 720 high");
            else if (o.Parent is { } parent) ImGui.SetItemTooltip($"From {parent.Name}, which it hangs on");
            else if (!is3D) ImGui.SetItemTooltip("Right, up, and depth: things with a bigger depth are drawn further back");
            if (is3D) changed |= ImGui.DragFloat3("Rotation", ref o.Rotation, 0.5f);
            else changed |= ImGui.DragFloat("Rotation", ref o.Rotation.Z, 0.5f);
            changed |= ImGui.DragFloat3("Scale", ref o.Scale, 0.01f);
        }
        ImGui.Spacing();

        if (o.Prefab is { } prefab)
        {
            ImGui.TextWrapped($"From the prefab {prefab}. What it is made of is changed there, for every use of it at once.");
            if (_playing is null)
            {
                if (ImGui.Button("Open prefab")) _pending = () => AskToSave(() => Attempt(() => OpenPrefab(prefab)));
                ImGui.SameLine();
                if (ImGui.Button("Unlink")) _pending = () => Unlink(o);
                ImGui.SetItemTooltip("Make this one an ordinary object, which no longer changes with the prefab");
                ImGui.PopID();
                return changed;
            }
        }

        Behaviour? remove = null;
        (int From, int To)? reorder = null;
        for (var i = 0; i < o.Behaviours.Count; i++)
        {
            var b = o.Behaviours[i];
            ImGui.PushID(i);
            var keep = true;
            var name = Spaced(ShortName(b.DataTypeName));
            var open = ImGui.CollapsingHeader(b is MissingBehaviour ? name + " (missing)" : name, ref keep, ImGuiTreeNodeFlags.DefaultOpen);
            if (ImGui.BeginPopupContextItem("component"))
            {
                if (ImGui.MenuItem("Move up", "", false, i > 0)) reorder = (i, i - 1);
                if (ImGui.MenuItem("Move down", "", false, i < o.Behaviours.Count - 1)) reorder = (i, i + 1);
                if (ImGui.MenuItem("Remove")) keep = false;
                if (b.GetType().Assembly == typeof(Behaviour).Assembly && ImGui.MenuItem("What is this?")) ShowHelp("components", Spaced(ShortName(b.DataTypeName)));
                ImGui.EndPopup();
            }
            if (!keep) remove = b;
            if (open)
            {
                if (b is MissingBehaviour) ImGui.TextWrapped("No script defines this. Fix or bring back the script, or remove the component.");
                else
                {
                    _dataEditor!.Changed = false;
                    if (b is Animations animations) DrawAnimations(animations);
                    else if (b is Model3D model) DrawModel(model);
                    else
                    {
                        if (b is Sprite sprite && _host.Assets.Manifest.Find(sprite.Picture) is { Kind: AssetKind.Sprite })
                            _dataEditor.Choices = field => field is nameof(Sprite.Animation) or nameof(Sprite.MovingAnimation) or nameof(Sprite.FastAnimation) or nameof(Sprite.AirAnimation) ? _host.Assets.LoadSprite(sprite.Picture).Tags.Select(t => t.Name) : null;
                        if (b is CameraPicture)
                            _dataEditor.Choices = field => field == nameof(CameraPicture.Camera) ? Shown.Objects.Where(c => c.Get<GameCamera>() is not null).Select(c => c.Name).Distinct() : null;
                        b.VisitData(_dataEditor);
                        _dataEditor.Choices = null;
                    }
                    if (_playing is not null) DrawRemembered(b);
                    changed |= ToolsInspect(b);
                    if (_dataEditor.Changed)
                    {
                        changed = true;
                        b.Faulted = false; // maybe that was what was wrong with it
                    }
                }
                ImGui.Spacing();
            }
            ImGui.PopID();
        }
        if (remove is not null) { o.Remove(remove); changed = true; }
        if (reorder is { } r) { o.Reorder(r.From, r.To); changed = true; }

        if (ImGui.Button("+ Add component", new Vector2(-1, 0))) ImGui.OpenPopup("add component");
        if (ImGui.BeginPopup("add component"))
        {
            foreach (var (typeName, type) in DataTypes.All.Where(t => typeof(Behaviour).IsAssignableFrom(t.Type)).OrderBy(t => t.Type.Assembly != typeof(Behaviour).Assembly).ThenBy(t => t.Name, StringComparer.Ordinal))
            {
                if (!ImGui.MenuItem(Spaced(ShortName(typeName))) || !DataTypes.TryFind(typeName, out _, out var create)) continue;
                try
                {
                    var made = (Behaviour)create();
                    if (made is Collider collider) Fit(collider, o, is3D);
                    if (made is PlayerControl control && is3D) (control.Speed, control.JumpHeight, control.Gravity, control.StepHeight) = (5, 1.5f, 20, 0.3f);
                    if (made is Label label && is3D) label.Size = 0.5f;
                    o.Add(made);
                    changed = true;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Error($"{typeName} could not be made: {ex.Message}"); }
            }
            ImGui.Separator();
            if (_playing is null && ImGui.MenuItem("New script...")) Ask("New script");
            ImGui.EndPopup();
        }
        ImGui.PopID();
        return changed;
    }

    /// <summary>A collider as large as what it is on is nearly always what is wanted.</summary>
    private static void Fit(Collider collider, SceneObject o, bool is3D)
    {
        var size = is3D ? Vector3.One : new Vector3(64, 64, 1);
        if (LocalBounds(o) is { } fit)
        {
            size = Vector3.Max(fit.Max - fit.Min, new Vector3(is3D ? 0.05f : 1));
            collider.Offset = (fit.Min + fit.Max) * 0.5f;
        }
        var wide = is3D ? MathF.Max(size.X, size.Z) : size.X;
        switch (collider)
        {
            case BoxCollider box: box.Size = size; break;
            case RampCollider ramp: ramp.Size = size; break;
            case BallCollider ball: ball.Radius = MathF.Max(wide, size.Y) / 2; break;
            case CapsuleCollider capsule: (capsule.Radius, capsule.Height) = (wide / 2, size.Y); break;
        }
    }

    private static string ShortName(string typeName) => typeName[(typeName.LastIndexOf('.') + 1)..];

    /// <summary>"BoxCollider" as "Box Collider".</summary>
    internal static string Spaced(string name)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }

    private void DrawData(DataAsset asset)
    {
        ImGui.TextUnformatted(asset.AssetName + (_unsavedData.Contains(asset.Id) ? " *" : ""));
        ImGui.TextDisabled(ShortName(asset.DataTypeName));
        ImGui.Separator();
        if (asset is Material material) DrawLive(_previews.Material(material, _turn), turns: true, most: 170);
        if (_changingData is null) _dataBefore = _host.Data.ToJson(asset);
        _dataEditor!.Changed = false;
        asset.VisitData(_dataEditor);
        if (_dataEditor.Changed) { _unsavedData.Add(asset.Id); _changingData = asset.Id; _previews.Changed(asset.Id.ToString()); }
        if (!ImGui.IsAnyItemActive()) CommitData();
        ImGui.Spacing();
        ImGui.TextDisabled("Everything that uses it changes with it. Ctrl+S saves it.");
    }

    /// <summary>The data asset that is being changed, and how it was before.</summary>
    private AssetId? _changingData;
    private string _dataBefore = "";

    private void CommitData()
    {
        if (_changingData is not { } id) return;
        _changingData = null;
        if (_host.Data.Contains(id)) _history.DataChanged($"Change {ShortName(_host.Data.Load(id).AssetName.Replace('/', '.'))}", id, _dataBefore, _host.Data.ToJson(_host.Data.Load(id)));
    }

    /// <summary>A model, with a place for a material on each part that its file has.</summary>
    private void DrawModel(Model3D model)
    {
        var file = _host.Assets.Manifest.Find(model.Model) is { Kind: AssetKind.Model } ? _host.Assets.LoadModel(model.Model) : null;
        _dataEditor!.LeaveOut = nameof(Model3D.Parts);
        if (file is not null) _dataEditor.Choices = field => field is nameof(Model3D.Animation) or nameof(Model3D.MovingAnimation) or nameof(Model3D.FastAnimation) or nameof(Model3D.AirAnimation) ? file.Clips.Select(c => c.Name) : null;
        model.VisitData(_dataEditor);
        (_dataEditor.LeaveOut, _dataEditor.Choices) = (null, null);
        var names = file?.Materials.Select(m => m.Name).Distinct().ToList() ?? [];
        // Those that a changed file no longer has are shown too, to take them off.
        names.AddRange(model.Parts.Where(p => p.Material is not null && !names.Contains(p.Part)).Select(p => p.Part ?? "").Distinct().ToList());
        if (names.Count < 2 && model.Parts.Count == 0) return;
        if (!ImGui.TreeNodeEx("Parts")) return;
        foreach (var name in names)
        {
            var at = model.Parts.FindIndex(p => (p.Part ?? "") == name);
            var material = at < 0 ? null : model.Parts[at].Material;
            var before = material;
            ImGui.PushID(name);
            _dataEditor.Reference(name.Length == 0 ? "(no name)" : name, ref material);
            ImGui.PopID();
            if (material == before) continue;
            if (at >= 0) model.Parts.RemoveAt(at);
            if (material is not null) model.Parts.Add(new ModelPart { Part = name, Material = material });
        }
        ImGui.TreePop();
    }

    // ---- content ----

    private void DrawContent()
    {
        if (ImGui.Button("Open folder")) SDL.OpenURL(new Uri(_project!.Content).AbsoluteUri);
        ImGui.SetItemTooltip("Put pictures (.png, .aseprite), models (.glb, .gltf), sounds (.wav, .ogg, .mp3, .flac) and fonts (.ttf, .otf) here, or drop them on this window");
        ImGui.SameLine();
        if (ImGui.Button("New script...")) Ask("New script");
        ImGui.SameLine();
        if (_scene!.Is3D)
        {
            if (ImGui.Button("New material...")) Ask("New material");
            ImGui.SetItemTooltip("What things are made of: a colour or picture, how it shines, bumps and glow");
            ImGui.SameLine();
        }
        if (ImGui.Button("New shader...")) Ask("New shader");
        ImGui.SetItemTooltip("Changes the whole picture of a camera, with a Picture Shader on it");
        ImGui.SameLine();
        if (ImGui.Button("Plugins...")) _showPlugins = true;
        ImGui.SetItemTooltip("Scripts, tools, content and prefabs that somebody made for more than one game");
        ImGui.SameLine();
        ImGui.TextDisabled("Drag things into the scene. Double-click a sound to hear it, a script or prefab to change it.");
        if (!ImGui.BeginChild("files")) { ImGui.EndChild(); return; }
        var size = 72 * ImGui.GetStyle().FontScaleDpi;
        var perRow = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / (size + ImGui.GetStyle().ItemSpacing.X)));
        var n = 0;
        foreach (var name in _project!.SceneNames)
            if (Tile($"scene {name}", name, "Scene", size, null, !_isPrefab && name == _scene!.Name) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null)
                AskToSave(() => Attempt(() => OpenScene(name)));
        foreach (var name in _project.PrefabNames)
            if (Tile($"prefab {name}", name, "Prefab", size, null, _isPrefab && name == _scene!.Name) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null)
                AskToSave(() => Attempt(() => OpenPrefab(name)));
        foreach (var path in _project.ScriptFiles)
            if (Tile(path, Path.GetFileNameWithoutExtension(path), _problems.Any(p => p.File == path) ? "Script (errors)" : "Script", size, null, false) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                EditScript(path);
        foreach (var path in _project.ToolFiles)
            if (Tile(path, Path.GetFileNameWithoutExtension(path), _toolProblems.Any(p => p.File == path) ? "Tool (errors)" : "Tool", size, null, false) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                EditScript(path);
        foreach (var path in _project.ShaderFiles)
            if (Tile(path, EditorProject.ShaderName(path), _shaderProblems.Any(p => p.File == path) ? "Shader (errors)" : "Shader", size, null, false) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                EditScript(path);
        foreach (var e in _host.Assets.Manifest.Entries.ToArray())
        {
            if (e.Kind == AssetKind.Shader) continue; // its file is there already, also when it does not compile
            // Atlas pages are how sprites are stored, not something to use.
            if (e.Name.Split('/')[0] is var from && from != "Game" && _project.Plugins.All(p => p.Key != from)) continue;
            var kind = e.Kind == AssetKind.Data ? ShortName(_host.Data.TypeNameOf(e.Id)) : e.Kind.ToString();
            var clicked = Tile(e.Id.ToString(), e.Name[(e.Name.LastIndexOf('/') + 1)..], kind, size, e, (_selectedData ?? _selectedAsset) == e.Id);
            if (clicked)
            {
                Select(null);
                if (e.Kind == AssetKind.Data) _selectedData = e.Id;
                else (_selectedAsset, _shownClip) = (e.Id, "");
            }
            if (clicked && e.Kind == AssetKind.Sound && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) TryOut(e.Id);
            if (clicked && e.Kind is not (AssetKind.Data or AssetKind.Sound) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null) AddAsset(e.Id, InFrontOfView());
        }
        ImGui.EndChild();

        bool Tile(string id, string label, string kind, float side, Formats.ManifestEntry? asset, bool on)
        {
            if (n++ % perRow != 0) ImGui.SameLine();
            ImGui.PushID(id);
            ImGui.BeginGroup();
            var from = ImGui.GetCursorScreenPos();
            var clicked = ImGui.Selectable("##tile", on, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(side, side));
            ImGui.SetItemTooltip(asset is null ? $"{label} ({kind})" : $"{asset.Name} ({kind})");
            if ((asset is { Kind: AssetKind.Sprite or AssetKind.Texture or AssetKind.Model or AssetKind.Sound or AssetKind.Font } || (asset is not null && IsMaterial(asset))) && _playing is null && ImGui.BeginDragDropSource())
            {
                byte any = 0;
                ImGui.SetDragDropPayload("asset", &any, 1);
                ImGui.TextUnformatted(label);
                _draggedAsset = asset.Id;
                ImGui.EndDragDropSource();
            }
            if (kind == "Prefab" && _playing is null && ImGui.BeginDragDropSource())
            {
                byte any = 0;
                ImGui.SetDragDropPayload("prefab", &any, 1);
                ImGui.TextUnformatted(label);
                _draggedPrefab = label;
                ImGui.EndDragDropSource();
            }
            var draw = ImGui.GetWindowDrawList();
            draw.AddRect(from, from + new Vector2(side), ImGui.GetColorU32(ImGuiCol.Border), 4);
            // Only for what is on the screen: a picture of each thing in a big project would take long.
            var seen = ImGui.IsItemVisible();
            if (!seen || !(asset is null ? Thumbnail(draw, kind, label, from + new Vector2(6), side - 12) : Thumbnail(draw, asset, from + new Vector2(6), side - 12)))
            {
                var text = kind.Split(' ')[0];
                draw.AddText(from + (new Vector2(side) - ImGui.CalcTextSize(text)) * 0.5f, ImGui.GetColorU32(kind.EndsWith(')') ? new Vector4(1, 0.45f, 0.45f, 1) : new Vector4(0.65f, 0.6f, 0.72f, 1)), text);
            }
            draw.PushClipRect(from, from + new Vector2(side, side * 2));
            draw.AddText(from + new Vector2(0, side + 2), ImGui.GetColorU32(ImGuiCol.Text), label);
            draw.PopClipRect();
            ImGui.Dummy(new Vector2(side, ImGui.GetTextLineHeight() + 2));
            ImGui.EndGroup();
            ImGui.PopID();
            return clicked;
        }
    }

    private bool IsMaterial(Formats.ManifestEntry e) => e.Kind == AssetKind.Data && _host.Data.Contains(e.Id) && ShortName(_host.Data.TypeNameOf(e.Id)) == nameof(Material);

    private Playing _tryingOut;

    /// <summary>Play a sound, or stop it if it is playing.</summary>
    private void TryOut(AssetId sound)
    {
        var audio = _context.Audio;
        var again = audio.IsPlaying(_tryingOut) && _triedOut == sound;
        audio.Stop(_tryingOut);
        if (!again) (_tryingOut, _triedOut) = (audio.Play(sound, SoundBus.Interface), sound);
    }

    private AssetId _triedOut;

    private bool Thumbnail(ImDrawListPtr draw, Formats.ManifestEntry e, Vector2 at, float side)
    {
        Gpu.Texture texture;
        var (uv0, uv1, size) = (Vector2.Zero, Vector2.One, Vector2.One);
        if (IsMaterial(e))
        {
            var id = e.Id;
            return Show(e.Id.ToString(), renderer => _previews.Material(_host.Data.Load<Material>(id))(renderer));
        }
        if (e.Kind == AssetKind.Model) return Show(e.Id.ToString(), _previews.Model(e.Id));
        if (e.Kind == AssetKind.Font) return Show(e.Id.ToString(), Previews.Font(e.Id, "Aa", 0.5f));
        if (e.Kind == AssetKind.Texture)
        {
            texture = _host.Assets.Get(_host.Assets.LoadTexture(e.Id));
            size = new Vector2(texture.Width, texture.Height);
        }
        else if (e.Kind == AssetKind.Sprite && _host.Assets.LoadSprite(e.Id) is var sheet && sheet.Frame(0) is { IsEmpty: false } frame)
        {
            texture = _host.Assets.Get(frame.Texture);
            (uv0, size) = (new Vector2(frame.Uv.X, frame.Uv.Y), frame.Size);
            uv1 = uv0 + new Vector2(frame.Uv.Z, frame.Uv.W);
        }
        else return false;
        size *= side / Math.Max(size.X, size.Y);
        at += (new Vector2(side) - size) * 0.5f;
        draw.AddImage(ImGuiBackend.TextureRef(texture), at, at + size, uv0, uv1);
        return true;

        bool Show(string key, Action<Render.Renderer> make)
        {
            if (_previews.Of(key, make) is not { } picture) return false;
            draw.AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
            return true;
        }
    }

    /// <summary>A scene or prefab, as it was last saved.</summary>
    private bool Thumbnail(ImDrawListPtr draw, string kind, string name, Vector2 at, float side)
    {
        if (kind is not ("Scene" or "Prefab")) return false;
        var path = kind == "Prefab" ? _project!.PrefabFile(name) : Path.Combine(_project!.Scenes, name + SceneFile.Extension);
        if (_previews.Of(path, _previews.Scene(path, kind == "Prefab")) is not { } picture) return false;
        draw.AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
        return true;
    }

    // ---- something from Content in the inspector ----

    /// <summary>How far the big picture was turned with the mouse, and the clip or animation it plays.</summary>
    private Vector2 _turn;
    private string _shownClip = "";

    private double Now => Environment.TickCount64 / 1000.0;

    private void DrawAsset(Formats.ManifestEntry e)
    {
        ImGui.TextUnformatted(e.Name);
        ImGui.TextDisabled(e.Kind.ToString());
        ImGui.Separator();
        var assets = _host.Assets;
        switch (e.Kind)
        {
            case AssetKind.Texture:
                var texture = assets.Get(assets.LoadTexture(e.Id));
                Picture(texture, Vector2.Zero, Vector2.One, new Vector2(texture.Width, texture.Height), default);
                ImGui.TextUnformatted($"{texture.Width} x {texture.Height} pixels");
                break;
            case AssetKind.Sprite:
                var sheet = assets.LoadSprite(e.Id);
                var frame = sheet.Frame(sheet.FrameAt(sheet.FindTag(_shownClip), Now));
                if (!frame.IsEmpty) Picture(assets.Get(frame.Texture), new(frame.Uv.X, frame.Uv.Y), new(frame.Uv.X + frame.Uv.Z, frame.Uv.Y + frame.Uv.W), frame.Size, frame.Offset, sheet.CanvasSize);
                Clips(sheet.Tags.Select(t => t.Name), "(all frames)");
                ImGui.TextUnformatted($"{sheet.CanvasSize.X:0} x {sheet.CanvasSize.Y:0} pixels, {Count(sheet.Frames.Count, "frame")}");
                break;
            case AssetKind.Model:
                var model = assets.LoadModel(e.Id);
                DrawLive(_previews.Model(e.Id, _shownClip, Now, _turn), turns: true);
                Clips(model.Clips.Select(c => c.Name), "(standing still)");
                var size = model.BoundsMax - model.BoundsMin;
                ImGui.TextUnformatted($"{size.X:0.##} wide, {size.Y:0.##} high, {size.Z:0.##} deep");
                ImGui.TextUnformatted($"{Count(model.TriangleCount, "triangle")}, {Count(model.Materials.Count, "material")}, {Count(model.Clips.Count, "clip")}");
                break;
            case AssetKind.Font:
                DrawLive(Previews.Font(e.Id, "ABCDEFGHIJKLM\nNOPQRSTUVWXYZ\nabcdefghijklm\nnopqrstuvwxyz\n0123456789\n.,:;!?&@()", 0.09f), turns: false);
                break;
            case AssetKind.Sound:
                var playing = _triedOut == e.Id && _context.Audio.IsPlaying(_tryingOut);
                if (ImGui.Button(playing ? "Stop" : "Play", new Vector2(ImGui.GetContentRegionAvail().X, 0))) TryOut(e.Id);
                var length = _context.Audio.Length(e.Id);
                ImGui.ProgressBar(playing && length > 0 ? (float)(_context.Audio.Seconds(_tryingOut) / length) : 0, new Vector2(-1, 6 * ImGui.GetStyle().FontScaleDpi), "");
                if (length > 0) ImGui.TextUnformatted($"{length:0.0} seconds");
                break;
        }
        ImGui.Spacing();
        if (e.Kind != AssetKind.Map) ImGui.TextDisabled("Drag it from Content into the scene.");

        static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";

        void Clips(IEnumerable<string> names, string none)
        {
            var all = names.ToList();
            if (all.Count == 0 || !ImGui.BeginCombo("Animation", _shownClip.Length == 0 ? none : _shownClip)) return;
            if (ImGui.Selectable(none, _shownClip.Length == 0)) _shownClip = "";
            foreach (var name in all)
                if (ImGui.Selectable(name, name == _shownClip)) _shownClip = name;
            ImGui.EndCombo();
        }

        // In the middle of a square, bigger if it is small. A frame keeps its place in the whole picture.
        void Picture(Gpu.Texture from, Vector2 uv0, Vector2 uv1, Vector2 size, Vector2 offset, Vector2? whole = null)
        {
            var side = LiveSide(320);
            var all = whole ?? size;
            var scale = side / Math.Max(all.X, all.Y);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(new Vector4(0.17f, 0.15f, 0.22f, 1)), 4);
            var corner = at + (new Vector2(side) - all * scale) / 2 + offset * scale;
            draw.AddImage(ImGuiBackend.TextureRef(from), corner, corner + size * scale, uv0, uv1);
            ImGui.Dummy(new Vector2(side));
        }
    }

    private static float LiveSide(float most) => Math.Min(ImGui.GetContentRegionAvail().X, most * ImGui.GetStyle().FontScaleDpi);

    /// <summary>A big picture that the renderer draws each frame, and that turns when it is dragged.</summary>
    private void DrawLive(Action<Render.Renderer> make, bool turns, float most = 320)
    {
        var side = LiveSide(most);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - side) / 2);
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##live", new Vector2(side));
        if (turns)
        {
            if (ImGui.IsItemActive()) _turn = new(_turn.X + ImGui.GetIO().MouseDelta.X * 0.5f, Math.Clamp(_turn.Y + ImGui.GetIO().MouseDelta.Y * 0.5f, -100, 70));
            else ImGui.SetItemTooltip("Drag to turn it");
        }
        if (_previews.Live(make) is { } picture)
            ImGui.GetWindowDrawList().AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
    }

    /// <summary>A tile let go over the scene view becomes an object there.</summary>
    private void DropAsset()
    {
        if ((_draggedAsset is null && _draggedPrefab is null) || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        var (asset, prefab) = (_draggedAsset, _draggedPrefab);
        (_draggedAsset, _draggedPrefab) = (null, null);
        var mouse = ImGui.GetIO().MousePos;
        if (_playing is null && mouse.X >= _viewMin.X && mouse.Y >= _viewMin.Y && mouse.X < _viewMin.X + _viewSize.X && mouse.Y < _viewMin.Y + _viewSize.Y)
        {
            if (prefab is not null) AddPrefab(prefab, MouseInWorld(mouse));
            else if (_host.Assets.Manifest.Find(asset!.Value) is { } entry && IsMaterial(entry)) PutOn(_host.Data.Load<Material>(entry.Id), mouse);
            else AddAsset(asset!.Value, MouseInWorld(mouse));
        }
    }

    /// <summary>Make the thing under the mouse of a material.</summary>
    private void PutOn(Material material, Vector2 mouse)
    {
        CommitInspector();
        if (Pick(mouse) is not { } o) return;
        if (o.Prefab is not null) { Log.Warn($"{o.Name} is a prefab: open that to change what every use of it is made of."); return; }
        if (o.Get<Shape3D>() is null && o.Get<Model3D>() is null) { Log.Warn($"{o.Name} has no shape or model to put a material on."); return; }
        _history.Do($"Put {ShortName(material.AssetName.Replace('/', '.'))} on {o.Name}", [o], () =>
        {
            foreach (var shape in o.Behaviours.OfType<Shape3D>()) shape.Material = material;
            foreach (var model in o.Behaviours.OfType<Model3D>()) model.Material = material;
        });
        Select(o);
    }

    // ---- scripts and console ----

    /// <summary>Open a script, at a line if there is one to go to.</summary>
    private void EditScript(string path, int line = 0)
    {
        Attempt(() =>
        {
            if (_openScripts.All(s => s.Path != path)) _openScripts.Add(new OpenScript(path));
            _focusScript = path;
            if (line > 0) (_goTo, _goToFrames, _scriptsFocused) = ((path, line), 60, false);
        });
    }

    /// <summary>Where a line begins and ends, in bytes, as the text field counts.</summary>
    internal static (int From, int To) LineAt(string text, int line)
    {
        var start = 0;
        for (var n = 1; n < line && text.IndexOf('\n', start) is var end and >= 0; n++) start = end + 1;
        var stop = text.IndexOf('\n', start) is var e and >= 0 ? e : text.Length;
        var from = System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(0, start));
        return (from, from + System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(start, stop - start)));
    }

    private void OpenInCodeEditor(string? script = null)
    {
        if (_project!.OpenInCodeEditor(script)) return;
        Log.Warn("Found neither Visual Studio Code nor Visual Studio. Help > Contents > Scripts says how to get one.");
        if (script is not null) SDL.OpenURL(new Uri(script).AbsoluteUri);
    }

    private void DrawScripts()
    {
        if (_openScripts.Count == 0) return;
        // The click that asked for a line still belongs to the panel it was in, so this takes a few frames. A panel that
        // can't be shown must not keep taking the keyboard.
        if (_goTo is not null && --_goToFrames < 0) _goTo = null;
        if (_focusScript is not null || (_goTo is not null && !ImGui.IsAnyMouseDown() && !_scriptsFocused)) ImGui.SetNextWindowFocus();
        if (ImGui.Begin(ScriptsPanel) && ImGui.BeginTabBar("scripts"))
        {
            foreach (var s in _openScripts.ToList())
            {
                Attempt(s.Refresh);
                var flags = (s.Unsaved ? ImGuiTabItemFlags.UnsavedDocument : 0) | (_focusScript == s.Path ? ImGuiTabItemFlags.SetSelected : 0);
                if (ImGui.BeginTabItem($"{Path.GetFileName(s.Path)}###{s.Path}", ref s.Open, flags))
                {
                    if (ImGui.Button("Save") || (s.Unsaved && ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S, false))) Attempt(s.Save);
                    ImGui.SameLine();
                    if (ImGui.Button("Open in another program"))
                    {
                        if (Path.GetExtension(s.Path) is ".cs" or LuaScripts.Extension) OpenInCodeEditor(s.Path);
                        else SDL.OpenURL(new Uri(s.Path).AbsoluteUri);
                    }
                    ImGui.SetItemTooltip("Scripts open with the whole project, so that Visual Studio Code or Visual Studio knows the engine");
                    if (_problems.Concat(_shaderProblems).Concat(_toolProblems).FirstOrDefault(p => p.File == s.Path) is { } problem)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(new Vector4(1, 0.5f, 0.45f, 1), $"Line {problem.Line}: {problem.Message}");
                    }
                    var room = (nuint)(System.Text.Encoding.UTF8.GetByteCount(s.Text) + 65536);
                    if (!_codeFont.IsNull) ImGui.PushFont(_codeFont, 0);
                    var (from, to) = (-1, 0);
                    if (_goTo is { } go && go.Path == s.Path)
                    {
                        // The text field has to be the one in use before a line in it can be chosen, which takes it a frame.
                        _scriptsFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
                        if (_scriptsFocused && !ImGui.IsAnyMouseDown()) ImGui.SetKeyboardFocusHere();
                        (from, to) = LineAt(s.Text, go.Line);
                    }
                    ImGuiInputTextCallback choose = data =>
                    {
                        (data->SelectionStart, data->SelectionEnd, data->CursorPos) = (from, to, to);
                        _goTo = null;
                        return 0;
                    };
                    // A field that takes the Tab key can't be put to use from here, so it doesn't until then.
                    var typing = from < 0 ? ImGuiInputTextFlags.AllowTabInput : ImGuiInputTextFlags.CallbackAlways;
                    if (ImGui.InputTextMultiline("##text", ref s.Text, room, new Vector2(-1, -1), typing, from < 0 ? null! : choose)) s.Unsaved = true;
                    if (!_codeFont.IsNull) ImGui.PopFont();
                    ImGui.EndTabItem();
                }
                if (s.Open) continue;
                // Closing a tab keeps the work: an unsaved script is saved.
                if (!s.Unsaved || Attempt(s.Save)) _openScripts.Remove(s);
                else s.Open = true;
            }
            ImGui.EndTabBar();
            _focusScript = null;
        }
        ImGui.End();
    }

    private bool _showInfo = true, _showWarnings = true, _showErrors = true;

    [System.Text.RegularExpressions.GeneratedRegex(@"([^\\/:*?""<>|()]+\.(?:cs|lua))(?:, line |:line )(\d+)")]
    internal static partial System.Text.RegularExpressions.Regex PlaceInScript();

    private void DrawConsole()
    {
        if (ImGui.Button("Clear")) lock (_consoleGate) _console.Clear();
        ImGui.SameLine();
        if (ImGui.Button("Copy"))
            lock (_consoleGate) ImGui.SetClipboardText(string.Join("\n", _console.Select(l => l.Text)));
        (LogLevel Level, string Text)[] lines;
        lock (_consoleGate) lines = _console.ToArray();
        Filter("Errors", l => l == LogLevel.Error, ref _showErrors);
        Filter("Warnings", l => l == LogLevel.Warn, ref _showWarnings);
        Filter("Messages", l => l < LogLevel.Warn, ref _showInfo);
        if (ImGui.BeginChild("lines"))
        {
            var atEnd = ImGui.GetScrollY() >= ImGui.GetScrollMaxY();
            for (var i = 0; i < lines.Length; i++)
            {
                var (level, text) = lines[i];
                // The same again and again is one line with a number.
                var times = 1;
                while (i + 1 < lines.Length && lines[i + 1] == lines[i]) { times++; i++; }
                if (!(level == LogLevel.Error ? _showErrors : level == LogLevel.Warn ? _showWarnings : _showInfo)) continue;
                var color = level switch { LogLevel.Error => new Vector4(1, 0.5f, 0.45f, 1), LogLevel.Warn => new Vector4(1, 0.82f, 0.4f, 1), _ => new Vector4(0.8f, 0.8f, 0.82f, 1) };
                ImGui.PushStyleColor(ImGuiCol.Text, color);
                ImGui.PushTextWrapPos(0);
                ImGui.TextUnformatted(times == 1 ? text : $"{text}  (x {times})");
                ImGui.PopTextWrapPos();
                ImGui.PopStyleColor();
                if (!ImGui.IsItemHovered() || PlaceInScript().Match(text) is not { Success: true } place) continue;
                var script = _project!.ScriptFiles.FirstOrDefault(f => Path.GetFileName(f) == place.Groups[1].Value.Trim());
                if (script is null) continue;
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip("Click to go to that line");
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) EditScript(script, int.Parse(place.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
            }
            if (atEnd) ImGui.SetScrollHereY(1);
        }
        ImGui.EndChild();

        void Filter(string name, Func<LogLevel, bool> which, ref bool on)
        {
            ImGui.SameLine();
            ImGui.Checkbox($"{name} ({lines.Count(l => which(l.Level))})###{name}", ref on);
        }
    }

    // ---- welcome and dialogs ----

    private void DrawWelcome()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * 0.5f, ImGuiCond.Always, new Vector2(0.5f));
        ImGui.SetNextWindowSize(new Vector2(560, 0) * ImGui.GetStyle().FontScaleDpi);
        if (ImGui.Begin("Welcome", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar))
        {
            ImGui.PushFont(null, 30);
            ImGui.TextUnformatted("Rose Editor");
            ImGui.PopFont();
            ImGui.TextDisabled("Make a game, or go on with one.");
            ImGui.Spacing();
            if (ImGui.Button("New project...", new Vector2(-1, 40))) Ask("New project");
            if (ImGui.Button("Open project...", new Vector2(-1, 40))) ChooseFolder(folder => Attempt(() => OpenProject(EditorProject.Open(folder))));
            if (ImGui.Button("Learn how", new Vector2(-1, 40))) ShowHelp();
            if (_settings.Recent.Count > 0)
            {
                ImGui.SeparatorText("Recent");
                foreach (var folder in _settings.Recent.ToList())
                    if (ImGui.Selectable(folder)) Attempt(() => OpenProject(EditorProject.Open(folder)));
            }
            if (_message.Length > 0) { ImGui.Spacing(); ImGui.TextWrapped(_message); }
        }
        ImGui.End();
    }

    private void Ask(string dialog)
    {
        (_dialog, _message, _newName) = (dialog, "", dialog switch { "New project" => "My Game", "New scene" => "level", "New material" => "Material", "New shader" => "Shader", "New tool" => "MyTool", "New plugin" => "My Plugin", _ => "MyScript" });
        if (_newFolder.Length == 0)
        {
            var documents = SDL.GetUserFolder(SDL.Folder.Documents);
            _newFolder = Path.Combine(string.IsNullOrEmpty(documents) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : documents, "Rose Projects");
        }
        _new3D = _scene?.Is3D ?? false;
        // As the last one, or as the project already does it.
        _newLua |= _project is { } project && project.ScriptFiles is { Count: > 0 } all && all.All(f => Path.GetExtension(f) == LuaScripts.Extension);
    }

    /// <summary>Go on with <paramref name="then"/>, after offering to save if anything would be lost.</summary>
    private void AskToSave(Action then)
    {
        CommitInspector();
        if (!UnsavedWork) { then(); return; }
        (_afterSaving, _dialog) = (then, "Save changes?");
    }

    private void ChooseFolder(Action<string> then)
    {
        _onFolder = then;
        // Kept in a field: the system calls it later, and it must still be there.
        _folderCallback = (_, files, _) =>
        {
            if (files == 0) { Log.Error($"The folder dialog did not open: {SDL.GetError()}"); return; }
            var first = System.Runtime.InteropServices.Marshal.ReadIntPtr(files);
            if (first != 0) Volatile.Write(ref _chosenFolder, System.Runtime.InteropServices.Marshal.PtrToStringUTF8(first));
        };
        SDL.ShowOpenFolderDialog(_folderCallback, 0, _context.Window.Handle, null!, false);
    }

    private void Dialogs()
    {
        if (Interlocked.Exchange(ref _chosenFolder, null) is { } folder && _onFolder is { } then) then(folder);
        if (_dialog is not null) { ImGui.OpenPopup(_dialog); _dialog = null; }
        var width = 520 * ImGui.GetStyle().FontScaleDpi;

        if (Modal("New project", width))
        {
            var enter = NameField();
            ImGui.InputText("Folder", ref _newFolder, 512);
            ImGui.SameLine();
            if (ImGui.Button("...")) ChooseFolder(f => _newFolder = f);
            for (var i = 0; i < Templates.Length; i++)
            {
                ImGui.RadioButton(Templates[i].Title, ref _newTemplate, i);
                ImGui.Indent();
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                ImGui.TextWrapped(Templates[i].About);
                ImGui.PopStyleColor();
                ImGui.Unindent();
            }
            var target = Path.Combine(_newFolder, EditorProject.SafeName(_newName));
            ImGui.TextDisabled("Makes " + target);
            if (Buttons("Create", _newName.Trim().Length > 0 && _newFolder.Length > 0, enter))
            {
                var name = _newName.Trim();
                var template = Path.Combine(AppFolder, "Templates", Templates[_newTemplate].Folder);
                EditorProject? made = null;
                if (Attempt(() => made = EditorProject.Create(target, name, template)))
                {
                    ImGui.CloseCurrentPopup();
                    _pending = () => AskToSave(() => Attempt(() => OpenProject(made!)));
                }
            }
            ImGui.EndPopup();
        }
        if (Modal("New scene", width))
        {
            var enter = NameField();
            ImGui.Checkbox("3D", ref _new3D);
            if (Buttons("Create", _newName.Trim().Length > 0, enter))
            {
                var (name, is3D) = (_newName.Trim(), _new3D);
                ImGui.CloseCurrentPopup();
                _pending = () => AskToSave(() => Attempt(() => NewScene(name, is3D)));
            }
            ImGui.EndPopup();
        }
        if (Modal("New script", width))
        {
            var enter = NameField();
            if (ImGui.RadioButton("C#", !_newLua)) _newLua = false;
            ImGui.SameLine();
            if (ImGui.RadioButton("Lua", _newLua)) _newLua = true;
            ImGui.SetItemTooltip("Both can do the same, and a project can have scripts in both");
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateScript(_newName.Trim(), _newLua))))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New shader", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateShader(_newName.Trim()))))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New material", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => _madeData = _project!.CreateMaterial(_newName.Trim())))
            {
                ImGui.CloseCurrentPopup();
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New tool", width))
        {
            var enter = NameField();
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => EditScript(_project!.CreateTool(_newName.Trim()))))
            {
                ImGui.CloseCurrentPopup();
                _openTools.Add(_newName.Trim());
                StartBuild();
            }
            ImGui.EndPopup();
        }
        if (Modal("New plugin", width))
        {
            var enter = NameField();
            ImGui.TextWrapped("Makes a folder for it in this project. Copy that folder to give the plugin to others.");
            if (Buttons("Create", _newName.Trim().Length > 0, enter) && Attempt(() => _project!.CreatePlugin(_newName.Trim())))
            {
                ImGui.CloseCurrentPopup();
                ChangePlugins(() => SDL.OpenURL(new Uri(_project!.Plugins.First(p => p.Name == _newName.Trim()).Folder).AbsoluteUri));
            }
            ImGui.EndPopup();
        }
        DrawOffered(width);
        DrawFound(width);
        if (Modal("Save changes?", width))
        {
            ImGui.TextWrapped("There are changes that are not saved.");
            if (ImGui.Button("Save") && SaveAll()) Finish();
            ImGui.SameLine();
            if (ImGui.Button("Don't save"))
            {
                // Said clearly, so nothing asks again on the way.
                _history.MarkSaved();
                foreach (var s in _openScripts) s.Unsaved = false;
                _unsavedData.Clear();
                Finish();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) { _afterSaving = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();

            void Finish()
            {
                (_pending, _afterSaving) = (_afterSaving, null);
                ImGui.CloseCurrentPopup();
            }
        }
        if (_showProject && _project is not null) DrawProjectSettings();
        // Outside every window and popup: this may replace the whole project.
        if (_pending is { } action) { _pending = null; action(); }
    }

    private Action? _pending;

    private void DrawProjectSettings()
    {
        var info = _project!.Info;
        // As high as the list of controls needs, while the screen allows it.
        ImGui.SetNextWindowSizeConstraints(default, ImGui.GetMainViewport().Size * 0.95f);
        ImGui.SetNextWindowSize(new Vector2(460, 0) * ImGui.GetStyle().FontScaleDpi);
        ImGui.SetNextWindowPos(ScreenCenter, ImGuiCond.Appearing, new Vector2(0.5f));
        if (ImGui.Begin("Project settings", ref _showProject, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize))
        {
            var name = info.Name;
            if (ImGui.InputText("Game name", ref name, 64)) info.Name = name;
            var changed = ImGui.IsItemDeactivatedAfterEdit();
            if (ImGui.BeginCombo("First scene", info.StartScene))
            {
                foreach (var s in _project.SceneNames)
                    if (ImGui.Selectable(s, s == info.StartScene)) (info.StartScene, changed) = (s, true);
                ImGui.EndCombo();
            }
            var size = stackalloc int[2] { info.Width, info.Height };
            if (ImGui.InputInt2("Window size", size)) (info.Width, info.Height) = (Math.Clamp(size[0], 160, 7680), Math.Clamp(size[1], 90, 4320));
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            var support = info.Support;
            if (ImGui.InputTextWithHint("Problems go to", "you@example.com", ref support, 200)) info.Support = support.Trim();
            changed |= ImGui.IsItemDeactivatedAfterEdit();
            ImGui.SetItemTooltip("Where players can send the report if the game crashes: a mail address or a web page. The game shows it, and sends nothing by itself.");
            changed |= DrawOnline(info);
            changed |= DrawControls(info);
            if (changed) Attempt(() => info.Save(_project.FilePath));
        }
        ImGui.End();
        if (!_showProject) StopAsking();
    }

    private bool DrawOnline(GameProject info)
    {
        ImGui.SeparatorText("Online");
        var changed = false;
        const string Same = "The same as the first scene";
        if (ImGui.BeginCombo("Server's scene", info.OnlineScene.Length > 0 ? info.OnlineScene : Same))
        {
            foreach (var s in _project!.SceneNames.Prepend(""))
                if (ImGui.Selectable(s.Length > 0 ? s : Same, s == info.OnlineScene)) (info.OnlineScene, changed) = (s, true);
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("Where players come to when they go online: it needs a Player Start. The first scene can be a title then, with a button.");
        var room = info.RoomSize;
        if (ImGui.DragInt("Players in a room", ref room, 0.2f, 0, 100, room > 0 ? "%d" : "no rooms, one world for all")) info.RoomSize = Math.Clamp(room, 0, 100);
        ImGui.SetItemTooltip("For a game that a few play together: each room is a game of its own. Buttons make a room, or join one by its code.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        var sight = info.Sight;
        if (ImGui.DragFloat("Players see", ref sight, 1, 0, 1e6f, sight > 0 ? "%.0f far" : "everything")) info.Sight = MathF.Max(0, sight);
        ImGui.SetItemTooltip("How far from their character players get to know of things. For big scenes: make it reach a little past the edges of the screen.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        var server = info.Server;
        if (ImGui.InputTextWithHint("Server", "name:7777#code", ref server, 128)) info.Server = server.Trim();
        ImGui.SetItemTooltip("The address that the server says when it starts. File > Export server makes one.\nWhile you play in the editor, a server on this computer is used instead.");
        changed |= ImGui.IsItemDeactivatedAfterEdit();
        if (info.Server.Length > 0 && !Net.ServerAddress.TryParse(info.Server, out _)) ImGui.TextWrapped("That is not a whole address. It looks like play.example.com:7777# and then a code of 26 letters and digits.");
        return changed;
    }

    /// <summary>The control that waits for a key to be pressed.</summary>
    private string? _asksKey;
    private string _newControl = "";

    private void StopAsking()
    {
        if (_asksKey is null) return;
        _asksKey = null;
        _context.Input.StopCatching();
    }

    /// <summary>What the player can do, and with which keys. Returns whether something changed.</summary>
    private bool DrawControls(GameProject info)
    {
        ImGui.SeparatorText("Controls");
        ImGui.TextWrapped("A script asks for one by its name: Input.Button(\"Jump\").IsDown. Player Control uses the first five.");
        var changed = false;
        if (_asksKey is not null && _context.Input.TakeCaught() is { } key)
        {
            var at = info.Controls.FindIndex(c => c.Name == _asksKey);
            if (key != Key.Escape && at >= 0 && !info.Controls[at].Keys.Contains(key)) Set(at, [.. info.Controls[at].Keys, key]);
            StopAsking();
        }
        ImGui.BeginDisabled(_playing is not null);
        var remove = -1;
        if (ImGui.BeginTable("controls", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("name");
            ImGui.TableSetupColumn("keys", ImGuiTableColumnFlags.WidthStretch);
            for (var i = 0; i < info.Controls.Count; i++)
            {
                var (name, keys) = info.Controls[i];
                ImGui.PushID(name);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(name);
                ImGui.TableNextColumn();
                for (var k = 0; k < keys.Count; k++)
                {
                    ImGui.PushID(k);
                    // A gamepad has an A too.
                    var called = (keys[k].Pad is >= PadButton.South and <= PadButton.North ? "Gamepad " : "") + _context.Input.NameOf(keys[k]);
                    if (InLine(called, k == 0)) Set(i, keys.Where((_, n) => n != k).ToList());
                    ImGui.SetItemTooltip("Click to take it off");
                    ImGui.PopID();
                }
                if (_asksKey == name) { if (InLine("Press a key...", keys.Count == 0)) StopAsking(); }
                else if (InLine("+", keys.Count == 0))
                {
                    _asksKey = name;
                    _context.Input.Catch();
                }
                ImGui.SetItemTooltip("Then press a key, a mouse button or something on a gamepad. Escape leaves it as it was.");
                if (Control.BuiltIn.FirstOrDefault(b => b.Name == name) is not { } built)
                {
                    if (InLine("Remove", false)) remove = i;
                }
                else if (!built.Keys.SequenceEqual(keys) && InLine("Reset", false)) Set(i, built.Keys);
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (remove >= 0) { info.Controls.RemoveAt(remove); changed = true; }
        var entered = ImGui.InputTextWithHint("##control", "Another, such as Shoot", ref _newControl, 32, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        var free = _newControl.Trim();
        ImGui.BeginDisabled(free.Length == 0 || info.Controls.Any(c => c.Name == free));
        if ((ImGui.Button("Add") || entered) && free.Length > 0 && info.Controls.All(c => c.Name != free))
        {
            info.Controls.Add(new Control(free, []));
            (_newControl, changed) = ("", true);
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if (changed) _host.Controls.Define(info.Controls);
        return changed;

        void Set(int at, IReadOnlyList<InputBinding> keys)
        {
            info.Controls[at] = info.Controls[at] with { Keys = keys };
            changed = true;
        }

        // Next to the last one while there is room.
        static bool InLine(string text, bool first)
        {
            var style = ImGui.GetStyle();
            var width = ImGui.CalcTextSize(text).X + style.FramePadding.X * 2;
            if (!first)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < width) ImGui.NewLine();
            }
            return ImGui.Button(text);
        }
    }

    private static Vector2 ScreenCenter => ImGui.GetMainViewport().Pos + ImGui.GetMainViewport().Size * 0.5f;

    private static bool Modal(string title, float width)
    {
        ImGui.SetNextWindowPos(ScreenCenter, ImGuiCond.Appearing, new Vector2(0.5f));
        ImGui.SetNextWindowSize(new Vector2(width, 0));
        return ImGui.BeginPopupModal(title, ImGuiWindowFlags.NoResize);
    }

    /// <summary>The name asked for by a dialog, ready to type over. Returns whether Enter was pressed in it.</summary>
    private bool NameField()
    {
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        return ImGui.InputText("Name", ref _newName, 64, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
    }

    private bool Buttons(string yes, bool allowed, bool enter)
    {
        if (_message.Length > 0) ImGui.TextWrapped(_message);
        ImGui.Spacing();
        if (!allowed) ImGui.BeginDisabled();
        var pressed = ImGui.Button(yes) || (enter && allowed);
        if (!allowed) ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        return pressed;
    }
}
