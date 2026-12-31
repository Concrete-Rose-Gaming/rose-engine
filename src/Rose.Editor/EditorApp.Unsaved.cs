using Hexa.NET.ImGui;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>What there is to lose, and how each kind of it is saved, thrown away and brought back.</summary>
internal sealed partial class EditorApp
{
    private const int KeepEvery = 20_000;

    private long _keptAt;
    private UnsavedKeeper? _keeper;
    private IUnsavedWork[]? _works;
    /// <summary>In the order that they are saved in.</summary>
    private IUnsavedWork[] Works => _works ??= [new SceneWork(this, isPrefab: false), new SceneWork(this, isPrefab: true), new CodeWork(this), new DataWork(this)];

    private bool UnsavedWork => _project is not null && Works.Any(w => w.Unsaved);

    private void KeepUnsavedNowAndThen()
    {
        if (Environment.TickCount64 - _keptAt > KeepEvery && !_history.IsOpen) KeepUnsaved();
    }

    /// <summary>Write what is not saved beside the project, and take away again what is.</summary>
    internal void KeepUnsaved()
    {
        _keptAt = Environment.TickCount64;
        try { _keeper?.Keep(_playing is not null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Unsaved changes can't be kept safe: {ex.Message}"); }
    }

    private void FindUnsaved(EditorProject project)
    {
        _keeper = new UnsavedKeeper(project.Unsaved, Works);
        if (!Unattended) Attempt(_keeper.Look);
    }

    private void DrawFound(float width)
    {
        const string Title = "Bring back your changes?";
        var names = _keeper?.Found.ToList() ?? [];
        // Every time until it is answered: the panels that appear when a project opens close it.
        if (names.Count > 0 && !ImGui.IsPopupOpen(Title)) ImGui.OpenPopup(Title);
        if (!Modal(Title, width)) return;
        if (names.Count == 0) ImGui.CloseCurrentPopup();
        else
        {
            var all = names.Count switch { 1 => names[0], <= 4 => $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}", _ => $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more" };
            Ui.Wrapped($"Rose Editor ended before the changes to {all} were saved. They are as they were on {_keeper!.FoundAt:g}.");
            ImGui.Spacing();
            if (Ui.Primary("Bring them back"))
            {
                ImGui.CloseCurrentPopup();
                _pending = () =>
                {
                    _keeper.BringBack(Attempt);
                    if (!_keeper.Found.Any()) Log.Info($"The changes to {all} are back. Save to keep them.");
                };
            }
            ImGui.SameLine();
            if (Ui.Danger("Go on without them"))
            {
                ImGui.CloseCurrentPopup();
                Attempt(_keeper.Forget);
            }
        }
        ImGui.EndPopup();
    }

    /// <summary>The scene or prefab that is open. There is only one at a time.</summary>
    private sealed class SceneWork(EditorApp app, bool isPrefab) : IUnsavedWork
    {
        private static string Extension(bool isPrefab) => isPrefab ? Prefabs.Extension : SceneFile.Extension;

        private bool IsOpen => app._scene is not null && app._isPrefab == isPrefab;
        public string Folder => isPrefab ? "Prefabs" : "Scenes";
        public bool Unsaved => IsOpen && app._history.Unsaved;
        public IEnumerable<Unkept> Changes() => [new(app._scene!.Name + Extension(isPrefab), app._history.Now, () => SceneFile.Write(app._scene))];
        public string NameOf(Found found) => Path.GetFileNameWithoutExtension(found.File);

        /// <summary>Also when nothing has changed: somebody who presses Save wants the file to be there.</summary>
        public void Save()
        {
            if (!IsOpen) return;
            if (isPrefab) app.TidyPrefab();
            var path = isPrefab ? app._project!.PrefabFile(app._scene!.Name) : GameProject.ScenePath(app._project!.Scenes, app._scene!.Name);
            AtomicFile.WriteAllText(path, SceneFile.Write(app._scene));
            app._history.MarkSaved();
            app._previews.Changed(path);
            if (!isPrefab) return;
            app._builds.PrefabSaved();
            app._host.Prefabs.Forget();
        }

        // Another scene, or none, is what comes after this.
        public void Discard() { if (IsOpen) app._history.MarkSaved(); }

        public void BringBack(Found found)
        {
            // The scene itself may be gone since, or broken: what is brought back takes its place, so it isn't read.
            app._host.Prefabs.Forget();
            app.Show(SceneFile.Read(File.ReadAllText(found.Path), app._host, NameOf(found)), isPrefab);
            app._history.MarkChanged();
        }
    }

    /// <summary>Scripts, tools and shaders.</summary>
    private sealed class CodeWork(EditorApp app) : IUnsavedWork
    {
        public string Folder => "Code";
        public bool Unsaved => app.Code.Unsaved;
        public bool GoesOnWhilePlaying => true;

        public void Save()
        {
            foreach (var d in app.Code.Documents.Where(d => d.Unsaved))
            {
                d.Save();
                // Not left to the watcher, which can be late: then the scripts of before would be played.
                app._builds.Touch();
            }
        }

        public void Discard()
        {
            foreach (var d in app.Code.Documents) d.Discard();
        }

        public IEnumerable<Unkept> Changes() => app.Code.Documents.Where(d => d.Unsaved).Select(d => new Unkept(Path.GetRelativePath(app._project!.Root, d.Path), d.Text, () => d.Text));
        public string NameOf(Found found) => Path.GetFileName(found.File);
        public void BringBack(Found found) => app.Code.BringBack(Path.Combine(app._project!.Root, found.File), File.ReadAllText(found.Path));
    }

    /// <summary>Materials, and assets of the game's own classes.</summary>
    private sealed class DataWork(EditorApp app) : IUnsavedWork
    {
        private const string Extension = ".json";

        public string Folder => "Data";
        public bool Unsaved => app._unsavedData.Count > 0;

        public void Save()
        {
            foreach (var id in app._unsavedData.ToList())
            {
                app._host.Data.Save(app._host.Data.Load(id));
                app._unsavedData.Remove(id);
            }
        }

        public void Discard()
        {
            if (!Unsaved) return;
            app._unsavedData.Clear();
            app._builds.Touch(); // which reads them again as they are on the disk
        }

        public IEnumerable<Unkept> Changes() => app._unsavedData.Where(app._host.Data.Contains).Select(id =>
        {
            var json = app._host.Data.ToJson(app._host.Data.Load(id));
            return new Unkept(id + Extension, json, () => json);
        });

        private static AssetId IdOf(Found found) => AssetId.Parse(Path.GetFileNameWithoutExtension(found.File));
        public string NameOf(Found found) => app._host.Assets.Manifest.Entries.FirstOrDefault(e => e.Id == IdOf(found))?.Name ?? "a material that is gone";

        public void BringBack(Found found)
        {
            if (!app._host.Data.Contains(IdOf(found))) throw new InvalidDataException("A changed material can't be brought back, because it is no longer in the project.");
            app.RestoreData(IdOf(found), File.ReadAllText(found.Path));
        }
    }
}
