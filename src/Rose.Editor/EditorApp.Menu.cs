using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The menus, the toolbar under them, and the line at the bottom that says how things are.</summary>
internal sealed unsafe partial class EditorApp
{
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
            if (ImGui.MenuItem("Scene", _showCode ? "F2" : "", !_showCode)) ShowCode(false);
            if (ImGui.MenuItem("Code", _showCode ? "" : "F2", _showCode)) ShowCode(true);
            if (ImGui.MenuItem("Only the code", "F11", false, _showCode)) Code.Whole = true;
            ImGui.Separator();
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
            var text = $"{_project.Info.Name}  /  {_scene?.Name}{(UnsavedWork ? "  (not saved)" : "")}";
            ImGui.SetCursorPosX(ImGui.GetWindowWidth() - ImGui.CalcTextSize(text).X - Theme.Grid(4));
            Ui.Text(text, Theme.Muted);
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
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 8) * Theme.K);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 0) * Theme.K);
        var high = ImGui.GetFrameHeight();
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollWithMouse;
        if (ImGuiP.BeginViewportSideBar("toolbar", ImGui.GetMainViewport(), ImGuiDir.Up, high + Theme.Grid(4), flags))
        {
            if (Ui.Ghost($"{Icon.Scene}  Scene", "See and arrange what is in the scene (F2)", !_showCode)) ShowCode(false);
            ImGui.SameLine();
            if (Ui.Ghost($"{Icon.Code}  Code", "Write scripts, in the whole window (F2)", _showCode)) ShowCode(true);
            if (!_showCode && _playing is null) DrawHandles();
            DrawPlayButtons();
            DrawProgress();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    /// <summary>What dragging in the scene does.</summary>
    private void DrawHandles()
    {
        Gap();
        if (Ui.Square(Icon.Move, "Move what is selected (W)", _tool == Tool.Move)) _tool = Tool.Move;
        ImGui.SameLine();
        if (Ui.Square(Icon.Turn, "Turn it (E)", _tool == Tool.Turn)) _tool = Tool.Turn;
        ImGui.SameLine();
        if (Ui.Square(Icon.Scale, "Make it bigger or smaller (R)", _tool == Tool.Scale)) _tool = Tool.Scale;
        Gap();
        if (Ui.Ghost($"{Icon.Snap}  Snap", "Move in steps on the grid. Holding Ctrl does the opposite while you drag.", _snap)) _snap = !_snap;

        static void Gap()
        {
            ImGui.SameLine(0, Theme.Grid(3));
            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(at + new Vector2(0, Theme.Grid(1)), at + new Vector2(0, ImGui.GetFrameHeight() - Theme.Grid(1)), Theme.Color(Theme.Border));
            ImGui.SameLine(0, Theme.Grid(3));
        }
    }

    private void DrawPlayButtons()
    {
        var (play, stop) = ($"{Icon.Play}  Play", $"{Icon.Stop}  Stop");
        var players = $"{(_players == 1 ? Icon.User : Icon.Users)}  {_players}";
        var space = ImGui.GetStyle().ItemSpacing.X;
        var width = _playing is null ? Ui.WidthOf(play) + space + Ui.WidthOf(players) : Ui.WidthOf(stop) + (space + ImGui.GetFrameHeight()) * 2;
        ImGui.SameLine((ImGui.GetWindowWidth() - width) * 0.5f);
        if (_playing is null)
        {
            if (Ui.Primary(play)) Play();
            Ui.Tip("Play this scene (F5)");
            ImGui.SameLine();
            ChoosePlayers(players);
            return;
        }
        if (Ui.Primary(stop)) Stop();
        Ui.Tip("Back to editing, with everything as it was (F5, or Esc if the game does not use it)");
        // A server and the other players don't wait.
        ImGui.BeginDisabled(!CanPause);
        ImGui.SameLine();
        if (Ui.Square(Icon.Pause, _paused ? "Go on (F6)" : "Pause (F6)", _paused)) _paused = !_paused;
        ImGui.SameLine();
        if (Ui.Square(Icon.Step, "One frame at a time")) (_paused, _step) = (true, true);
        ImGui.EndDisabled();
    }

    /// <summary>On the right: what is being done, what is wrong, and saving.</summary>
    private void DrawProgress()
    {
        var problems = AllProblems.ToList();
        var busy = _building is not null ? "Building" : _exporting is not null ? "Exporting" : null;
        var wrong = problems.Count == 0 ? null : $"{Icon.Error}  {(problems.Count == 1 ? "1 error" : $"{problems.Count} errors")}";
        var save = $"{Icon.Save}  Save";
        var (space, radius) = (Theme.Grid(3), Theme.Grid(1.5f));
        var width = Ui.WidthOf(save) + (busy is null ? 0 : radius * 2 + ImGui.CalcTextSize(busy).X + space * 2) + (wrong is null ? 0 : Ui.WidthOf(wrong) + space);
        ImGui.SameLine(ImGui.GetWindowWidth() - width - ImGui.GetStyle().WindowPadding.X);
        ImGui.AlignTextToFramePadding();
        if (busy is not null)
        {
            Ui.Spinner(radius);
            ImGui.SameLine(0, Theme.Grid(2));
            Ui.Text(busy, Theme.Muted);
            ImGui.SameLine(0, space);
        }
        if (wrong is not null)
        {
            if (Ui.Danger(wrong)) EditScript(problems[0].File, problems[0].Line);
            Ui.Tip(problems[0] + "\n\nClick to go there.");
            ImGui.SameLine(0, space);
        }
        ImGui.BeginDisabled(!UnsavedWork || (_playing is not null && !Code.Unsaved));
        if (ImGui.Button(save)) SaveCode();
        Ui.Tip(UnsavedWork ? "Save everything (Ctrl+S)" : "Everything is saved");
        ImGui.EndDisabled();
    }

    /// <summary>The line at the bottom of the window: what the mouse does here, and whether the project is in order.</summary>
    private void DrawStatus()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 4) * Theme.K);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Window);
        ImGui.PushFont(null, Theme.Small);
        if (ImGuiP.BeginViewportSideBar("status", ImGui.GetMainViewport(), ImGuiDir.Down, ImGui.GetTextLineHeight() + Theme.Grid(2), ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings))
        {
            var hint = _playing is not null ? "Playing. Changes made now are not kept."
                : _showCode ? "Tab, Shift+Tab: in and out     Ctrl+/: comment     Ctrl+F: find     F11: only the code"
                : _scene!.Is3D ? "Right mouse: look, with WASD to fly     Middle: slide     Wheel: closer     F: go to what is selected"
                : "Right mouse: slide     Wheel: zoom     F: go to what is selected";
            Ui.Text(hint, Theme.Muted);
            if (_building is null && _lastBuild is not null)
            {
                var fine = _lastBuild.Succeeded && !AllProblems.Any();
                var state = fine ? $"{Icon.Done}  Content and scripts are up to date" : $"{Icon.Error}  The last build has errors";
                ImGui.SameLine(ImGui.GetWindowWidth() - ImGui.CalcTextSize(state).X - Theme.Grid(3));
                Ui.Text(state, fine ? Theme.Success : Theme.Danger);
            }
        }
        ImGui.End();
        ImGui.PopFont();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    private bool CanPause => _host.Connection is null or { State: ConnectionState.Offline };

    private void ChoosePlayers(string label)
    {
        if (Ui.Ghost(label, $"{(_players == 1 ? "1 player" : $"{_players} players")}. How many try the game: with more than one, a server starts too, and a window opens for each of the others.", _players > 1)) ImGui.OpenPopup("players");
        if (!ImGui.BeginPopup("players")) return;
        for (var n = 1; n <= Trial.MostPlayers; n++)
            if (ImGui.MenuItem(n == 1 ? "1 player" : $"{n} players, on a server", "", n == _players)) _players = n;
        ImGui.EndPopup();
    }

    private void DrawPlayingFrame()
    {
        var color = _paused ? Theme.Warning : Theme.Primary;
        ImGui.GetBackgroundDrawList().AddRect(_viewMin, _viewMin + _viewSize, ImGui.GetColorU32(color), 0, 0, 3);
    }
}
