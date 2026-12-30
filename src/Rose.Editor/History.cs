using System.Text.Json;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>
/// Undo and redo. Every change to a scene goes through here as a step that knows the objects it touched, as they were
/// and as they became, and nothing about the rest of the scene. Steps are kept as text, so they still work after
/// scripts are compiled again and their classes are new.
/// </summary>
internal sealed class History(Func<Scene> scene, Action<string> warn, Action<AssetId, string>? setData = null)
{
    /// <summary>An object before and after: its text and its place in the list, or null where it did not exist.</summary>
    private sealed record Change(int Id, State? Before, State? After);
    private readonly record struct State(string Json, int Index);
    private sealed record Step(string Label, IReadOnlyList<Change> Objects, string? SettingsBefore, string? SettingsAfter, (AssetId Id, string Before, string After)? Data = null);

    private const int Limit = 500;
    private readonly List<Step> _steps = new();
    private int _done;
    private Step? _saved;
    private bool _savedLost;
    /// <summary>The last <see cref="End"/> made a step.</summary>
    private bool _ended;
    private Dictionary<int, State?>? _open;
    private string _openSettings = "";

    public string? UndoLabel => _done > 0 ? _steps[_done - 1].Label : null;
    public string? RedoLabel => _done < _steps.Count ? _steps[_done].Label : null;
    /// <summary>The scene differs from the file.</summary>
    public bool Unsaved => _savedLost || (_done > 0 ? _steps[_done - 1] : null) != _saved;
    public bool IsOpen => _open is not null;

    public void Clear()
    {
        _steps.Clear();
        (_done, _saved, _savedLost, _open) = (0, null, false, null);
    }

    /// <summary>Which step the scene is at now: the same one for as long as nothing changes.</summary>
    public object? Now => _done > 0 ? _steps[_done - 1] : null;

    /// <summary>The scene is not as in the file, by something that is no step.</summary>
    public void MarkChanged() => _savedLost = true;

    public void MarkSaved() => (_saved, _savedLost) = (_done > 0 ? _steps[_done - 1] : null, false);

    /// <summary>One change, start to finish. <paramref name="change"/> returns the objects it added.</summary>
    public void Do(string label, IEnumerable<SceneObject> touched, Func<IEnumerable<SceneObject>?> change)
    {
        Begin(touched);
        var added = change();
        End(label, added);
    }

    public void Do(string label, IEnumerable<SceneObject> touched, Action change) => Do(label, touched, () => { change(); return null; });

    /// <summary>Start a change that goes on for a while, like dragging. Remembers how the objects are now.</summary>
    public void Begin(IEnumerable<SceneObject> touched)
    {
        _open = touched.ToDictionary(o => o.Id, o => (State?)Capture(o));
        _openSettings = SceneFile.WriteSettings(scene());
    }

    /// <summary>Nothing came of it: forget what <see cref="Begin"/> remembered.</summary>
    public void Cancel() => _open = null;

    /// <summary>The change is over: keep it as one step, if anything is different.</summary>
    public void End(string label, IEnumerable<SceneObject>? added = null)
    {
        if (_open is not { } before) return;
        _open = null;
        var s = scene();
        foreach (var o in added ?? []) before.TryAdd(o.Id, null);
        var changes = new List<Change>();
        foreach (var (id, was) in before)
        {
            var o = s.Objects.FirstOrDefault(x => x.Id == id);
            State? now = o is null ? null : Capture(o);
            if (was != now) changes.Add(new Change(id, was, now));
        }
        var settings = SceneFile.WriteSettings(s);
        var same = settings == _openSettings;
        _ended = changes.Count > 0 || !same;
        if (!_ended) return;
        Add(new Step(label, changes, same ? null : _openSettings, same ? null : settings));
    }

    /// <summary>A data asset, such as a material, was changed. It is no part of the scene, but is undone in the same order.</summary>
    public void DataChanged(string label, AssetId id, string before, string after)
    {
        if (before != after) Add(new Step(label, [], null, null, (id, before, after)));
    }

    private void Add(Step step)
    {
        // A new change after undoing: what was undone can no longer be redone.
        if (_done < _steps.Count)
        {
            if (_saved is not null && _steps.IndexOf(_saved) >= _done) _savedLost = true;
            _steps.RemoveRange(_done, _steps.Count - _done);
        }
        _steps.Add(step);
        if (_steps.Count > Limit)
        {
            if (_saved is null || _saved == _steps[0]) _savedLost = true;
            _steps.RemoveAt(0);
        }
        _done = _steps.Count;
    }

    private State Capture(SceneObject o) => new(SceneFile.WriteObject(o), IndexOf(o));

    private int IndexOf(SceneObject o)
    {
        for (var i = 0; i < scene().Objects.Count; i++)
            if (scene().Objects[i] == o) return i;
        return -1;
    }

    /// <summary>Undo the last step for good: something went wrong half way through it.</summary>
    public void TakeBack()
    {
        // What it did may have left nothing different.
        if (_done != _steps.Count || !_ended) return;
        Undo();
        _steps.RemoveAt(_done);
    }

    /// <summary>Returns the numbers of the objects that changed, to select them.</summary>
    public IReadOnlyList<int>? Undo()
    {
        if (_done == 0 || IsOpen) return null;
        var step = _steps[--_done];
        if (step.Data is var (id, before, _)) setData?.Invoke(id, before);
        return Apply(step.Objects.Select(c => (c.Id, c.Before)), step.SettingsBefore);
    }

    public IReadOnlyList<int>? Redo()
    {
        if (_done == _steps.Count || IsOpen) return null;
        var step = _steps[_done++];
        if (step.Data is var (id, _, after)) setData?.Invoke(id, after);
        return Apply(step.Objects.Select(c => (c.Id, c.After)), step.SettingsAfter);
    }

    private List<int> Apply(IEnumerable<(int Id, State? State)> states, string? settings)
    {
        var s = scene();
        var all = states.ToList();
        foreach (var (id, _) in all)
            if (s.Objects.FirstOrDefault(o => o.Id == id) is { } old) s.RemoveNow(old);
        var back = new List<int>();
        // Lowest place first, so each one lands where it was.
        foreach (var (id, state) in all.Where(x => x.State is not null).OrderBy(x => x.State!.Value.Index))
        {
            using var doc = JsonDocument.Parse(state!.Value.Json);
            s.Insert(state.Value.Index, SceneFile.ReadObject(doc.RootElement, s, warn));
            back.Add(id);
        }
        foreach (var id in back) s.Fill(s.ById(id)!, warn);
        if (settings is not null)
        {
            using var doc = JsonDocument.Parse(settings);
            SceneFile.ReadSettings(s, doc.RootElement);
        }
        return back;
    }
}
