using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Formats;
using Rose.Gpu;
using Rose.Render;
using Rose.Sim;
using SDL3;

namespace Rose.Tools;

/// <summary>
/// The developer tools overlay: F1 shows or hides it. An entity inspector for any number of worlds
/// (server and client side by side in listen mode), frame and network stats, an asset browser that
/// previews textures and atlas pages, and panels the game adds itself.
/// </summary>
/// <example>
/// <code>
/// #if ROSE_DEV
/// var tools = DevTools.Attach(context);
/// tools.Inspectors.Register...; tools.AddWorld("Server", serverWorld);
/// #endif
/// </code>
/// </example>
public sealed unsafe class DevTools : IOverlay
{
    private readonly GameContext _context;
    private readonly ImGuiBackend _backend;
    private Rose.Data.DataStore? _editedStore;
    private readonly List<(string Name, World World, bool Editable)> _worlds = new();
    private readonly List<(string Title, Action Draw)> _panels = new();
    private readonly FieldEditor _editor = new();
    private readonly float[] _frameTimes = new float[120];
    private int _frameTimeIndex;
    private int _worldIndex;
    private Entity? _selected;
    private string _filter = "";
    private ManifestEntryView? _selectedAsset;
    private bool _showEntities = true, _showStats = true, _showAssets, _showData, _showDemo;
    private DataEditor? _dataEditor;
    private AssetId? _dataSelected;
    private string _dataFilter = "", _dataMessage = "";
    private readonly HashSet<AssetId> _dataDirty = new();

    private sealed record ManifestEntryView(AssetId Id, AssetKind Kind, string Name, long Bytes);

    /// <summary>Component types the inspector can show field by field.</summary>
    public ComponentInspectors Inspectors { get; } = new();

    /// <summary>Whether the tools are drawn and take input. F1 toggles it.</summary>
    public bool Visible { get; set; }

    private DevTools(GameContext context)
    {
        _context = context;
        _backend = new ImGuiBackend(context.Renderer.Device, context.Window.Handle, context.Assets, context.Renderer.TargetFormats);
        Visible = context.Options.ShowDevTools;
        // Engine-level components (NetOwner) are always inspectable.
        Inspectors.Register<NetOwner>();
    }

    /// <summary>Create the tools and put them over the game.</summary>
    public static DevTools Attach(GameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var tools = new DevTools(context);
        context.AddOverlay(tools);
        return tools;
    }

    /// <summary>Show a world in the entity inspector. Read-only worlds (a client fed by replication) can't be edited.</summary>
    public DevTools AddWorld(string name, World world, bool editable = true)
    {
        _worlds.Add((name, world, editable));
        return this;
    }

    /// <summary>Open the inspector on <paramref name="entity"/> in the named world.</summary>
    public DevTools Select(string worldName, Entity entity)
    {
        var index = _worlds.FindIndex(w => w.Name == worldName);
        if (index < 0) throw new ArgumentException($"No world named '{worldName}'", nameof(worldName));
        _worldIndex = index;
        _selected = entity;
        return this;
    }

    /// <summary>Open the Data window on <paramref name="asset"/>.</summary>
    public DevTools OpenData(Rose.Data.DataAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        (_showData, _dataSelected, _dataMessage) = (true, asset.Id, "");
        return this;
    }

    /// <summary>Data assets changed in the inspector and not saved yet.</summary>
    public IReadOnlyCollection<AssetId> UnsavedData => _dataDirty;

    /// <summary>Add a game-specific window, drawn with ImGui calls each frame the tools are open.</summary>
    public DevTools AddPanel(string title, Action draw)
    {
        _panels.Add((title, draw));
        return this;
    }

    /// <summary>
    /// Add a window that shows a client's connection: how good it is, what the traffic is made of and which messages come and
    /// go. It can make the connection a bad one, to see how the game takes that. <paramref name="more"/> adds lines of the game's own.
    /// </summary>
    public DevTools AddNetwork(Rose.Net.NetClient net, Action? more = null) => AddPanel("Network", new NetworkPanel(net, more).Draw);

    // ---- IOverlay ----

    public bool OnEvent(in SDL.Event e)
    {
        if ((SDL.EventType)e.Type == SDL.EventType.KeyDown && e.Key.Scancode == SDL.Scancode.F1 && !e.Key.Repeat)
        {
            Visible = !Visible;
            // Keys or buttons held while the tools were hidden would otherwise look stuck.
            if (Visible) _backend.ResetInput();
            return true;
        }
        // While hidden ImGui runs no frames, so it must not queue input either.
        return Visible && _backend.ProcessEvent(in e);
    }

    public void Frame(in Time time)
    {
        _frameTimes[_frameTimeIndex] = time.Delta * 1000f;
        _frameTimeIndex = (_frameTimeIndex + 1) % _frameTimes.Length;
        if (!Visible)
        {
            _backend.SkipFrame();
            return;
        }
        _backend.NewFrame(time.Delta);
        DrawMenu();
        if (_showEntities) DrawEntities();
        if (_showStats) DrawStats(time);
        if (_showAssets) DrawAssets();
        if (_showData) DrawData();
        if (_showDemo) ImGui.ShowDemoWindow(ref _showDemo);
        var display = ImGui.GetIO().DisplaySize;
        for (var i = 0; i < _panels.Count; i++)
        {
            var (title, draw) = _panels[i];
            // Game panels stack down the right edge until the user moves them.
            ImGui.SetNextWindowPos(new Vector2(display.X - 10, 30 + i * 160), ImGuiCond.FirstUseEver, new Vector2(1, 0));
            ImGui.SetNextWindowSize(new Vector2(320, 0), ImGuiCond.FirstUseEver);
            var state = new ImGuiErrorRecoveryState();
            ImGuiP.ErrorRecoveryStoreState(&state);
            if (ImGui.Begin(title))
            {
                try { draw(); }
                catch (Exception ex)
                {
                    // A panel that threw mid-widget may have left Begin/Push calls open: unwind them first.
                    ImGuiP.ErrorRecoveryTryToRecoverState(&state);
                    ImGui.Begin(title);
                    SafeText.Colored(new Vector4(1, 0.4f, 0.4f, 1), ex.Message);
                }
            }
            ImGui.End();
        }
        _backend.EndFrame();
    }

    public bool WantsTextInput => _backend.WantsTextInput;
    public void Upload(StagingUploader uploader) => _backend.Upload(uploader);

    public void Draw(nint commandBuffer, nint renderPass, SDL.GPUTextureFormat format, uint width, uint height) =>
        _backend.Draw(commandBuffer, renderPass, format, width, height);

    private bool _disposed;

    /// <summary>Safe to call more than once (the engine disposes overlays at shutdown too).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _backend.Dispose();
    }

    // ---- windows ----

    private void DrawMenu()
    {
        if (!ImGui.BeginMainMenuBar()) return;
        if (ImGui.BeginMenu("Windows"))
        {
            ImGui.MenuItem("Entities", "", ref _showEntities);
            ImGui.MenuItem("Stats", "", ref _showStats);
            ImGui.MenuItem("Assets", "", ref _showAssets);
            ImGui.MenuItem("Data", "", ref _showData);
            ImGui.Separator();
            ImGui.MenuItem("ImGui demo", "", ref _showDemo);
            ImGui.EndMenu();
        }
        SafeText.Faint("F1 hides the tools");
        ImGui.EndMainMenuBar();
    }

    private void DrawStats(in Time time)
    {
        ImGui.SetNextWindowPos(new Vector2(10, 30), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(300, 0), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Stats", ref _showStats))
        {
            var io = ImGui.GetIO();
            ImGui.TextUnformatted($"{io.Framerate:0} fps ({1000f / Math.Max(1f, io.Framerate):0.00} ms)");
            ImGui.PlotLines("##frametimes", ref _frameTimes[0], _frameTimes.Length, _frameTimeIndex, "frame ms", 0, 50, new Vector2(-1, 40));
            ImGui.TextUnformatted($"tick {time.Tick}  frame {time.Frame}  t {time.Total:0.0}s");
            ImGui.TextUnformatted($"sprites {_context.Renderer.SpritesLastFrame}  draw calls {_context.Renderer.DrawCallsLastFrame}");
            foreach (var (name, world, _) in _worlds)
                ImGui.TextUnformatted($"{name}: {world.Count} entities, {world.NetEntityCount} replicated");
        }
        ImGui.End();
    }

    private void DrawEntities()
    {
        ImGui.SetNextWindowPos(new Vector2(10, 220), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(560, 420), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Entities", ref _showEntities)) { ImGui.End(); return; }
        if (_worlds.Count == 0)
        {
            SafeText.Wrapped("No worlds registered. Call DevTools.AddWorld(name, world).");
            ImGui.End();
            return;
        }

        if (_worldIndex >= _worlds.Count) _worldIndex = 0;
        var names = _worlds.Select(w => w.Name).ToArray();
        ImGui.SetNextItemWidth(140);
        if (ImGui.Combo("World", ref _worldIndex, names, names.Length)) _selected = null;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "filter: id, Net#, or component name", ref _filter, 64);
        var (_, world, editable) = _worlds[_worldIndex];

        var listWidth = 230f;
        if (ImGui.BeginChild("list", new Vector2(listWidth, 0), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeX))
        {
            var shown = 0;
            foreach (var e in world.Entities())
            {
                var label = Label(world, e);
                if (_filter.Length > 0 && !label.Contains(_filter, StringComparison.OrdinalIgnoreCase)) continue;
                if (++shown > 5000) { SafeText.Faint("(first 5000 shown; filter to narrow)"); break; }
                if (ImGui.Selectable(label, _selected == e)) _selected = e;
            }
        }
        ImGui.EndChild();
        ImGui.SameLine();
        if (ImGui.BeginChild("detail", Vector2.Zero, ImGuiChildFlags.Borders))
            DrawEntity(world, editable);
        ImGui.EndChild();
        ImGui.End();
    }

    private string Label(World world, Entity e)
    {
        var net = world.GetNetId(e);
        var components = string.Join(" ", ComponentTypes(world, e).Select(ShortName));
        return net.IsValid ? $"{e} {net}  {components}" : $"{e}  {components}";
    }

    private static IEnumerable<Type> ComponentTypes(World world, Entity e)
    {
        foreach (var store in world.Stores)
            if (store.Contains(e.Index)) yield return store.ComponentType;
    }

    private static string ShortName(Type t) => t.Name;

    private void DrawEntity(World world, bool editable)
    {
        if (_selected is not { } e || !world.IsAlive(e))
        {
            _selected = null;
            SafeText.Faint("Select an entity.");
            return;
        }
        ImGui.TextUnformatted(e.ToString());
        var net = world.GetNetId(e);
        if (net.IsValid) { ImGui.SameLine(); SafeText.Faint(net.ToString()); }
        if (editable)
        {
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - 50);
            if (ImGui.SmallButton("Destroy"))
            {
                world.Destroy(e);
                _selected = null;
                return;
            }
        }
        else
        {
            SafeText.Faint("Read-only: this world is overwritten by replication.");
        }
        ImGui.Separator();

        _editor.ReadOnlyMode = !editable;
        IComponentStore? remove = null;
        foreach (var store in world.Stores)
        {
            if (!store.Contains(e.Index)) continue;
            var type = store.ComponentType;
            ImGui.PushID(type.FullName ?? type.Name);
            var open = ImGui.CollapsingHeader(type.Name, ImGuiTreeNodeFlags.DefaultOpen);
            if (editable && ImGui.BeginPopupContextItem("component"))
            {
                if (ImGui.MenuItem("Remove component")) remove = store;
                ImGui.EndPopup();
            }
            if (open)
            {
                var inspector = Inspectors.Find(type);
                if (inspector is null) SafeText.Faint("No field info: mark the struct [Inspect] and make it partial.");
                else inspector.Visit(world, e, _editor);
            }
            ImGui.PopID();
        }
        remove?.Remove(e.Index);
    }

    private void DrawAssets()
    {
        ImGui.SetNextWindowSize(new Vector2(560, 420), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Assets", ref _showAssets)) { ImGui.End(); return; }
        var manifest = _context.Assets.Manifest;
        var total = manifest.Entries.Sum(e => e.Bytes);
        ImGui.TextUnformatted($"{manifest.Entries.Count} assets, {total / (1024.0 * 1024.0):0.00} MB");
        if (ImGui.BeginTable("assets", 3, ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable,
                new Vector2(0, 180)))
        {
            ImGui.TableSetupColumn("Name");
            ImGui.TableSetupColumn("Kind", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, 70);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            foreach (var entry in manifest.Entries)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.Selectable(entry.Name, _selectedAsset?.Id == entry.Id, ImGuiSelectableFlags.SpanAllColumns))
                    _selectedAsset = new ManifestEntryView(entry.Id, entry.Kind, entry.Name, entry.Bytes);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(entry.Kind.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(entry.Bytes >= 1024 ? $"{entry.Bytes / 1024.0:0.0} KB" : $"{entry.Bytes} B");
            }
            ImGui.EndTable();
        }
        if (_selectedAsset is { } a)
        {
            ImGui.Separator();
            ImGui.TextUnformatted($"{a.Name}  ({a.Id})");
            try { Preview(a); }
            catch (Exception ex) { SafeText.Colored(new Vector4(1, 0.4f, 0.4f, 1), ex.Message); }
            // Preview opens no ImGui scopes, so a throw there leaves the window stack balanced.
        }
        ImGui.End();
    }

    private void DrawData()
    {
        // Beside the entity inspector, below the game's own panels on the right.
        ImGui.SetNextWindowPos(new Vector2(580, 200), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(680, 500), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Data", ref _showData)) { ImGui.End(); return; }
        var store = _context.Assets.Data;
        if (_dataEditor is null || _editedStore != store)
        {
            // Content was loaded again: what was open belongs to the old one.
            (_dataEditor, _editedStore) = (new DataEditor(store, a => OpenData(a)), store);
            _dataDirty.Clear();
        }
        var entries = store.Entries;
        if (entries.Count == 0)
        {
            SafeText.Wrapped("No data assets yet. Write a [DataAsset] partial class deriving from DataAsset, add a .asset file "
                + "(JSON with \"$type\": its class name) to the content, and build with Forge.");
            ImGui.End();
            return;
        }
        if (_dataDirty.Count > 0)
        {
            SafeText.Colored(new Vector4(1, 0.8f, 0.3f, 1), $"{_dataDirty.Count} unsaved");
            ImGui.SameLine();
            if (ImGui.SmallButton("Save all")) SaveAllData(store);
            ImGui.SameLine();
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##datafilter", "filter by name or type", ref _dataFilter, 64);

        if (ImGui.BeginChild("datalist", new Vector2(220, 0), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeX))
        {
            foreach (var group in entries.GroupBy(e => TypeOf(store, e.Id)).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var shown = group.Where(e => _dataFilter.Length == 0 || e.Name.Contains(_dataFilter, StringComparison.OrdinalIgnoreCase)
                    || group.Key.Contains(_dataFilter, StringComparison.OrdinalIgnoreCase)).ToList();
                if (shown.Count == 0) continue;
                var shortType = group.Key[(group.Key.LastIndexOf('.') + 1)..];
                if (!ImGui.TreeNodeEx($"{shortType} ({shown.Count})###{group.Key}", ImGuiTreeNodeFlags.DefaultOpen)) continue;
                foreach (var e in shown)
                {
                    var leaf = e.Name[(e.Name.LastIndexOf('/') + 1)..];
                    if (ImGui.Selectable(_dataDirty.Contains(e.Id) ? leaf + " *" : leaf, _dataSelected == e.Id)) (_dataSelected, _dataMessage) = (e.Id, "");
                    SafeText.ItemTooltip(e.Name);
                }
                ImGui.TreePop();
            }
        }
        ImGui.EndChild();
        ImGui.SameLine();
        if (ImGui.BeginChild("dataedit", Vector2.Zero, ImGuiChildFlags.Borders))
        {
            if (_dataSelected is not { } id || !store.Contains(id)) SafeText.Faint("Select a data asset.");
            else
            {
                try { DrawDataAsset(store, store.Load(id)); }
                catch (Rose.Data.DataException ex) { SafeText.Colored(new Vector4(1, 0.4f, 0.4f, 1), ex.Message); }
            }
        }
        ImGui.EndChild();
        ImGui.End();
    }

    private static string TypeOf(Rose.Data.DataStore store, AssetId id)
    {
        try { return store.TypeNameOf(id); }
        catch (Rose.Data.DataException) { return "(unreadable)"; }
    }

    private void DrawDataAsset(Rose.Data.DataStore store, Rose.Data.DataAsset asset)
    {
        var dirty = _dataDirty.Contains(asset.Id);
        ImGui.TextUnformatted(dirty ? asset.AssetName + " *" : asset.AssetName);
        SafeText.Faint(asset.DataTypeName);
        var source = store.SourceOf(asset);
        if (source is null) SafeText.Faint("No source file recorded: changes last until the game closes.");
        else SafeText.ItemTooltip(source);

        if (!dirty || source is null) ImGui.BeginDisabled();
        var save = ImGui.Button("Save");
        SafeText.ItemTooltip("Write it to its .asset file (Ctrl+S)");
        if (!dirty || source is null) ImGui.EndDisabled();
        ImGui.SameLine();
        if (!dirty) ImGui.BeginDisabled();
        if (ImGui.Button("Revert"))
        {
            store.Revert(asset);
            _dataDirty.Remove(asset.Id);
            _dataMessage = "Reverted to the last saved version.";
        }
        if (!dirty) ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Copy JSON")) ImGui.SetClipboardText(store.ToJson(asset));
        var io = ImGui.GetIO();
        if (dirty && source is not null && io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.S, false)
            && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)) save = true;
        if (save) SaveData(store, asset);
        if (_dataMessage.Length > 0) SafeText.Faint(_dataMessage);
        ImGui.Separator();

        if (ImGui.BeginChild("fields"))
        {
            ImGui.PushItemWidth(Math.Max(120, ImGui.GetContentRegionAvail().X * 0.6f));
            ImGui.PushID(asset.Id.ToString());
            _dataEditor!.Changed = false;
            asset.VisitData(_dataEditor);
            ImGui.PopID();
            ImGui.PopItemWidth();
            if (_dataEditor.Changed)
            {
                _dataDirty.Add(asset.Id);
                _dataMessage = "";
                store.Touch(asset);
            }
        }
        ImGui.EndChild();
    }

    private void SaveData(Rose.Data.DataStore store, Rose.Data.DataAsset asset)
    {
        try
        {
            var path = store.Save(asset);
            _dataDirty.Remove(asset.Id);
            _dataMessage = $"Saved to {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is Rose.Data.DataException or IOException or UnauthorizedAccessException) { _dataMessage = "Not saved: " + ex.Message; }
    }

    private void SaveAllData(Rose.Data.DataStore store)
    {
        foreach (var id in _dataDirty.ToList())
        {
            var asset = store.Load(id);
            if (store.SourceOf(asset) is not null) SaveData(store, asset);
        }
    }

    private void Preview(ManifestEntryView a)
    {
        switch (a.Kind)
        {
            case AssetKind.Texture:
            {
                var tex = _context.Assets.Get(_context.Assets.LoadTexture(a.Id));
                ImGui.TextUnformatted($"{tex.Width}x{tex.Height}");
                Image(tex, new Vector2(0, 0), new Vector2(1, 1), new Vector2(tex.Width, tex.Height));
                break;
            }
            case AssetKind.Sprite:
            {
                var sheet = _context.Assets.LoadSprite(a.Id);
                ImGui.TextUnformatted($"{sheet.CanvasSize.X}x{sheet.CanvasSize.Y}, {sheet.FrameCount} frames, pivot {sheet.Pivot.X:0.##},{sheet.Pivot.Y:0.##}");
                ImGui.TextUnformatted("tags: " + (sheet.Tags.Count == 0 ? "none" : string.Join(", ", sheet.Tags.Select(t => $"{t.Name} {t.From}-{t.To} {t.Direction}"))));
                // Play the whole sprite in a loop, from the atlas page.
                var frame = sheet.Frame(sheet.FrameAt(null, ImGui.GetTime()));
                if (!frame.IsEmpty)
                {
                    var tex = _context.Assets.Get(frame.Texture);
                    var uv0 = new Vector2(frame.Uv.X, frame.Uv.Y);
                    var uv1 = uv0 + new Vector2(frame.Uv.Z, frame.Uv.W);
                    // Reserve the whole canvas as one item, then draw the trimmed frame inside it. (Moving the
                    // cursor about instead trips ImGui's "extend boundaries with SetCursorPos" check.)
                    var origin = ImGui.GetCursorScreenPos();
                    ImGui.Dummy(sheet.CanvasSize);
                    var p0 = origin + frame.Offset;
                    ImGui.GetWindowDrawList().AddImage(ImGuiBackend.TextureRef(tex), p0, p0 + frame.Size, uv0, uv1);
                }
                break;
            }
            case AssetKind.Sound:
                if (ImGui.Button("Play")) _context.Audio.Play(a.Id, SoundBus.Interface);
                ImGui.SameLine();
                if (ImGui.Button("Stop all sounds")) _context.Audio.StopAll();
                ImGui.SameLine();
                SafeText.Faint($"{a.Bytes} bytes");
                break;
            case AssetKind.Data:
                SafeText.Faint(TypeOf(_context.Assets.Data, a.Id));
                if (ImGui.Button("Edit in the Data window")) (_showData, _dataSelected, _dataMessage) = (true, a.Id, "");
                break;
            default:
                SafeText.Faint($"{a.Bytes} bytes; no preview for {a.Kind}.");
                break;
        }
    }

    private static void Image(Texture tex, Vector2 uv0, Vector2 uv1, Vector2 size)
    {
        // Fit inside the window, keeping pixel art crisp at whole-number zoom where it fits.
        var avail = ImGui.GetContentRegionAvail();
        var fit = Math.Min(avail.X / Math.Max(1, size.X), 4f);
        if (fit >= 1) fit = MathF.Floor(fit);
        ImGui.Image(ImGuiBackend.TextureRef(tex), size * Math.Max(0.1f, fit), uv0, uv1);
    }
}
