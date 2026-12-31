namespace Rose.Editor;

/// <summary>Builds a project beside the editor, one build at a time, and notices when its files change.</summary>
internal sealed class ProjectBuilds : IDisposable
{
    /// <summary>A program that saves a file often does it in several steps, and several files at once.</summary>
    private const int Settle = 400;
    private static readonly string[] Sources = ["Prefabs", "Content", "Scripts", "Tools", "Plugins"];

    private Task<ProjectBuild>? _building;
    private bool _again;
    private FileSystemWatcher? _watcher;
    private long _changed, _prefabSaved;

    public bool Busy => _building is not null;
    public bool Watching => _watcher is not null;
    /// <summary>There are changes that no build has seen.</summary>
    public bool Outdated => Interlocked.Read(ref _changed) != 0;
    /// <summary>There are, and nothing has come after them for a moment.</summary>
    public bool Due => Interlocked.Read(ref _changed) is var at and > 0 && Environment.TickCount64 - at > Settle;

    /// <summary>For changes that the editor makes itself, because hearing of them from the system can take a while.</summary>
    public void Touch() => Interlocked.Exchange(ref _changed, Environment.TickCount64);
    /// <summary>A build that begins now sees all there is.</summary>
    public void Seen() => Interlocked.Exchange(ref _changed, 0);
    /// <summary>The editor saves a prefab itself, and has it already.</summary>
    public void PrefabSaved() => Interlocked.Exchange(ref _prefabSaved, Environment.TickCount64);

    /// <summary>Begin a build, or another one after the one that is under way.</summary>
    public void Start(EditorProject project)
    {
        if (_building is not null) _again = true;
        else _building = Task.Run(project.Build);
    }

    /// <summary>The build that has finished, once. <paramref name="again"/> if another one was asked for meanwhile.</summary>
    public Task<ProjectBuild>? Take(out bool again)
    {
        again = false;
        if (_building is not { IsCompleted: true } done) return null;
        (_building, again, _again) = (null, _again, false);
        return done;
    }

    /// <summary>Until a build that is under way has finished, well or not. Whoever takes it hears what went wrong.</summary>
    public void Wait()
    {
        try { _building?.Wait(); }
        catch (AggregateException) { }
    }

    /// <summary>Let a build that is under way finish, and ignore it: another one takes its place.</summary>
    public void Drop()
    {
        Wait();
        (_building, _again) = (null, false);
    }

    public void Watch(EditorProject project)
    {
        Unwatch();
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
            // Our own output changes too: only the sources matter.
            var folder = Path.GetRelativePath(project.Root, e.FullPath).Split(Path.DirectorySeparatorChar)[0];
            if (folder == "Prefabs" && Environment.TickCount64 - Interlocked.Read(ref _prefabSaved) < 1000) return;
            if (Sources.Contains(folder)) Touch();
        }
    }

    public void Unwatch()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    public void Dispose() => Unwatch();
}
