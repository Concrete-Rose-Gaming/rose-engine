using System.Numerics;
using System.Text.Json;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Editing;
using Rose.Scenes;
using SDL3;

namespace Rose.Editor;

/// <summary>Tools: scripts of the project, and of its plugins, that work in the editor.</summary>
internal sealed unsafe partial class EditorApp
{
    /// <param name="Asks">It has something to fill in or look at, so the menu opens its window. Otherwise the menu runs it.</param>
    /// <param name="Runs">It has something to run, so its window has a button.</param>
    private sealed class ToolInUse(EditorTool tool, string title, bool asks, bool runs)
    {
        public readonly EditorTool Tool = tool;
        public readonly string Title = title;
        public readonly bool Asks = asks, Runs = runs;
        /// <summary>It threw while it was drawn, so it is left alone until the scripts are built again: it would throw again in every frame.</summary>
        public bool Faulted;
    }

    private readonly List<ToolInUse> _tools = new();
    /// <summary>The windows that are open, by the class of the tool: a build makes new tools of the same classes.</summary>
    private HashSet<string> _openTools = new(StringComparer.Ordinal);
    private IReadOnlyList<ScriptProblem> _toolProblems = [];
    private bool _showPlugins;
    private Plugin? _offered;
    /// <summary>A tool is changing the scene, and what it does is part of that step.</summary>
    private bool _toolChanges;

    private string ToolValues(EditorTool tool) => Path.Combine(_project!.Root, ".rose", "Tools", EditorProject.SafeName(tool.DataTypeName) + ".json");

    private void FindTools()
    {
        _tools.Clear();
        if (_scripts.Tools is not { } assembly) return;
        foreach (var (name, type) in DataTypes.All.Where(t => t.Type.Assembly == assembly && t.Type.IsAssignableTo(typeof(EditorTool))).OrderBy(t => t.Name, StringComparer.Ordinal).ToList())
        {
            if (!DataTypes.TryFind(name, out _, out var create)) continue;
            try
            {
                var tool = (EditorTool)create();
                var door = new Door(this);
                tool.Editor = door;
                if (File.Exists(ToolValues(tool)))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(ToolValues(tool)));
                    DataJson.Read(tool, doc.RootElement, (id, _) => _host.Data.Contains(id) ? _host.Data.Load(id) : null);
                }
                bool Has(string method) => type.GetMethod(method)!.DeclaringType != typeof(EditorTool);
                using var fields = JsonDocument.Parse(DataJson.Write(tool));
                _tools.Add(door.Tool = new ToolInUse(tool, tool.Title is { Length: > 0 } title ? title : Spaced(ShortName(name)),
                    fields.RootElement.EnumerateObject().Count() > 1 || Has(nameof(EditorTool.Window)) || Has(nameof(EditorTool.Draw)) || Has(nameof(EditorTool.Click)), Has(nameof(EditorTool.Run))));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Error($"The tool {name} cannot be used: {ex.Message}"); }
        }
    }

    private IEnumerable<ToolInUse> OpenTools => _tools.Where(t => !t.Faulted && _openTools.Contains(t.Tool.DataTypeName));

    // ---- running them ----

    /// <summary>Let a tool do something. Whatever it throws, the editor goes on.</summary>
    private static bool Let(ToolInUse t, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The first line of the tool's own that is on the way says where.
            var place = new System.Diagnostics.StackTrace(ex, true).GetFrames().FirstOrDefault(f => f.GetFileName() is { } file && file.EndsWith(".cs", StringComparison.Ordinal) && f.GetMethod()?.DeclaringType?.Assembly == t.Tool.GetType().Assembly);
            Log.Error(place is null ? $"{t.Title}: {ex.Message}" : $"{Path.GetFileName(place.GetFileName())}, line {place.GetFileLineNumber()}: {t.Title}: {ex.Message}");
            return false;
        }
    }

    private bool LetEveryFrame(ToolInUse t, Action action)
    {
        var state = new ImGuiErrorRecoveryState();
        ImGuiP.ErrorRecoveryStoreState(&state);
        if (Let(t, action)) return true;
        ImGuiP.ErrorRecoveryTryToRecoverState(&state);
        t.Faulted = true;
        return false;
    }

    /// <summary>Change the scene as one step. If the change throws, the scene is as it was before, and the exception goes on.</summary>
    private void ChangeScene(string what, Action change)
    {
        if (_playing is not null) throw new InvalidOperationException("the game is being played; stop it to change the scene");
        if (_toolChanges) { change(); return; }
        CommitInspector();
        _history.Begin(_scene!.Objects.Where(o => !o.IsPart));
        var before = _scene.Objects.Select(o => o.Id).ToHashSet();
        _toolChanges = true;
        var done = false;
        try
        {
            change();
            done = true;
        }
        finally
        {
            _toolChanges = false;
            _scene.Sweep();
            _history.End(what, _scene.Objects.Where(o => !o.IsPart && !before.Contains(o.Id)).ToList());
            if (!done) _history.TakeBack();
        }
    }

    private bool RunTool(ToolInUse t) => Let(t, () => ChangeScene(t.Title, t.Tool.Run));

    /// <summary>For the command line: a tool by its class or its title.</summary>
    private bool RunTool(string name)
    {
        if (_tools.FirstOrDefault(t => ShortName(t.Tool.DataTypeName) == name || t.Title == name) is { } tool) return RunTool(tool) && SaveAll();
        Log.Error($"There is no tool called {name}.");
        return false;
    }

    /// <summary>Whether all tools are content with the game that is about to be exported.</summary>
    private bool ToolsLetExport()
    {
        foreach (var t in _tools)
            if (!Let(t, () => ChangeScene(t.Title, t.Tool.BeforeExport))) return false;
        return true;
    }

    private void ToolsBeforeSave()
    {
        // Nothing that a tool does may keep somebody from saving.
        if (_playing is null) foreach (var t in _tools) Let(t, () => ChangeScene(t.Title, t.Tool.BeforeSave));
    }

    // ---- the menu and the windows ----

    private void ToolsMenu()
    {
        // One that only adds to the Inspector or looks after saving has nothing to choose.
        var all = _tools.Where(t => t.Asks || t.Runs).ToList();
        foreach (var t in all)
        {
            var open = _openTools.Contains(t.Tool.DataTypeName);
            if (!ImGui.MenuItem(t.Asks ? t.Title + "..." : t.Title, "", open)) continue;
            if (!t.Asks) _pending = () => RunTool(t);
            else if (!_openTools.Remove(t.Tool.DataTypeName)) _openTools.Add(t.Tool.DataTypeName);
        }
        if (all.Count > 0) ImGui.Separator();
        if (ImGui.MenuItem("New tool...")) Ask("New tool");
        ImGui.SetItemTooltip("A script that works here in the editor: it fills a scene, checks it, or shows something in it");
        if (ImGui.MenuItem("Plugins...")) _showPlugins = true;
        if (ImGui.MenuItem("What are tools?")) ShowHelp("tools");
    }

    private void DrawTools()
    {
        foreach (var t in _tools.Where(t => _openTools.Contains(t.Tool.DataTypeName)).ToList())
        {
            var open = true;
            ImGui.SetNextWindowSize(new Vector2(380 * ImGui.GetStyle().FontScaleDpi, 0), t.Faulted ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowPos(_viewMin + new Vector2(24 + 32 * _tools.IndexOf(t)), ImGuiCond.FirstUseEver);
            if (ImGui.Begin($"{t.Title}###tool {t.Tool.DataTypeName}", ref open, ImGuiWindowFlags.NoCollapse))
            {
                if (t.Faulted) ImGui.TextWrapped("This tool has stopped after an error, which the Console has. Mend its script, and it starts again.");
                else LetEveryFrame(t, () => DrawTool(t));
            }
            ImGui.End();
            if (!open) _openTools.Remove(t.Tool.DataTypeName);
        }
        if (_showPlugins && _project is not null) DrawPlugins();
    }

    private void DrawTool(ToolInUse t)
    {
        if (t.Tool.About is { Length: > 0 } about)
        {
            ImGui.TextWrapped(about);
            ImGui.Spacing();
        }
        ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X * 0.6f);
        _dataEditor!.Changed = false;
        t.Tool.VisitData(_dataEditor);
        if (_dataEditor.Changed) Attempt(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ToolValues(t.Tool))!);
            File.WriteAllText(ToolValues(t.Tool), DataJson.Write(t.Tool, nameOf: _host.Data.NameOf, anyNumber: true));
        });
        t.Tool.Window();
        ImGui.PopItemWidth();
        if (!t.Runs) return;
        ImGui.Spacing();
        ImGui.BeginDisabled(_playing is not null);
        // After this frame: it may change what is being drawn right now.
        if (ImGui.Button(t.Title, new Vector2(-1, 0))) _pending = () => RunTool(t);
        ImGui.EndDisabled();
    }

    private void DrawToolsInScene(ImDrawListPtr draw, Vector2 mouse)
    {
        foreach (var t in OpenTools.ToList()) LetEveryFrame(t, () => t.Tool.Draw(new View(this, draw, mouse)));
    }

    /// <summary>Whether a tool took a click in the scene for itself.</summary>
    private bool ToolsTakeClick(Vector2 mouse)
    {
        var (at, on) = UnderMouse(mouse);
        foreach (var t in OpenTools.ToList())
        {
            var taken = false;
            Let(t, () => ChangeScene(t.Title, () => taken = t.Tool.Click(at, on)));
            if (taken) return true;
        }
        return false;
    }

    private (Vector3 At, SceneObject? On) UnderMouse(Vector2 mouse)
    {
        var picked = Pick(mouse);
        if (!_scene!.Is3D) return (MouseInWorld(mouse), picked);
        var ray = MouseRay(mouse);
        return _scene.Look(ray.Origin, ray.Direction, 1000) is { } seen ? (seen.Point, seen.Object) : (MouseInWorld(mouse), picked);
    }

    private bool ToolsInspect(Behaviour b)
    {
        var changed = false;
        foreach (var t in _tools.Where(t => !t.Faulted).ToList())
        {
            ImGui.PushID(t.Tool.DataTypeName);
            LetEveryFrame(t, () => changed |= t.Tool.Inspect(b));
            ImGui.PopID();
        }
        return changed;
    }

    /// <summary>The editor as tools see it.</summary>
    private sealed class Door(EditorApp app) : IEditor
    {
        public ToolInUse Tool = null!;
        public Scene Scene => app._scene!;
        public IReadOnlyList<SceneObject> Selected => app._scene!.Tree.Select(n => n.Object).Where(o => app._selected.Contains(o.Id)).ToList();
        public string Folder => app._project!.Root;
        public IReadOnlyList<string> Scenes => app._project!.SceneNames;
        public IReadOnlyList<string> Prefabs => app._project!.PrefabNames;
        public Scene ReadScene(string name) => SceneFile.Load(GameProject.ScenePath(app._project!.Scenes, name), app._host);

        public void Select(IEnumerable<SceneObject> objects)
        {
            var ids = objects.Where(o => o.Scene == Scene).Select(o => o.Id).ToList();
            if (!app._toolChanges) app.Select(null);
            app._selected.Clear();
            app._selected.UnionWith(ids);
        }

        public void Change(string what, Action change)
        {
            // The Inspector is in the middle of a step of its own.
            if (app._history.IsOpen && !app._toolChanges)
            {
                app._pending = () => Let(Tool, () => app.ChangeScene(what, change));
                return;
            }
            app.ChangeScene(what, change);
        }
    }

    private sealed class View(EditorApp app, ImDrawListPtr draw, Vector2 mouse) : ISceneView
    {
        public Vector3? Mouse => app._overView ? app.UnderMouse(mouse).At : null;

        public void Line(Vector3 from, Vector3 to, Vector4 color, float thickness = 2) => app.Line3(draw, from, to, ImGui.GetColorU32(color), thickness);

        public void Box(Vector3 middle, Vector3 size, Vector4 color)
        {
            var c = new Vector3[8];
            for (var i = 0; i < 8; i++) c[i] = middle + size * 0.5f * new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
            for (var i = 0; i < 8; i++)
                foreach (var bit in new[] { 1, 2, 4 })
                    if ((i & bit) == 0 && (bit != 4 || app._scene!.Is3D) && ((i & 4) == 0 || app._scene!.Is3D)) Line(c[i], c[i | bit], color);
        }

        public void Text(Vector3 at, string text, Vector4 color)
        {
            if (app.InFront(at)) draw.AddText(app.ToScreen(at), ImGui.GetColorU32(color), text);
        }
    }

    // ---- plugins ----

    private void DrawPlugins()
    {
        ImGui.SetNextWindowSize(new Vector2(560 * ImGui.GetStyle().FontScaleDpi, 0), ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(_viewMin + _viewSize * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
        if (ImGui.Begin("Plugins", ref _showPlugins, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.TextWrapped("A plugin is a folder with scripts, tools, content or prefabs that somebody made for more than one game. Those in this project:");
            ImGui.Spacing();
            if (_project!.Plugins.Count == 0) ImGui.TextDisabled("None yet.");
            foreach (var p in _project.Plugins)
            {
                ImGui.PushID(p.Folder);
                ImGui.SeparatorText(p.Author.Length > 0 ? $"{p.Text}, by {p.Author}" : p.Text);
                if (p.About.Length > 0) ImGui.TextWrapped(p.About);
                if (EngineVersion.Compare(p.Engine, EngineVersion.Number) > 0) ImGui.TextWrapped($"It is made for Rose Engine {p.Engine}, and may not work in this one.");
                if (ImGui.Button("Open folder")) SDL.OpenURL(new Uri(p.Folder).AbsoluteUri);
                ImGui.SameLine();
                ImGui.BeginDisabled(_playing is not null);
                if (ImGui.Button("Remove")) _pending = () => ChangePlugins(() => Log.Info($"{p.Text} is out of the project. It is in {Path.GetRelativePath(_project.Root, _project.RemovePlugin(p))} now."));
                ImGui.SetItemTooltip("Components and content of it that scenes use are then missing there");
                ImGui.EndDisabled();
                ImGui.PopID();
            }
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.BeginDisabled(_playing is not null);
            if (ImGui.Button("Add from a folder...")) ChooseFolder(OfferPlugin);
            ImGui.SetItemTooltip("Or drop the plugin's folder or zip file on this window");
            ImGui.SameLine();
            if (ImGui.Button("New plugin...")) Ask("New plugin");
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("What are plugins?")) ShowHelp("plugins");
        }
        ImGui.End();
    }

    private void OfferPlugin(string path) => Attempt(() =>
    {
        _offered = _project!.LookAtPlugin(path);
        Ask("Add a plugin?");
    });

    private void DrawOffered(float width)
    {
        if (!Modal("Add a plugin?", width)) return;
        if (_offered is { } p)
        {
            ImGui.TextUnformatted(p.Author.Length > 0 ? $"{p.Text}, by {p.Author}" : p.Text);
            if (p.About.Length > 0) ImGui.TextWrapped(p.About);
            ImGui.Spacing();
            if (_project!.Plugins.FirstOrDefault(o => o.Name == p.Name) is { } old) ImGui.TextWrapped($"It takes the place of {old.Text}, which goes to Backups.");
            if (p.HasPrograms) ImGui.TextWrapped("It has scripts, which are programs: they can do on this computer whatever you can. Add it only if you trust who made it.");
            if (Buttons("Add", true, false))
            {
                ImGui.CloseCurrentPopup();
                _pending = () => ChangePlugins(() => { _project.AddPlugin(p); Log.Info($"Added {p.Text}."); });
            }
        }
        ImGui.EndPopup();
    }

    /// <summary>Plugins come and go with what scenes are made of, so the whole project is built again.</summary>
    private void ChangePlugins(Action change)
    {
        if (!Attempt(change)) return;
        _host.Prefabs.More = _project!.PrefabFolders.Skip(1).ToList();
        StartBuild();
    }
}
