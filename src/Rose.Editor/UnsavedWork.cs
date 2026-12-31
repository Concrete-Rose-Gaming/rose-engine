namespace Rose.Editor;

/// <summary>Something as it is now, that is not in its own file yet.</summary>
/// <param name="File">Where it is kept, below the folder of its kind. Always the same one for the same thing.</param>
/// <param name="Stamp">Another one after every change, so that what has not changed isn't written again.</param>
/// <param name="Text">What to write. Only asked for if it has changed.</param>
internal sealed record Unkept(string File, object? Stamp, Func<string> Text);

/// <summary>Something a crash took by surprise.</summary>
/// <param name="Path">The file with the changes.</param>
/// <param name="File">As in <see cref="Unkept"/>.</param>
internal sealed record Found(string Path, string File, DateTime At);

/// <summary>One kind of work that can be lost: the open scene, code, materials. Whoever adds another kind has nothing else to change.</summary>
internal interface IUnsavedWork
{
    /// <summary>The folder that this kind is kept in, beside the project.</summary>
    string Folder { get; }
    bool Unsaved { get; }
    /// <summary>It can be changed while the game is played, and the game doesn't change it.</summary>
    bool GoesOnWhilePlaying => false;
    void Save();
    /// <summary>Back to how it was saved.</summary>
    void Discard();
    IEnumerable<Unkept> Changes();
    /// <summary>What to call it, to a person.</summary>
    string NameOf(Found found);
    /// <summary>Make the changes again. They are still not saved then.</summary>
    void BringBack(Found found);
}

/// <summary>
/// Changes that are not saved yet are written beside the project now and then, and before the game plays: a script that never ends, or a
/// crash, doesn't take them along. The next time the project opens, the editor offers them.
/// </summary>
internal sealed class UnsavedKeeper(string folder, IReadOnlyList<IUnsavedWork> works)
{
    /// <summary>What is kept there now, and the stamp it had. Null for one that must be written again.</summary>
    private readonly Dictionary<string, object?> _kept = new(StringComparer.Ordinal);
    private readonly List<(IUnsavedWork Work, Found Found)> _found = new();
    private static readonly object Unknown = new();

    /// <summary>From the last time, and not answered yet. Until then nothing new is kept, or it could take the place of these.</summary>
    public IEnumerable<string> Found => _found.Select(f => f.Work.NameOf(f.Found));
    public DateTime FoundAt => _found.Count == 0 ? default : _found.Max(f => f.Found.At);

    /// <summary>Write what has changed since the last time, and take away what is saved by now.</summary>
    public void Keep(bool playing = false)
    {
        if (_found.Count > 0) return;
        foreach (var work in works)
        {
            var mine = Path.Combine(folder, work.Folder) + Path.DirectorySeparatorChar;
            var still = new HashSet<string>(StringComparer.Ordinal);
            foreach (var change in work.Unsaved ? work.Changes() : [])
            {
                var path = mine + change.File;
                still.Add(path);
                if (playing && !work.GoesOnWhilePlaying) continue;
                if (_kept.TryGetValue(path, out var stamp) && Equals(stamp, change.Stamp)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllText(path, change.Text());
                _kept[path] = change.Stamp;
            }
            foreach (var path in _kept.Keys.Where(p => p.StartsWith(mine, StringComparison.Ordinal) && !still.Contains(p)).ToList())
            {
                if (File.Exists(path)) File.Delete(path);
                _kept.Remove(path);
            }
        }
    }

    /// <summary>Look for what the last time left behind.</summary>
    public void Look()
    {
        _found.Clear();
        foreach (var work in works)
        {
            var mine = Path.Combine(folder, work.Folder);
            if (!Directory.Exists(mine)) continue;
            foreach (var path in Directory.EnumerateFiles(mine, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) != ".new").Order(StringComparer.Ordinal))
                _found.Add((work, new Found(path, Path.GetRelativePath(mine, path), File.GetLastWriteTime(path))));
        }
    }

    /// <summary>Make all changes again. What can't be is still found, and said by <paramref name="attempt"/>.</summary>
    public void BringBack(Func<Action, bool> attempt)
    {
        foreach (var f in _found.ToList())
        {
            if (!attempt(() => f.Work.BringBack(f.Found))) continue;
            _found.Remove(f);
            _kept[f.Found.Path] = Unknown;
        }
    }

    public void Forget()
    {
        foreach (var f in _found.ToList())
        {
            File.Delete(f.Found.Path);
            _found.Remove(f);
        }
    }
}
