using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Gpu;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>
/// The editor: a game to the engine (it draws the scene) and an overlay over it (the panels around the scene). This part
/// opens, builds, plays and saves; the panels and the scene view are in the other parts.
/// </summary>
internal sealed partial class EditorApp(StartOptions start, string? news = null) : IGame, IOverlay
{
    private GameContext _context = null!;
    /// <summary>Said once a project is open, when the Console has begun.</summary>
    private string? _news = news;
    private ImGuiBackend _ui = null!;
    private SceneHost _host = null!;
    private Previews _previews = null!;
    private readonly ScriptHost _scripts = new();
    private History _history = null!;
    private EditorProject? _project;
    private Scene? _scene;
    private ScenePlayer? _playing;
    private bool _paused, _step;
    private DataEditor? _dataEditor;
    private readonly HashSet<int> _selected = new();

    private Task<ProjectBuild>? _building;
    private bool _buildAgain;
    private FileSystemWatcher? _watcher;
    private long _filesChanged;
    private IReadOnlyList<ScriptProblem> _problems = [], _shaderProblems = [];
    private Task<string>? _exporting;
    private readonly Settings _settings = Settings.Load();

    private ConsolePanel _console = null!;
    private readonly Toasts _toasts = new();

    /// <summary>1 when something asked for on the command line did not work.</summary>
    public int ExitCode { get; private set; }

    /// <summary>A test counts frames, so nothing may depend on how long a build takes.</summary>
    private bool Unattended => _context.Options.MaxFrames > 0;

    private static string AppFolder => EngineOptions.ShippedContentDirectory("Editor");

    // ---- IGame ----

    public void Init(GameContext context)
    {
        _context = context;
        context.EscapeQuits = false;
        context.ConfirmQuit = () =>
        {
            if (!UnsavedWork) return true;
            AskToSave(context.Quit);
            return false;
        };
        _console = new ConsolePanel(EditNamed);
        Log.Sink = (level, text) =>
        {
            (level >= LogLevel.Warn ? Console.Error : Console.Out).WriteLine(text);
            _console.Add(level, text);
            if (level == LogLevel.Error) _showConsole = true;
        };
        _host = new SceneHost(context) { Quit = () => _stopping = true, ShowsDebug = true };
        _history = new History(() => _scene!, Log.Warn, RestoreData);
        _previews = new Previews(_host);
        _ui = new ImGuiBackend(context.Renderer.Device, context.Window.Handle, context.Assets, context.Renderer.TargetFormats);
        SetUpLook();
        context.AddOverlay(this);
        if (!Unattended) SDL.MaximizeWindow(context.Window.Handle);

        if (start.Project is not { } folder) return;
        if (start.Template is { } template) Attempt(() => OpenProject(EditorProject.Create(folder, Path.GetFileName(Path.GetFullPath(folder)), Path.Combine(AppFolder, "Templates", template))));
        else Attempt(() => OpenProject(EditorProject.Open(folder)));
        if (_project is null || (Unattended && _lastBuild is not { Succeeded: true })) ExitCode = 1;
        if (_project is not null && start.Tool is { } tool && !RunTool(tool)) ExitCode = 1;
        if (_project is not null && (start.Export ?? start.ExportServer) is not null && !ToolsLetExport()) (start, ExitCode) = (start with { Export = null, ExportServer = null }, 1);
        if (_project is not null && start.Export is { } output && !Attempt(() => Log.Info("Exported " + _project.Exporter.Export(output, PlayerFolder, AppFolder)))) ExitCode = 1;
        if (_project is not null && start.ExportServer is { } serverOutput && !Attempt(() => Log.Info("Exported " + _project.Exporter.ExportServer(serverOutput, start.ServerFor is { } system ? Path.Combine(ServersFolder, system) : PlayerFolder)))) ExitCode = 1;
        if (start.Play) Play();
    }

    public void FixedUpdate(in Time time)
    {
        BeginFrameCost();
        var step = time.Fixed;
        if (_playing is { } playing && (!_paused || _step)) Clock(ref _updating, () => playing.FixedUpdate(step));
    }

    public void Update(in Time time)
    {
        BeginFrameCost();
        // A step is one frame: too short to be a sound.
        _context.Audio.Paused = _playing is not null && _paused;
        if (_paused) _context.Input.HoldsMouse = false;
        if (_playing is not null && (!_paused || _step))
        {
            var (playing, delta) = (_playing, _step ? 1f / 60f : time.Delta);
            Clock(ref _updating, () => playing.Update(delta));
            _step = false;
            if (_stopping) Stop();
        }
        TakeBuild();
        KeepUnsavedNowAndThen();
        if (Interlocked.Read(ref _filesChanged) is var changed and > 0 && Environment.TickCount64 - changed > 400 && _playing is null && !_history.IsOpen)
        {
            Interlocked.Exchange(ref _filesChanged, 0);
            StartBuild();
        }
        if (_exporting is { IsCompleted: true } export)
        {
            _exporting = null;
            if (export.IsCompletedSuccessfully)
            {
                Log.Info("Exported " + export.Result);
                _toasts.Done("Exported");
                SDL.OpenURL(new Uri(Path.GetDirectoryName(export.Result)!).AbsoluteUri);
            }
            else
            {
                _toasts.Failed("Not exported. The Console says why.");
                Log.Error("Not exported: " + export.Exception!.InnerException!.Message);
            }
        }
    }

    public void Render(in Time time, Render.Renderer renderer)
    {
        _previews.Make(renderer);
        if (_playing is { } playing) Clock(ref _drawing, playing.Draw);
        else if (_showCode) renderer.ClearColor = Theme.Window; // the code covers the scene
        else if (_scene is not null)
        {
            _looked = _scene.Is3D && Selection.LastOrDefault() is { } s && s.Get<GameCamera>() is { } camera ? camera : null;
            // For its proportions the project's window counts, not the panel. Drawn at twice its size on the screen, it is sharp on any.
            var size = _looked?.ShowsOn == CameraShowsOn.Pictures ? new Vector2(_looked.Pixels.Width, _looked.Pixels.Height)
                : new Vector2(_project!.Info.Width * (_looked?.Part.Z ?? 1), _project.Info.Height * (_looked?.Part.W ?? 1));
            size *= 480 / MathF.Max(1, MathF.Max(size.X, size.Y));
            DrawPosed(() => _host.Views.Make(_scene, parts: false, editing: true, CannotDraw, _looked, ((int)MathF.Max(16, size.X), (int)MathF.Max(16, size.Y))));
            PlaceEditCamera(renderer);
            renderer.Effects = null;
            // A menu shows while it, or something in it, is selected.
            var shown = Selection.LastOrDefault(o => o.Get<Menu>() is not null || o.Get<ScreenItem>() is not null);
            _scene.Menus.Preview = shown?.Get<Menu>() ?? shown?.Get<ScreenItem>()?.Menu;
            _scene.Menus.Hidden = !_showScreen;
            RunSelectedParticles(time.Delta);
            DrawPosed(() => _scene.Draw(editing: true, CannotDraw));
        }
        else renderer.ClearColor = Theme.Window;
    }

    /// <summary>The selected camera, whose picture shows in the corner of a 3D scene.</summary>
    private GameCamera? _looked;

    private readonly HashSet<Particles> _running = new();

    /// <summary>What lets particles out shows them while it is selected, and has none otherwise.</summary>
    private void RunSelectedParticles(float seconds)
    {
        var selected = Selection.Where(o => o.ActiveInScene).SelectMany(o => o.Behaviours.OfType<Particles>()).ToList();
        foreach (var p in _running)
            if (!selected.Contains(p)) p.Restart();
        _running.Clear();
        foreach (var p in selected)
        {
            _running.Add(p);
            // A bang comes again and again, or there would be nothing to see after the first.
            if (p.Count == 0 && p.Rate <= 0) p.Restart();
            p.Run(MathF.Min(seconds, 0.1f));
        }
    }

    private static void CannotDraw(Behaviour b, Exception ex) => Log.Error($"{b.DataTypeName} on '{b.Object.Name}' cannot be drawn: {ex.Message}");

    public void Shutdown()
    {
        // After a crash it has changes. Otherwise somebody has said what to do with them, and there are none.
        KeepUnsaved();
        Log.Sink = null;
        _watcher?.Dispose();
        _trial?.Dispose();
        _previews.Dispose();
        _host.Dispose();
        _settings.Save();
    }

    // ---- IOverlay ----

    public bool OnEvent(in SDL.Event e)
    {
        if ((SDL.EventType)e.Type == SDL.EventType.DropFile && e.Drop.Data != 0 && System.Runtime.InteropServices.Marshal.PtrToStringUTF8(e.Drop.Data) is { } file)
        {
            Dropped(file);
            return true;
        }
        // The backend is given a key's release even when the game has the keyboard, so nothing sticks.
        return _ui.ProcessEvent(in e) || _playing is null || _paused; // a click on a paused game is not for the game
    }

    public void Frame(in Time time)
    {
        var since = System.Diagnostics.Stopwatch.GetTimestamp();
        // While the game has the mouse, it is not over any panel.
        if (_context.Input.HoldsMouse) _ui.IO.ConfigFlags |= ImGuiConfigFlags.NoMouse;
        else _ui.IO.ConfigFlags &= ~ImGuiConfigFlags.NoMouse;
        _ui.NewFrame(time.Delta);
        Shortcuts();
        Pose();
        DrawLayout();
        _ui.EndFrame();
        _panels = System.Diagnostics.Stopwatch.GetTimestamp() - since;
        _frameOver = true;
    }

    public bool WantsTextInput => _ui.WantsTextInput;
    public void Upload(StagingUploader uploader) => _ui.Upload(uploader);
    public void Draw(nint commandBuffer, nint renderPass, SDL.GPUTextureFormat format, uint width, uint height) => _ui.Draw(commandBuffer, renderPass, format, width, height);
    public void Dispose() => _ui.Dispose();

    // ---- projects ----

    private bool UnsavedWork => _project is not null && (_history.Unsaved || Code.Unsaved || _unsavedData.Count > 0);

    /// <summary>Do something that reads or writes files, and put what went wrong in the console instead of ending the program.</summary>
    private bool Attempt(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            // Those that say what to do about it speak for themselves. For any other, somebody has to be able to find it.
            var expected = ex is IOException or InvalidDataException or UnauthorizedAccessException or DataException or ArgumentException or NotSupportedException;
            Log.Error(expected ? ex.Message : $"Something went wrong, and was not done: {ex}");
            _message = ex.Message;
            return false;
        }
    }

    /// <summary>Until a build that is under way has finished, well or not. <see cref="TakeBuild"/> says what went wrong.</summary>
    private void WaitForBuild()
    {
        try { _building?.Wait(); }
        catch (AggregateException) { }
    }

    /// <summary>Let a build that is under way finish, and ignore it: another one takes its place.</summary>
    private void DropBuild()
    {
        WaitForBuild();
        _building = null;
    }

    private static string PlayerFolder => Path.Combine(AppFolder, "Player");
    /// <summary>The player program for other systems, which a server may run on.</summary>
    private static string ServersFolder => Path.Combine(AppFolder, "Servers");

    private void OpenProject(EditorProject project)
    {
        // A build of the last project may still be writing: let it finish, and ignore it.
        DropBuild();
        Stop();
        StopAsking();
        _watcher?.Dispose();
        _watcher = null;
        _project = project;
        (_scene, _isPrefab) = (null, false);
        _host.Prefabs.Folder = project.Prefabs;
        _host.Prefabs.More = project.PrefabFolders.Skip(1).ToList();
        _host.Prefabs.Forget();
        (_openTools, _showPlugins) = (new(StringComparer.Ordinal), false);
        _host.Saves.Folder = project.Saves;
        _host.Controls.Define(project.Info.Controls);
        Code.CloseAll();
        (_showCode, _backToCode) = (false, false);
        _unsavedData.Clear();
        (_selectedData, _selectedAsset) = (null, null);
        _settings.Opened(project.Root);
        _console.Clear();
        foreach (var note in new[] { _news, project.Note }) if (note is not null) Log.Info(note);
        _news = null;
        ApplyBuild(project.Build());
        // One broken scene must not keep the others shut.
        var scenes = project.SceneNames.OrderByDescending(n => n == project.Info.StartScene).ToList();
        if (scenes.Count == 0) NewScene("main", is3D: false);
        else if (!scenes.Any(n => Attempt(() => OpenScene(n)))) Log.Error("None of the project's scenes can be read. The messages above say why.");
        FindUnsaved(project);
        Watch(project);
        _context.Window.Title = $"{project.Info.Name} - Rose Editor";
    }

    private void Watch(EditorProject project)
    {
        try
        {
            _watcher = new FileSystemWatcher(project.Root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            _watcher.Changed += Changed;
            _watcher.Created += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += Changed;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException) { Log.Warn($"Changes to files will not be noticed by themselves; use Project > Build. ({ex.Message})"); }

        void Changed(object sender, FileSystemEventArgs e)
        {
            var under = Path.GetRelativePath(project.Root, e.FullPath);
            // Our own output changes too: only the sources matter.
            if (under.StartsWith("Prefabs" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Environment.TickCount64 - Interlocked.Read(ref _prefabSaved) < 1000) return;
            if (new[] { "Prefabs", "Content", "Scripts", "Tools", "Plugins" }.Contains(under.Split(Path.DirectorySeparatorChar)[0]))
                Interlocked.Exchange(ref _filesChanged, Environment.TickCount64);
        }
    }

    private void StartBuild()
    {
        if (_project is not { } project) return;
        if (Unattended) { ApplyBuild(project.Build()); return; }
        if (_building is not null) { _buildAgain = true; return; }
        _building = Task.Run(project.Build);
    }

    private void TakeBuild()
    {
        // The scene cannot be swapped under a drag or a running game.
        if (_building is not { IsCompleted: true } done || _playing is not null || _history.IsOpen) return;
        _building = null;
        if (done.IsFaulted) Log.Error("The build failed: " + done.Exception!.InnerException!.Message);
        else Attempt(() => ApplyBuild(done.Result));
        if (!_buildAgain) return;
        _buildAgain = false;
        StartBuild();
    }

    private ProjectBuild? _lastBuild;

    /// <summary>
    /// Switch to newly built content and scripts. The scene is written out with the old classes and read back with the
    /// new ones; scripts that do not compile leave the last ones that did in use.
    /// </summary>
    private void ApplyBuild(ProjectBuild build)
    {
        _lastBuild = build;
        foreach (var e in build.ContentErrors) Log.Error(e);
        foreach (var p in build.ScriptProblems) Log.Error(p.ToString());
        foreach (var p in build.ToolProblems) Log.Error(p.ToString());
        (_problems, _toolProblems) = (build.ScriptProblems, build.ToolProblems);
        _shaderProblems = _project!.ShaderProblems(build.ContentErrors);
        var name = _scene?.Name;
        var text = _scene is null ? null : SceneFile.Write(_scene);
        var data = _unsavedData.Select(id => (Id: id, Json: _host.Data.ToJson(_host.Data.Load(id)))).ToList();
        if (build.ScriptProblems.Count == 0) _scripts.Load(build.Scripts, build.Tools);
        _context.Assets.Mount(_project!.Built);
        _previews.Forget();
        _dataEditor = new DataEditor(_host.Data, a => _selectedData = a.Id);
        _unsavedData.Clear();
        foreach (var (id, json) in data) RestoreData(id, json);
        _host.Prefabs.More = _project.PrefabFolders.Skip(1).ToList();
        _host.Prefabs.Forget(); // what they hold is made of the old classes
        if (text is not null) _scene = SceneFile.Read(text, _host, name!);
        FindTools();
        if (build.Succeeded && text is not null) Log.Info("Content and scripts are up to date.");
        // A material that was just made is there now: show it.
        if (_madeData is { } made && _host.Assets.Manifest.Entries.FirstOrDefault(e => e.Name == made && e.Kind == AssetKind.Data) is { } entry)
        {
            Select(null);
            (_selectedData, _madeData) = (entry.Id, null);
        }
    }

    /// <summary>Put edits that were not saved yet back into a data asset after a build read it from disk again.</summary>
    private void RestoreData(AssetId id, string json)
    {
        if (!_host.Data.Contains(id)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            DataJson.Read(_host.Data.Load(id), doc.RootElement, (other, _) => _host.Data.Contains(other) ? _host.Data.Load(other) : null);
            _unsavedData.Add(id);
            _previews.Changed(id.ToString());
        }
        catch (DataException ex) { Log.Warn(ex.Message); }
    }

    // ---- scenes ----

    /// <summary>What is open is a prefab and not a scene.</summary>
    private bool _isPrefab;
    private long _prefabSaved;

    private void OpenScene(string name) => Open(GameProject.ScenePath(_project!.Scenes, name), isPrefab: false);
    private void OpenPrefab(string name) => Open(_project!.PrefabFile(name), isPrefab: true);

    private void Open(string path, bool isPrefab)
    {
        _host.Prefabs.Forget();
        var scene = SceneFile.Load(path, _host);
        Stop();
        (_scene, _isPrefab) = (scene, isPrefab);
        _selected.Clear();
        _history.Clear();
        ResetEditCamera();
    }

    private void NewScene(string name, bool is3D)
    {
        if (EditorProject.SafeName(name) != name) throw new InvalidDataException($"'{name}' cannot be a file name");
        var path = Path.Combine(_project!.Scenes, name + SceneFile.Extension);
        if (File.Exists(path)) throw new IOException($"there is already a scene called {name}");
        var scene = new Scene(_host) { Name = name, Is3D = is3D };
        var camera = scene.Add("Camera");
        camera.Add<GameCamera>();
        if (is3D) (camera.Position, camera.Rotation, scene.Background) = (new Vector3(0, 4, -9), new Vector3(20, 0, 0), new Vector3(0.62f, 0.75f, 0.88f));
        AtomicFile.WriteAllText(path, SceneFile.Write(scene));
        OpenScene(name);
    }

    /// <summary>Save the scene, open scripts and changed data: everything there is to lose.</summary>
    private bool SaveAll()
    {
        if (_project is null || _scene is null) return true;
        ToolsBeforeSave();
        var saved = Attempt(() =>
        {
            var path = _isPrefab ? _project.PrefabFile(_scene.Name) : Path.Combine(_project.Scenes, _scene.Name + SceneFile.Extension);
            if (_isPrefab) TidyPrefab();
            AtomicFile.WriteAllText(path, SceneFile.Write(_scene));
            _history.MarkSaved();
            _previews.Changed(path);
            if (_isPrefab)
            {
                Interlocked.Exchange(ref _prefabSaved, Environment.TickCount64);
                _host.Prefabs.Forget();
            }
            KeepUnsaved();
            foreach (var d in Code.Documents.Where(d => d.Unsaved)) d.Save();
            foreach (var id in _unsavedData.ToList())
            {
                _host.Data.Save(_host.Data.Load(id));
                _unsavedData.Remove(id);
            }
        });
        if (saved) _toasts.Done("Saved");
        else _toasts.Failed("Not saved. The Console says why.");
        return saved;
    }

    /// <summary>A prefab is one object: what was added beside it is hung on it.</summary>
    private void TidyPrefab()
    {
        var strays = _scene!.Tree.Where(n => n.Depth == 0).Select(n => n.Object).ToList();
        if (strays.Count == 0) throw new InvalidDataException("A prefab needs an object in it. Undo the last change to get it back.");
        if (strays.Count == 1) return;
        Hang(strays.Skip(1), strays[0]);
        Log.Info($"A prefab is one object and what hangs on it, so {string.Join(", ", strays.Skip(1).Select(o => o.Name))} now hangs on {strays[0].Name}.");
    }

    /// <summary>Make a prefab of an object and what hangs on it, and a use of the prefab of the object.</summary>
    private void MakePrefab(SceneObject o) => Attempt(() =>
    {
        CommitInspector();
        var name = EditorProject.SafeName(o.Name).Replace("..", "_");
        var wanted = name;
        for (var n = 2; File.Exists(Path.Combine(_project!.Prefabs, name + Prefabs.Extension)); n++) name = $"{wanted} {n}";
        Interlocked.Exchange(ref _prefabSaved, Environment.TickCount64);
        AtomicFile.WriteAllText(Path.Combine(_project.Prefabs, name + Prefabs.Extension), SceneFile.WritePrefab(o));
        _host.Prefabs.Forget();
        var all = WithHanging([o]);
        _history.Do($"Make prefab {name}", all, () =>
        {
            foreach (var d in all.Where(d => d != o)) _scene!.RemoveNow(d);
            foreach (var b in o.Behaviours.ToArray()) o.Remove(b);
            o.Prefab = name;
            _scene!.Fill(o, Log.Warn);
        });
        Log.Info($"Made the prefab {name}. Drag it from Content into a scene to use it again.");
    });

    private void Unlink(SceneObject o)
    {
        CommitInspector();
        _history.Do($"Unlink {o.Name}", [o], () => _scene!.Unlink(o));
        if (o.Prefab is not null) Log.Error($"The prefab {o.Prefab} cannot be read, so {o.Name} stays a use of it.");
    }

    // ---- playing ----

    private void Play()
    {
        if (_scene is null || _project is null || _playing is not null) return;
        CommitInspector();
        KeepUnsaved();
        // Play what the files say now, not what the last build saw.
        foreach (var d in Code.Documents.Where(d => d.Unsaved))
        {
            if (!Attempt(d.Save)) return;
            // Not left to the watcher, which can be late: then the scripts of before would be played.
            Interlocked.Exchange(ref _filesChanged, Environment.TickCount64);
        }
        // Other players' windows read files as well.
        if (_players > 1 && _unsavedData.Count > 0)
        {
            if (!SaveAll()) return;
            Interlocked.Exchange(ref _filesChanged, Environment.TickCount64);
        }
        if (_building is not null || _filesChanged != 0 || _lastBuild is not { Succeeded: true })
        {
            DropBuild();
            _buildAgain = false;
            Interlocked.Exchange(ref _filesChanged, 0);
            if (!Attempt(() => ApplyBuild(_project.Build()))) return;
        }
        if (_problems.Count > 0)
        {
            Log.Error("Fix the script errors above to play.");
            if (Unattended) ExitCode = 1;
            return;
        }
        StopAsking();
        _backToCode = _showCode;
        ShowCode(false);
        // The game changes a copy; stopping goes back to the scene as it was.
        _context.Audio.StopAll(); // a sound being tried out
        var current = SceneFile.Write(_scene);
        var name = _scene.Name;
        _playing = new ScenePlayer(SceneFile.Read(current, _host, name), n => n == name
            ? SceneFile.Read(current, _host, name)
            : SceneFile.Load(GameProject.ScenePath(_project.Scenes, n), _host), text =>
        {
            Log.Error(text);
            if (Unattended) ExitCode = 1;
        });
        _trial = new Trial(_project, _scripts.Assembly, _lastBuild!.Scripts, _host, PlayerFolder, AppFolder, _isPrefab ? null : (name, current));
        _host.Connection = _trial.Connection;
        if (_players > 1) _trial.Begin(_players, FirstOnline(), _context.Window.Handle);
        (_paused, _stopping) = (false, false);
        (_frame, _chosenFrame, _measured) = (null, null, 0);
        _frames.Clear();
        _context.Input.ReleaseAll();
        ImGui.SetWindowFocus((string?)null!);
    }

    /// <summary>How many try the game out. The editor's own is one of them.</summary>
    private int _players = start.Players;
    private Trial? _trial;

    /// <summary>Everybody plays the open scene if players can start in it, and otherwise what a server begins with.</summary>
    private string? FirstOnline() => !_isPrefab && _scene!.Objects.Any(o => o.Get<PlayerStart>() is not null) ? _scene.Name : null;

    private void Stop()
    {
        if (_playing is null) return;
        _playing.Stop();
        _playing = null;
        _host.Connection = null;
        _trial?.Dispose();
        _trial = null;
        (_paused, _step) = (false, false);
        if (_backToCode) ShowCode(true);
        _backToCode = false;
        _context.Input.ReleaseAll();
    }

    private void Export(string folder) => Export(p => p.Export(folder, PlayerFolder, AppFolder));
    private void ExportServer(string folder, string playerFolder) => Export(p => p.ExportServer(folder, playerFolder));

    private void Export(Func<GameExporter, string> export)
    {
        if (_project is not { } project || _exporting is not null || !ToolsLetExport() || !SaveAll()) return;
        WaitForBuild();
        Log.Info("Exporting...");
        _exporting = Task.Run(() => export(project.Exporter));
    }

    private void Dropped(string file)
    {
        if (_project is null)
        {
            if (Directory.Exists(file) || Path.GetFileName(file) == GameProject.FileName) Attempt(() => OpenProject(EditorProject.Open(file)));
            return;
        }
        var isPlugin = Directory.Exists(file) ? File.Exists(Path.Combine(file, Plugin.FileName)) : Path.GetFileName(file) == Plugin.FileName || Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        if (isPlugin && _playing is null) { OfferPlugin(file); return; }
        if (File.Exists(file)) Attempt(() => Log.Info($"Added {Path.GetFileName(_project.Import(file))} to Content."));
        else Log.Warn("Drop files, not folders. To add a folder, copy it into the project's Content folder.");
        if (_watcher is null) StartBuild();
    }
}

/// <summary>What the editor remembers between runs: the projects opened lately.</summary>
internal sealed class Settings
{
    private static string? File => SDL.GetPrefPath("ConcreteRose", "RoseEditor") is { Length: > 0 } folder ? Path.Combine(folder, "recent.txt") : null;

    public List<string> Recent { get; } = new();

    public static Settings Load()
    {
        var s = new Settings();
        try { if (File is { } f && System.IO.File.Exists(f)) s.Recent.AddRange(System.IO.File.ReadAllLines(f).Where(l => l.Length > 0).Take(10)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return s;
    }

    public void Opened(string folder)
    {
        Recent.Remove(folder);
        Recent.Insert(0, folder);
        if (Recent.Count > 10) Recent.RemoveAt(10);
        Save();
    }

    public void Save()
    {
        try { if (File is { } f) System.IO.File.WriteAllLines(f, Recent); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
