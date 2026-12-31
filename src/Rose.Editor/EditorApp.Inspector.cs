using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The Inspector: everything that can be set about what is selected.</summary>
internal sealed unsafe partial class EditorApp
{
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
        if (_selectedData is { } data && _host.Data.Contains(data)) DrawData(_host.Data.Load(data));
        else if (_selectedAsset is { } chosen && _host.Assets.Manifest.Find(chosen) is { } entry) DrawAsset(entry);
        else if (_playing is not null)
        {
            // The running copy: look, and try things. Stopping puts it all back.
            if (_playing.Scene.Objects.FirstOrDefault(o => _selected.Contains(o.Id)) is { } live) DrawObject(live);
            else Ui.Nothing(Icon.Button, "Nothing is selected", "Select an object to watch it. While the game is paused, click it in the picture.");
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
    }

    private bool DrawSceneSettings()
    {
        var s = _scene!;
        Ui.Heading(s.Name);
        Ui.Text(_isPrefab ? "Prefab" : "Scene", Theme.Muted);
        ImGui.Spacing();
        FormRow.Label("Background");
        var changed = ImGui.ColorEdit3("##background", ref s.Background, ImGuiColorEditFlags.DisplayHex);
        if (s.Is3D)
        {
            FormRow.Label("Realistic light");
            changed |= ImGui.Checkbox("##realistic", ref s.Realistic);
            Ui.Tip("Lights things like the real world, with shadows, instead of in flat cel-shaded steps");
            FormRow.Label("Sun");
            changed |= FormRow.Drag("##sun", ref s.Sun, 0.5f);
            Ui.Tip("Degrees above the horizon, then around");
        }
        ImGui.Spacing();
        Ui.Wrapped("Select an object to change it.", Theme.Muted);
        return changed;
    }

    private bool DrawObject(SceneObject o)
    {
        ImGui.PushID(o.Id);
        var changed = ImGui.Checkbox("##active", ref o.Active);
        Ui.Tip("Off: not in the game until a script switches it on or makes a copy of it");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        changed |= ImGui.InputText("##name", ref o.Name, 128);
        if (_selected.Count > 1) Ui.Wrapped($"{_selected.Count} are selected. This changes only {o.Name}.", Theme.Warning);
        ImGui.Spacing();
        var is3D = o.Scene.Is3D;
        var onScreen = o.Get<ScreenItem>() is not null;
        var step = is3D && !onScreen ? 0.05f : 1;
        if (RecordsInto(o) is { } root) changed |= DrawRecordedPlace(o, root, step);
        else
        {
            FormRow.Label("Position", onScreen ? "Right and up from its spot on the screen, which counts as 720 high"
                : o.Parent is { } parent ? $"From {parent.Name}, which it hangs on"
                : !is3D ? "Right, up, and depth: things with a bigger depth are drawn further back" : null);
            changed |= FormRow.Axes("##position", ref o.Position, step);
            FormRow.Label("Rotation");
            if (is3D) changed |= FormRow.Axes("##rotation", ref o.Rotation, 0.5f);
            else changed |= FormRow.Drag("##rotation", ref o.Rotation.Z, 0.5f);
            FormRow.Label("Scale");
            changed |= FormRow.Axes("##scale", ref o.Scale, 0.01f);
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
            var open = ComponentHeader(b, name, ref keep);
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

        ImGui.Spacing();
        if (ImGui.Button($"{Icon.Plus}  Add component", new Vector2(-1, 0))) ImGui.OpenPopup("add component");
        // Enough for a dozen, and the wheel shows the others.
        ImGui.SetNextWindowSizeConstraints(new Vector2(Theme.Grid(60), 0), new Vector2(Theme.Grid(100), ImGui.GetFrameHeightWithSpacing() * 14));
        if (ImGui.BeginPopup("add component"))
        {
            if (ImGui.IsWindowAppearing()) { _componentFilter = ""; ImGui.SetKeyboardFocusHere(); }
            Ui.Search("##components", ref _componentFilter);
            foreach (var (typeName, type) in DataTypes.All.Where(t => typeof(Behaviour).IsAssignableFrom(t.Type)).OrderBy(t => t.Type.Assembly != typeof(Behaviour).Assembly).ThenBy(t => t.Name, StringComparer.Ordinal))
            {
                if (!Matches(typeName) || !ImGui.MenuItem(Spaced(ShortName(typeName))) || !DataTypes.TryFind(typeName, out _, out var create)) continue;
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

        bool Matches(string typeName) => _componentFilter.Length == 0 || Spaced(ShortName(typeName)).Contains(_componentFilter, StringComparison.OrdinalIgnoreCase) || ShortName(typeName).Contains(_componentFilter, StringComparison.OrdinalIgnoreCase);
    }

    private string _componentFilter = "";

    /// <summary>The bar over the fields of a component. It is quiet, because the fields are what matters.</summary>
    private static bool ComponentHeader(Behaviour b, string name, ref bool keep)
    {
        ImGui.PushStyleColor(ImGuiCol.Header, Theme.Raised);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Theme.FieldHovered);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Theme.FieldActive);
        ImGui.PushFont(Theme.Bold, 0);
        // The picture goes between the arrow and the name, which leaves room for it.
        var at = ImGui.GetCursorScreenPos();
        var open = ImGui.CollapsingHeader((b is MissingBehaviour ? "       " + name + " (missing)" : "       " + name) + "###header", ref keep, ImGuiTreeNodeFlags.DefaultOpen);
        ImGui.PopFont();
        ImGui.PopStyleColor(3);
        var (icon, color) = ObjectIcon.Of(b);
        ImGui.GetWindowDrawList().AddText(at + new Vector2(ImGui.GetFontSize() + Theme.Grid(4), ImGui.GetStyle().FramePadding.Y), Theme.Color(color), icon);
        return open;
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
    internal static string Spaced(string name) => FormRow.Spaced(name);

    private void DrawData(DataAsset asset)
    {
        Ui.Heading(asset.AssetName[(asset.AssetName.LastIndexOf('/') + 1)..]);
        Ui.Text(ShortName(asset.DataTypeName) + (_unsavedData.Contains(asset.Id) ? "  (not saved)" : ""), Theme.Muted);
        ImGui.Spacing();
        if (asset is Material material) DrawLive(_previews.Material(material, _turn), turns: true, most: 170);
        if (_changingData is null) _dataBefore = _host.Data.ToJson(asset);
        _dataEditor!.Changed = false;
        asset.VisitData(_dataEditor);
        if (_dataEditor.Changed) { _unsavedData.Add(asset.Id); _changingData = asset.Id; _previews.Changed(asset.Id.ToString()); }
        if (!ImGui.IsAnyItemActive()) CommitData();
        ImGui.Spacing();
        Ui.Wrapped("Everything that uses it changes with it. Ctrl+S saves it.", Theme.Muted);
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

    // ---- something from Content in the inspector ----

    /// <summary>How far the big picture was turned with the mouse, and the clip or animation it plays.</summary>
    private Vector2 _turn;
    private string _shownClip = "";

    private double Now => Environment.TickCount64 / 1000.0;

    private void DrawAsset(Formats.ManifestEntry e)
    {
        Ui.Heading(e.Name[(e.Name.LastIndexOf('/') + 1)..]);
        Ui.Text(e.Kind.ToString(), Theme.Muted);
        ImGui.Spacing();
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
                if (ImGui.Button(playing ? $"{Icon.Stop}  Stop" : $"{Icon.Play}  Play", new Vector2(ImGui.GetContentRegionAvail().X, 0))) TryOut(e.Id);
                var length = _context.Audio.Length(e.Id);
                ImGui.ProgressBar(playing && length > 0 ? (float)(_context.Audio.Seconds(_tryingOut) / length) : 0, new Vector2(-1, 6 * ImGui.GetStyle().FontScaleDpi), "");
                if (length > 0) ImGui.TextUnformatted($"{length:0.0} seconds");
                break;
        }
        ImGui.Spacing();
        if (e.Kind != AssetKind.Map) Ui.Wrapped("Drag it from Content into the scene.", Theme.Muted);

        static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";

        void Clips(IEnumerable<string> names, string none)
        {
            var all = names.ToList();
            if (all.Count == 0) return;
            FormRow.Label("Animation");
            if (!ImGui.BeginCombo("##animation", _shownClip.Length == 0 ? none : _shownClip)) return;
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
            draw.AddRectFilled(at, at + new Vector2(side), Theme.Color(Theme.Raised), Theme.Grid(2));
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
        Ui.Area("##live", new Vector2(side));
        if (turns)
        {
            if (ImGui.IsItemActive()) _turn = new(_turn.X + ImGui.GetIO().MouseDelta.X * 0.5f, Math.Clamp(_turn.Y + ImGui.GetIO().MouseDelta.Y * 0.5f, -100, 70));
            else ImGui.SetItemTooltip("Drag to turn it");
        }
        if (_previews.Live(make) is { } picture)
            ImGui.GetWindowDrawList().AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
    }
}
