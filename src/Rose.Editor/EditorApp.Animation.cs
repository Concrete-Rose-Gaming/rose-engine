using System.Numerics;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Rose.Tools;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>
/// The Animation panel: the clips of an object with <see cref="Animations"/>, their keys along a line of time, and the
/// scene as it is at the moment that is looked at. That moment is only shown: the scene's own places and colours stay.
/// </summary>
internal sealed unsafe partial class EditorApp
{
    /// <summary>The object whose animation is shown in the scene, while the panel is open.</summary>
    private SceneObject? _posed;
    private string _clip = "";
    private float _moment;
    private bool _previewing, _recording, _animationShown, _animationFocused, _animating, _frontAnimation;
    /// <summary>The chosen key: its track and its place there.</summary>
    private (int Track, int Key)? _key;
    private bool _draggingKey, _draggingTime;

    private static readonly string[] Places = ["Position", "Rotation", "Scale"];

    /// <summary>Like the inspector's: one step from the first change until the mouse is let go.</summary>
    private void CommitAnimation()
    {
        if (!_animating) return;
        _animating = false;
        _history.End("Edit animation");
    }

    /// <summary>Put what is animated where it is at the chosen moment, and everything else where it stands.</summary>
    private void Pose()
    {
        if (_scene is null || _playing is not null) return;
        foreach (var o in _scene.Objects) (o.Moved, o.Turned, o.Grown) = (default, default, Vector3.One);
        if (PosedClip() is { } clip) clip.Apply(_posed!, _moment, fields: false);
    }

    /// <summary>Draw with the colours and pictures of the chosen moment, and put them back.</summary>
    private void DrawPosed(Action draw)
    {
        var replaced = new List<(Behaviour On, string Field, Vector4 Value, AssetId Asset)>();
        PosedClip()?.Apply(_posed!, _moment, replaced);
        try { draw(); }
        finally
        {
            replaced.Reverse();
            foreach (var (on, field, value, asset) in replaced) FieldReach.Set(on, field, value, asset);
        }
    }

    private AnimationClip? PosedClip()
    {
        if (_posed is not { Destroyed: false } root || root.Scene != _scene || root.Get<Animations>() is not { } animations) return null;
        var index = animations.Clips.FindIndex(c => c.Name == _clip);
        return index < 0 ? null : animations.Clips[index];
    }

    /// <summary>In the inspector only what is not in the panel.</summary>
    private void DrawAnimations(Animations a)
    {
        FormRow.Label("Starts with");
        if (ImGui.BeginCombo("##starts", a.StartWith.Length == 0 ? "(none)" : a.StartWith))
        {
            if (ImGui.Selectable("(none)", a.StartWith.Length == 0)) (a.StartWith, _dataEditor!.Changed) = ("", true);
            foreach (var clip in a.Clips)
                if (ImGui.Selectable(clip.Name, clip.Name == a.StartWith)) (a.StartWith, _dataEditor!.Changed) = (clip.Name, true);
            ImGui.EndCombo();
        }
        ImGui.SetItemTooltip("The clip that plays by itself when the scene starts");
        FormRow.Label("While paused");
        if (ImGui.Checkbox("##paused", ref a.WhilePaused)) _dataEditor!.Changed = true;
        ImGui.SetItemTooltip("Goes on while a menu makes the game stand still: for animations of the menu itself");
        if (_playing is not null) ImGui.TextDisabled(a.Playing is { } now ? $"{now}, {a.Time:0.00} s" : "Nothing plays now.");
        else if (ImGui.Button("Open the Animation panel")) _frontAnimation = true;
    }

    private void DrawAnimation()
    {
        _animationShown = true;
        _animationFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (_playing is not null) { ImGui.TextDisabled("Stop the game to change animations."); return; }
        var chosen = Selection.LastOrDefault();
        var root = chosen;
        while (root is not null && root.Get<Animations>() is null) root = root.Parent;
        // After undoing or building it is another object with the same number.
        if (root?.Id != _posed?.Id) (_key, _moment, _previewing, _recording) = (null, 0, false, false);
        if (root != _posed) _key = null; // the keys may be others too
        _posed = root;
        if (chosen is null) { ImGui.TextDisabled("Select an object to animate it."); return; }
        if (root?.Prefab is { } prefab)
        {
            _posed = null;
            ImGui.TextUnformatted($"{root.Name} is animated in its prefab, {prefab}.");
            if (ImGui.Button("Open prefab")) _pending = () => AskToSave(() => Attempt(() => OpenPrefab(prefab)));
            return;
        }
        if (root is null)
        {
            ImGui.TextWrapped("An animation moves, turns, scales or colours an object, and what hangs on it, over time: a door that opens, a coin that bobs.");
            if (chosen.Prefab is not null) ImGui.TextDisabled($"{chosen.Name} is a prefab: open that to animate every use of it, or hang it on an empty object and animate that.");
            else if (ImGui.Button($"Animate {chosen.Name}"))
            {
                CommitInspector();
                _history.Do($"Animate {chosen.Name}", [chosen], () =>
                {
                    chosen.Add(new Animations { StartWith = "clip", Clips = [NewClip("clip")] });
                });
            }
            return;
        }

        // Remember how it is before any widget can change it.
        if (!_animating && !_history.IsOpen) _history.Begin([root]);
        var mine = _history.IsOpen && _handle is null && !_inspecting;
        var changed = DrawClips(root, root.Get<Animations>()!);
        if (!mine) return;
        if (changed) _animating = true;
        if (!_animating) _history.Cancel();
        else if (!ImGui.IsAnyItemActive()) CommitAnimation();
    }

    private static AnimationClip NewClip(string name) => new() { Name = name, Length = 1, Loop = true, Tracks = new() };

    private bool DrawClips(SceneObject root, Animations a)
    {
        var changed = false;
        var index = a.Clips.FindIndex(c => c.Name == _clip);
        if (index < 0 && a.Clips.Count > 0) (index, _clip, _key, _moment) = (0, a.Clips[0].Name, null, 0);

        // Which clip, and what it is like as a whole.
        var em = ImGui.GetFontSize();
        ImGui.SetNextItemWidth(em * 8);
        if (ImGui.BeginCombo("##clip", index < 0 ? "(no clip)" : _clip))
        {
            foreach (var c in a.Clips)
                if (ImGui.Selectable(c.Name, c.Name == _clip)) (_clip, _key, _moment) = (c.Name, null, 0);
            ImGui.Separator();
            if (ImGui.Selectable("New clip"))
            {
                a.Clips.Add(NewClip(FreeName(a, "clip")));
                (_clip, _key, _moment, changed) = (a.Clips[^1].Name, null, 0, true);
            }
            ImGui.EndCombo();
        }
        if (index < 0 || changed) return changed;
        ref var clip = ref CollectionsMarshal.AsSpan(a.Clips)[index];
        clip.Tracks ??= new();
        ImGui.SameLine();
        if (ImGui.Button("...")) { _newName = clip.Name; ImGui.OpenPopup("clip"); }
        ImGui.SetItemTooltip("Rename, copy or delete this clip");
        if (ImGui.BeginPopup("clip"))
        {
            ImGui.SetNextItemWidth(em * 10);
            var named = ImGui.InputText("Name", ref _newName, 64, ImGuiInputTextFlags.EnterReturnsTrue) || ImGui.IsItemDeactivatedAfterEdit();
            if (named && _newName.Trim() is { Length: > 0 } name && name != clip.Name)
            {
                name = FreeName(a, name);
                if (a.StartWith == clip.Name) a.StartWith = name;
                (clip.Name, _clip, changed) = (name, name, true);
            }
            if (ImGui.MenuItem("Make a copy"))
            {
                var copy = Copy(clip) with { Name = FreeName(a, clip.Name) };
                a.Clips.Add(copy);
                (_clip, _key) = (copy.Name, null);
                ImGui.EndPopup();
                return true;
            }
            if (ImGui.MenuItem("Delete the clip"))
            {
                if (a.StartWith == clip.Name) a.StartWith = "";
                a.Clips.RemoveAt(index);
                ImGui.EndPopup();
                return true;
            }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(em * 5);
        var last = clip.Tracks.Where(t => t.Keys is { Count: > 0 }).Select(t => t.Keys[^1].At).DefaultIfEmpty(0).Max();
        var length = clip.Length;
        if (ImGui.DragFloat("##length", ref length, 0.02f, 0.1f, 600, "%.2f s long", ImGuiSliderFlags.AlwaysClamp))
            (clip.Length, changed) = (MathF.Max(MathF.Max(0.1f, last), length), true);
        ImGui.SetItemTooltip("Drag, or double-click to type. It cannot be shorter than its last key.");
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Loop", ref clip.Loop);
        ImGui.SetItemTooltip("Starts again when it is over");
        ImGui.SameLine();
        var starts = a.StartWith == clip.Name;
        if (ImGui.Checkbox("At start", ref starts)) (a.StartWith, changed) = (starts ? clip.Name : "", true);
        ImGui.SetItemTooltip("Plays by itself when the scene starts. Others are played by scripts: Object.Get<Animations>()!.Play(\"name\")");

        // The moment that is shown.
        if (Ui.Ghost($"{(_previewing ? Icon.Stop : Icon.Play)}##preview", "Show it in the scene, without playing the game", _previewing))
        {
            _previewing = !_previewing;
            if (_previewing && _moment >= clip.Length) _moment = 0;
        }
        if (_previewing)
        {
            _moment += ImGui.GetIO().DeltaTime;
            if (_moment >= clip.Length) (_moment, _previewing) = clip.Loop ? (_moment % clip.Length, true) : (clip.Length, false);
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(em * 4);
        if (ImGui.DragFloat("##moment", ref _moment, 0.01f, 0, clip.Length, "%.2f s", ImGuiSliderFlags.AlwaysClamp)) (_previewing, _key) = (false, null);
        ImGui.SetItemTooltip("The moment that the scene shows");
        ImGui.SameLine();
        if (Ui.Ghost("Record", "While this is on, moving, turning or scaling an object in the scene makes a key at this moment, and the object itself stays where it was", _recording)) (_recording, _previewing) = (!_recording, false);
        ImGui.SameLine();
        if (ImGui.Button("+ Animate")) ImGui.OpenPopup("track");
        ImGui.SetItemTooltip("Choose something else that changes during this clip");
        if (ImGui.BeginPopup("track")) { changed |= AddTrackMenu(root, ref clip); ImGui.EndPopup(); }
        if (_recording)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Danger, "Move things in the scene to make keys");
        }
        return changed | DrawTracks(root, ref clip);
    }

    private static string FreeName(Animations a, string name)
    {
        var free = name;
        for (var n = 2; a.Clips.Any(c => c.Name == free); n++) free = $"{name} {n}";
        return free;
    }

    private static AnimationClip Copy(AnimationClip clip) => clip with { Tracks = clip.Tracks.Select(t => t with { Keys = [.. t.Keys ?? []] }).ToList() };

    private static bool AddTrackMenu(SceneObject root, ref AnimationClip clip)
    {
        var added = false;
        var names = new HashSet<string>();
        foreach (var o in root.Descendants.Prepend(root))
        {
            // The first with a name is the one that is meant by it.
            if ((o != root && (o.Name.Length == 0 || !names.Add(o.Name))) || !ImGui.BeginMenu($"{o.Name}###{o.Id}")) continue;
            foreach (var place in Places) Offer(ref clip, o, place, Spaced(place));
            if (o != root) Offer(ref clip, o, "Active", "Active (there or not)");
            foreach (var b in o.Behaviours)
            {
                if (b is MissingBehaviour or Animations || FieldReach.All(b) is not { Count: > 0 } fields) continue;
                var kind = FieldReach.NameOf(b).ToString();
                if (!ImGui.BeginMenu(Spaced(kind))) continue;
                foreach (var (field, _) in fields) Offer(ref clip, o, $"{kind}.{field}", Spaced(field));
                ImGui.EndMenu();
            }
            ImGui.EndMenu();
        }
        return added;

        void Offer(ref AnimationClip clip, SceneObject o, string what, string label)
        {
            var name = o == root ? "" : o.Name;
            if (!ImGui.MenuItem(label, "", false, clip.Tracks.All(t => (t.Object ?? "") != name || t.What != what))) return;
            clip.Tracks.Add(NewTrack(root, name, what));
            added = true;
        }
    }

    /// <summary>With one key, at the start, that changes nothing yet.</summary>
    private static AnimationTrack NewTrack(SceneObject root, string name, string what)
    {
        var key = new AnimationKey();
        if (what == "Scale") key.Value = Vector4.One;
        else if (what == "Active") key.Value.X = 1;
        else if (AnimationClip.Target(root, name) is { } o && AnimationClip.Field(o, what) is var (on, field))
        {
            (_, key.Value, key.Asset) = FieldReach.Get(on, field);
        }
        return new AnimationTrack { Object = name, What = what, Keys = [key] };
    }

    /// <summary>Make or change the key at a moment.</summary>
    private static int SetKey(ref AnimationTrack track, float at, Vector4 value, AssetId asset = default)
    {
        track.Keys ??= new();
        var here = track.Keys.FindIndex(k => MathF.Abs(k.At - at) < 0.005f);
        if (here >= 0)
        {
            track.Keys[here] = track.Keys[here] with { Value = value, Asset = asset };
            return here;
        }
        here = track.Keys.FindIndex(k => k.At > at);
        if (here < 0) here = track.Keys.Count;
        track.Keys.Insert(here, new AnimationKey { At = at, Value = value, Asset = asset, Ease = here > 0 ? track.Keys[here - 1].Ease : Ease.Smooth });
        return here;
    }

    private bool DrawTracks(SceneObject root, ref AnimationClip clip)
    {
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        var em = ImGui.GetFontSize();
        var room = ImGui.GetContentRegionAvail().X - style.ScrollbarSize;
        // Names, then the value at this moment, then the line of time.
        float names = em * 9, values = em * 11, lane = names + values + em * 1.2f, wide = MathF.Max(em * 6, room - lane - em);
        var length = clip.Length;
        var (io, line, faint) = (ImGui.GetIO(), ImGui.GetColorU32(Theme.Primary), ImGui.GetColorU32(ImGuiCol.Border));

        // The ruler: press or drag on it to look at a moment.
        // It takes a press a little beyond both ends too: those are the moments wanted most.
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + lane - em * 0.7f);
        var ruler = ImGui.GetCursorScreenPos() + new Vector2(em * 0.7f, 0);
        Ui.Area("ruler", new Vector2(wide + em * 1.4f, em * 1.3f));
        if (ImGui.IsItemActivated()) (_draggingTime, _previewing, _key) = (true, false, null);
        if (_draggingTime) _moment = Moment(io.MousePos.X, ruler.X);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _draggingTime = false;
        var step = new[] { 0.1f, 0.25f, 0.5f, 1, 2, 5, 10, 30, 60, 120 }.First(s => s >= 120 || s / length * wide > em * 3);
        for (var i = 0; i * step <= length + 0.001f; i++)
        {
            var x = ruler.X + i * step / length * wide;
            draw.AddLine(new(x, ruler.Y + em * 0.9f), new(x, ruler.Y + em * 1.3f), faint);
            draw.AddText(new Vector2(x + 3, ruler.Y), ImGui.GetColorU32(ImGuiCol.TextDisabled), (i * step).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }

        if (clip.Tracks.Count == 0) ImGui.TextDisabled("Press Record and move something in the scene, or choose what to change with + Animate.");
        if (ImGui.BeginChild("tracks"))
        {
            draw = ImGui.GetWindowDrawList();
            var remove = -1;
            var tracks = CollectionsMarshal.AsSpan(clip.Tracks);
            for (var i = 0; i < tracks.Length; i++)
            {
                ImGui.PushID(i);
                changed |= DrawTrack(root, clip, ref tracks[i], i, ref remove, names, values, lane, wide);
                ImGui.PopID();
            }
            if (remove >= 0)
            {
                clip.Tracks.RemoveAt(remove);
                (_key, changed) = (null, true);
            }
            if (tracks.Length > 0)
            {
                var x = ruler.X + _moment / length * wide;
                draw.AddLine(new(x, ImGui.GetWindowPos().Y), new(x, ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y), line, 1.5f);
            }
        }
        ImGui.EndChild();
        var now = ruler.X + _moment / length * wide;
        ImGui.GetWindowDrawList().AddTriangleFilled(new(now - 6, ruler.Y + em * 0.6f), new(now + 6, ruler.Y + em * 0.6f), new(now, ruler.Y + em * 1.3f), line);
        return changed;

        float Moment(float x, float from) => Tidy(Math.Clamp((x - from) / wide, 0, 1) * length, length);
    }

    /// <summary>To steps of a twentieth of a second, which are easier to line up. Ctrl is free.</summary>
    private static float Tidy(float at, float length) => ImGui.GetIO().KeyCtrl ? at : MathF.Min(length, MathF.Round(at * 20) / 20);

    private bool DrawTrack(SceneObject root, in AnimationClip clip, ref AnimationTrack track, int index, ref int remove, float names, float values, float lane, float wide)
    {
        var changed = false;
        var (em, high) = (ImGui.GetFontSize(), ImGui.GetFrameHeight());
        var left = ImGui.GetCursorPosX();
        track.Keys ??= new();
        var target = AnimationClip.Target(root, track.Object);
        var field = target is null ? null : AnimationClip.Field(target, track.What);
        var kind = track.What switch { "Position" or "Rotation" or "Scale" => FieldKind.Three, "Active" => FieldKind.Switch, _ => field is var (on, f) ? FieldReach.Get(on, f).Kind : FieldKind.None };

        // What it is.
        ImGui.AlignTextToFramePadding();
        if (ImGui.SmallButton("x")) remove = index;
        ImGui.SetItemTooltip("Stop animating this");
        ImGui.SameLine();
        var name = $"{(string.IsNullOrEmpty(track.Object) ? root.Name : track.Object)}: {Spaced(track.What[(track.What.LastIndexOf('.') + 1)..])}";
        var at = ImGui.GetCursorScreenPos();
        ImGui.PushClipRect(at, new Vector2(at.X + names - em * 1.6f, at.Y + high), true);
        if (kind == FieldKind.None) ImGui.TextColored(Theme.Warning, name);
        else ImGui.TextUnformatted(name);
        ImGui.PopClipRect();
        ImGui.SetItemTooltip(kind != FieldKind.None ? name : target is null ? $"Nothing called {track.Object} hangs on {root.Name} any more. Give it that name again, or remove this line." : $"{target.Name} has no {track.What}");

        // What it is now. Changing it makes a key at this moment, or changes the one that is there.
        ImGui.SameLine(left + names);
        ImGui.SetNextItemWidth(values);
        var (value, asset) = track.At(_moment, kind is FieldKind.Switch or FieldKind.Asset);
        if (kind == FieldKind.None) ImGui.Dummy(new Vector2(values, high));
        else if (ValueEditor(root, track.What, kind, ref value, ref asset, values))
        {
            _previewing = false;
            _key = (index, SetKey(ref track, _moment, value, asset));
            changed = true;
        }

        // Its keys.
        ImGui.SameLine(left + lane);
        var from = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var middle = from.Y + high * 0.5f;
        ImGui.SetNextItemAllowOverlap();
        Ui.Area("lane", new Vector2(wide, high));
        var laneHovered = ImGui.IsItemHovered();
        draw.AddRectFilled(from, from + new Vector2(wide, high), ImGui.GetColorU32(new Vector4(1, 1, 1, index % 2 == 0 ? 0.04f : 0.07f)));
        if (laneHovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && kind != FieldKind.None)
        {
            var moment = Tidy((ImGui.GetIO().MousePos.X - from.X) / wide * clip.Length, clip.Length);
            var (v, x) = track.At(moment, kind is FieldKind.Switch or FieldKind.Asset);
            (_key, _moment, _previewing, changed) = ((index, SetKey(ref track, moment, v, x)), moment, false, true);
        }
        if (laneHovered) ImGui.SetTooltip("Double-click to make a key here");
        for (var k = 1; k < track.Keys.Count; k++)
            draw.AddLine(new(X(track.Keys[k - 1].At, clip.Length), middle), new(X(track.Keys[k].At, clip.Length), middle), ImGui.GetColorU32(Theme.Primary with { W = 0.4f }), 2);

        var size = high * 0.32f;
        for (var k = 0; k < track.Keys.Count; k++)
        {
            ImGui.PushID(k);
            var x = X(track.Keys[k].At, clip.Length);
            ImGui.SetCursorScreenPos(new Vector2(x - size, middle - size));
            Ui.Area("key", new Vector2(size * 2));
            var hovered = ImGui.IsItemHovered();
            if (ImGui.IsItemActivated()) (_key, _draggingKey, _moment, _previewing) = ((index, k), false, track.Keys[k].At, false);
            if (_key == (index, k) && ImGui.IsItemActive() && (_draggingKey || ImGui.IsMouseDragging(ImGuiMouseButton.Left)))
            {
                _draggingKey = true;
                // Not past its neighbours: which key is which stays clear.
                var (min, max) = (k > 0 ? track.Keys[k - 1].At + 0.01f : 0, k + 1 < track.Keys.Count ? track.Keys[k + 1].At - 0.01f : clip.Length);
                var moved = Math.Clamp(Tidy(Math.Clamp((ImGui.GetIO().MousePos.X - from.X) / wide, 0, 1) * clip.Length, clip.Length), MathF.Min(min, max), MathF.Max(min, max));
                if (moved != track.Keys[k].At)
                {
                    track.Keys[k] = track.Keys[k] with { At = moved };
                    (_moment, changed) = (moved, true);
                }
            }
            if (ImGui.BeginPopupContextItem("key"))
            {
                changed |= KeyMenu(ref track, index, k, clip.Length);
                ImGui.EndPopup();
                if (k >= track.Keys.Count) { ImGui.PopID(); break; }
            }
            else if (hovered) ImGui.SetTooltip($"{track.Keys[k].At:0.00} s, then {Spaced(track.Keys[k].Ease.ToString()).ToLowerInvariant()}\nDrag it to another moment. Right-click for more.");
            var color = ImGui.GetColorU32(_key == (index, k) ? new Vector4(1, 0.85f, 0.35f, 1) : hovered ? Vector4.One : new Vector4(0.9f, 0.6f, 0.66f, 1));
            draw.AddQuadFilled(new(x - size, middle), new(x, middle - size), new(x + size, middle), new(x, middle + size), color);
            ImGui.PopID();
        }
        // On to the next line, wherever the last key was.
        ImGui.SetCursorScreenPos(new Vector2(from.X, from.Y));
        ImGui.Dummy(new Vector2(wide, high));
        return changed;

        float X(float at, float length) => from.X + Math.Clamp(at / length, 0, 1) * wide;
    }

    private bool KeyMenu(ref AnimationTrack track, int index, int k, float length)
    {
        var changed = false;
        ImGui.TextDisabled("On to the next key");
        foreach (var (ease, about) in Eases)
        {
            if (ImGui.MenuItem(about, "", track.Keys[k].Ease == ease)) (track.Keys[k], changed) = (track.Keys[k] with { Ease = ease }, true);
        }
        ImGui.Separator();
        if (ImGui.MenuItem("The same at the end", "", false, track.Keys[^1].At < length || k < track.Keys.Count - 1))
        {
            SetKey(ref track, length, track.Keys[k].Value, track.Keys[k].Asset);
            changed = true;
        }
        ImGui.SetItemTooltip("A clip that loops goes round without a jump when it ends as it starts");
        if (ImGui.MenuItem("Delete the key", "Del", false, track.Keys.Count > 1))
        {
            track.Keys.RemoveAt(k);
            (_key, changed) = (null, true);
        }
        else if (changed) _key = (index, k);
        return changed;
    }

    private static readonly (Ease Ease, string About)[] Eases =
    [
        (Ease.Smooth, "Smooth: starts and arrives gently"),
        (Ease.Even, "Even: the same speed all the way"),
        (Ease.SpeedUp, "Speed up: slow at first"),
        (Ease.SlowDown, "Slow down: slow at the end"),
        (Ease.Jump, "Jump: at once, when the next key comes"),
    ];

    private bool ValueEditor(SceneObject root, string what, FieldKind kind, ref Vector4 value, ref AssetId asset, float width)
    {
        if (what is "Position" or "Rotation" or "Scale")
        {
            var three = value.AsVector3();
            var turned = what == "Rotation" && !root.Scene.Is3D;
            var speed = what switch { "Rotation" => 0.5f, "Scale" => 0.01f, _ => root.Scene.Is3D ? 0.02f : 1 };
            // Only z turns anything in a 2D scene.
            if (!(turned ? ImGui.DragFloat("##value", ref three.Z, speed, "%.1f") : ImGui.DragFloat3("##value", ref three, speed, "%.2f"))) return false;
            value = new Vector4(three, 0);
            return true;
        }
        var editor = _dataEditor!;
        editor.Changed = false;
        switch (kind)
        {
            case FieldKind.Number: editor.Field("##value", ref value.X); break;
            case FieldKind.Whole:
                var whole = (int)MathF.Round(value.X);
                editor.Field("##value", ref whole);
                value.X = whole;
                break;
            case FieldKind.Switch:
                var on = value.X >= 0.5f;
                editor.Field("##value", ref on);
                value.X = on ? 1 : 0;
                break;
            case FieldKind.Two:
                var two = value.AsVector2();
                editor.Field("##value", ref two);
                value = new Vector4(two, 0, 0);
                break;
            case FieldKind.Three:
                var three = value.AsVector3();
                editor.Field("##value", ref three);
                value = new Vector4(three, 0);
                break;
            case FieldKind.Four: editor.Field("##value", ref value); break;
            case FieldKind.Asset: editor.Field("##value", ref asset); break;
        }
        return editor.Changed;
    }

    /// <summary>The Delete key means the chosen key while the panel is in use.</summary>
    private bool DeleteKey()
    {
        if (!_animationFocused || !_animationShown || _posed is not { } root || _key is not var (track, key) || root.Get<Animations>() is not { } a) return false;
        var index = a.Clips.FindIndex(c => c.Name == _clip);
        if (index < 0 || track >= a.Clips[index].Tracks.Count || a.Clips[index].Tracks[track].Keys is not { } keys || key >= keys.Count) return false;
        // The last one stays, or the line would have nothing to say; the line itself has its own button.
        if (keys.Count > 1)
        {
            CommitInspector();
            _history.Do("Delete key", [root], () => keys.RemoveAt(key));
        }
        _key = null;
        return true;
    }

    /// <summary>What was dragged in the scene while recording becomes keys, and the objects go back to their own places.</summary>
    private void RecordDrag()
    {
        if (!_recording || _posed is not { Destroyed: false } root || root.Get<Animations>() is not { } a || a.Clips.FindIndex(c => c.Name == _clip) is not (>= 0 and var index)) return;
        ref var clip = ref CollectionsMarshal.AsSpan(a.Clips)[index];
        foreach (var d in _dragged)
        {
            var o = d.Object;
            if (o != root && !o.IsUnder(root)) continue;
            if (AnimationClip.Target(root, o == root ? "" : o.Name) != o)
            {
                Log.Warn($"{o.Name} was moved, not animated: something else that hangs on {root.Name} has the same name. Give it a name of its own first.");
                continue;
            }
            var (moved, turned, scaled) = (o.Position - d.Position, o.Rotation - d.Rotation, o.Scale);
            (o.Position, o.Rotation, o.Scale) = (d.Position, d.Rotation, d.Scale);
            if (moved != default) Record(root, ref clip, o, "Position", o.Moved + moved);
            if (turned != default) Record(root, ref clip, o, "Rotation", o.Turned + turned);
            if (scaled != d.Scale) Record(root, ref clip, o, "Scale", o.Grown * Times(scaled, d.Scale));
        }
    }

    private static Vector3 Times(Vector3 now, Vector3 before)
    {
        return new(Part(now.X, before.X), Part(now.Y, before.Y), Part(now.Z, before.Z));
        static float Part(float now, float before) => before == 0 ? 1 : now / before;
    }

    private void Record(SceneObject root, ref AnimationClip clip, SceneObject o, string what, Vector3 value)
    {
        var name = o == root ? "" : o.Name;
        clip.Tracks ??= new();
        var track = clip.Tracks.FindIndex(t => (t.Object ?? "") == name && t.What == what);
        if (track < 0)
        {
            track = clip.Tracks.Count;
            clip.Tracks.Add(NewTrack(root, name, what)); // so that it starts from where it stands
        }
        _key = (track, SetKey(ref CollectionsMarshal.AsSpan(clip.Tracks)[track], _moment, new Vector4(value, 0)));
    }

    /// <summary>What an object is animated by, if what is changed in the Inspector now becomes a key.</summary>
    private SceneObject? RecordsInto(SceneObject o) =>
        _recording && _playing is null && _posed is { Destroyed: false } root && (o == root || o.IsUnder(root)) && AnimationClip.Target(root, o == root ? "" : o.Name) == o
            && root.Get<Animations>() is { } a && a.Clips.Any(c => c.Name == _clip) ? root : null;

    /// <summary>The Inspector's place, turn and size while recording: as they are at this moment, and what is typed makes a key.</summary>
    private bool DrawRecordedPlace(SceneObject o, SceneObject root, float step)
    {
        var a = root.Get<Animations>()!;
        ref var clip = ref CollectionsMarshal.AsSpan(a.Clips)[a.Clips.FindIndex(c => c.Name == _clip)];
        ImGui.TextColored(new Vector4(1, 0.45f, 0.5f, 1), $"Recording at {_moment:0.00} s");
        var changed = false;
        var (position, rotation, scale) = (o.Position + o.Moved, o.Rotation + o.Turned, o.Scale * o.Grown);
        FormRow.Label("Position");
        if (FormRow.Axes("##position", ref position, step)) { Record(root, ref clip, o, "Position", position - o.Position); changed = true; }
        FormRow.Label("Rotation");
        if (o.Scene.Is3D ? FormRow.Axes("##rotation", ref rotation, 0.5f) : FormRow.Drag("##rotation", ref rotation.Z, 0.5f)) { Record(root, ref clip, o, "Rotation", rotation - o.Rotation); changed = true; }
        FormRow.Label("Scale");
        if (FormRow.Axes("##scale", ref scale, 0.01f)) { Record(root, ref clip, o, "Scale", Times(scale, o.Scale)); changed = true; }
        return changed;
    }
}
