using Hexa.NET.ImGui;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>
/// Changes that are not saved yet are written beside the project now and then, and before the game plays: a script that never ends, or a
/// crash, doesn't take them along. The next time the project opens, the editor offers them.
/// </summary>
internal sealed partial class EditorApp
{
    private const int KeepEvery = 20_000;

    private sealed record Found(string Path, string Name, bool IsPrefab, DateTime At);

    private static readonly object Nothing = new();
    private object? _kept = Nothing;
    private long _keptAt;
    private Found? _found;

    private string UnsavedPath(string name, bool isPrefab) =>
        Path.Combine(_project!.Unsaved, isPrefab ? "Prefabs" : "Scenes", name + (isPrefab ? Prefabs.Extension : SceneFile.Extension));

    private void KeepUnsavedNowAndThen()
    {
        if (Environment.TickCount64 - _keptAt > KeepEvery && _playing is null && !_history.IsOpen) KeepUnsaved();
    }

    /// <summary>Write the open scene beside the project if it has changes that are not saved, and take that away again if it has none.</summary>
    internal void KeepUnsaved()
    {
        if (_project is null || _scene is null || _found is not null) return;
        _keptAt = Environment.TickCount64;
        var path = UnsavedPath(_scene.Name, _isPrefab);
        try
        {
            if (!_history.Unsaved)
            {
                _kept = Nothing;
                File.Delete(path);
                return;
            }
            if (ReferenceEquals(_kept, _history.Now)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", SceneFile.Write(_scene));
            File.Move(path + ".tmp", path, overwrite: true);
            _kept = _history.Now;
        }
        catch (DirectoryNotFoundException) { } // nothing was ever kept
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Unsaved changes can't be kept safe: {ex.Message}"); }
    }

    /// <summary>Look for what the last time left behind. Only one scene is open at a time, so there is one at most.</summary>
    private void FindUnsaved(EditorProject project)
    {
        (_found, _kept) = (null, Nothing);
        if (Unattended || !Directory.Exists(project.Unsaved)) return;
        _found = Directory.EnumerateFiles(project.Unsaved, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is SceneFile.Extension or Prefabs.Extension)
            .Select(f => new Found(f, Path.GetFileNameWithoutExtension(f), Path.GetExtension(f) == Prefabs.Extension, File.GetLastWriteTime(f)))
            .OrderByDescending(f => f.At).FirstOrDefault();
    }

    private void DrawFound(float width)
    {
        const string Title = "Bring back your changes?";
        // Every time until it is answered: the panels that appear when a project opens close it.
        if (_found is not null && !ImGui.IsPopupOpen(Title)) ImGui.OpenPopup(Title);
        if (!Modal(Title, width)) return;
        if (_found is not { } found) ImGui.CloseCurrentPopup();
        else
        {
            ImGui.TextWrapped($"Rose Editor ended before the changes to {found.Name} were saved. They are as they were on {found.At:g}.");
            ImGui.Spacing();
            if (Ui.Primary("Bring them back"))
            {
                ImGui.CloseCurrentPopup();
                _pending = () => Attempt(() => BringBack(found));
            }
            ImGui.SameLine();
            if (Ui.Danger("Go on without them"))
            {
                ImGui.CloseCurrentPopup();
                Attempt(() => File.Delete(found.Path));
                _found = null;
            }
        }
        ImGui.EndPopup();
    }

    private void BringBack(Found found)
    {
        var text = File.ReadAllText(found.Path);
        // It may be a scene that is gone since.
        var file = found.IsPrefab ? _project!.PrefabFile(found.Name) : GameProject.ScenePath(_project!.Scenes, found.Name);
        if (File.Exists(file)) Open(file, found.IsPrefab);
        var scene = SceneFile.Read(text, _host, found.Name);
        (_scene, _isPrefab, _found) = (scene, found.IsPrefab, null);
        _selected.Clear();
        _history.Clear();
        _history.MarkChanged();
        _kept = Nothing;
        ResetEditCamera();
        Log.Info($"The changes to {found.Name} are back. Save to keep them.");
    }
}
