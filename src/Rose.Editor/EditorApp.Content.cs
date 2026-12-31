using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Data;
using Rose.Scenes;
using Rose.Tools;
using SDL3;

namespace Rose.Editor;

/// <summary>The Content panel: the files of the project, to use in scenes.</summary>
internal sealed unsafe partial class EditorApp
{
    /// <summary>What the Content panel can be asked to show, and which kinds of files that is.</summary>
    private static readonly (string Name, string Icon, string[] Kinds)[] ContentKinds =
    [
        ("All", Icon.Content, []),
        ("Scenes", Icon.Scene, ["Scene", "Prefab"]),
        ("Code", Icon.Script, ["Script", "Tool", "Shader"]),
        ("Pictures", Icon.Picture, ["Sprite", "Texture"]),
        ("Models", Icon.Model, ["Model", nameof(Material)]),
        ("Sounds", Icon.Sound, ["Sound"]),
    ];

    private int _contentKind;
    private string _contentFilter = "";

    private void DrawContent()
    {
        DrawContentBar();
        ImGui.Spacing();
        if (!ImGui.BeginChild("files")) { ImGui.EndChild(); return; }
        var grid = new ContentGrid(ImGui.GetContentRegionAvail().X);
        foreach (var name in _project!.SceneNames)
            if (Tile($"scene {name}", name, "Scene", Icon.Scene, null, !_isPrefab && name == _scene!.Name) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null)
                AskToSave(() => Attempt(() => OpenScene(name)));
        foreach (var name in _project.PrefabNames)
            if (Tile($"prefab {name}", name, "Prefab", Icon.Prefab, null, _isPrefab && name == _scene!.Name) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && _playing is null)
                AskToSave(() => Attempt(() => OpenPrefab(name)));
        CodeTiles(_project.ScriptFiles, "Script", Icon.Script, p => Path.GetFileNameWithoutExtension(p));
        CodeTiles(_project.ToolFiles, "Tool", Icon.Tool, p => Path.GetFileNameWithoutExtension(p));
        CodeTiles(_project.ShaderFiles, "Shader", Icon.Shader, EditorProject.ShaderName);
        foreach (var e in _host.Assets.Manifest.Entries.ToArray())
        {
            if (e.Kind == AssetKind.Shader) continue; // its file is there already, also when it does not compile
            // Atlas pages are how sprites are stored, not something to use.
            if (e.Name.Split('/')[0] is var from && from != "Game" && _project.Plugins.All(p => p.Key != from)) continue;
            var kind = e.Kind == AssetKind.Data ? ShortName(_host.Data.TypeNameOf(e.Id)) : e.Kind.ToString();
            var icon = e.Kind switch { AssetKind.Sound => Icon.Sound, AssetKind.Font => Icon.Text, AssetKind.Model => Icon.Model, AssetKind.Data => Icon.Material, AssetKind.Map => Icon.Map, _ => Icon.Picture };
            if (!Tile(e.Id.ToString(), e.Name[(e.Name.LastIndexOf('/') + 1)..], kind, icon, e, (_selectedData ?? _selectedAsset) == e.Id)) continue;
            Select(null);
            if (e.Kind == AssetKind.Data) _selectedData = e.Id;
            else (_selectedAsset, _shownClip) = (e.Id, "");
            if (!ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) continue;
            if (e.Kind == AssetKind.Sound) TryOut(e.Id);
            else if (e.Kind != AssetKind.Data && _playing is null) AddAsset(e.Id, InFrontOfView());
        }
        if (grid.Count == 0) Ui.Nothing(Icon.Search, "Nothing here", _contentFilter.Length > 0 ? $"No file has {_contentFilter} in its name." : "Make one with New, or drop files on this window.");
        ImGui.EndChild();

        void CodeTiles(IReadOnlyList<string> files, string kind, string icon, Func<string, string> nameOf)
        {
            foreach (var path in files)
                if (Tile(path, nameOf(path), kind, icon, null, false, AllProblems.Any(p => p.File == path)) && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    EditScript(path);
        }

        bool Tile(string id, string label, string kind, string icon, Formats.ManifestEntry? asset, bool on, bool wrong = false)
        {
            if (_contentFilter.Length > 0 && !label.Contains(_contentFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (_contentKind > 0 && !ContentKinds[_contentKind].Kinds.Contains(kind)) return false;
            var clicked = grid.Tile(id, label, wrong ? $"{kind} with errors" : kind, icon, on, wrong,
                (draw, at, side) => asset is null ? Thumbnail(draw, kind, label, at, side) : Thumbnail(draw, asset, at, side), () => DragTile(label, kind, asset));
            return clicked;
        }
    }

    private void DrawContentBar()
    {
        if (Ui.Primary($"{Icon.Plus}  New")) ImGui.OpenPopup("new");
        if (ImGui.BeginPopup("new"))
        {
            foreach (var (icon, dialog, about) in new[]
            {
                (Icon.Script, "New script", "A component of your own, in C# or Lua"),
                (Icon.Scene, "New scene", "Another level, or a title screen"),
                (Icon.Material, "New material", "What things are made of: a colour or picture, how it shines, bumps and glow"),
                (Icon.Shader, "New shader", "Changes the whole picture of a camera, with a Picture Shader on it"),
                (Icon.Tool, "New tool", "A script that works here in the editor"),
            })
            {
                if (dialog == "New material" && !_scene!.Is3D) continue;
                if (ImGui.MenuItem($"{icon}   {dialog}...", "", false, _playing is null || dialog != "New scene")) Ask(dialog);
                Ui.Tip(about);
            }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        // The search field gives way first when the panel is narrow.
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var buttons = ImGui.GetFrameHeight() * 3 + gap * 2;
        var others = ContentKinds.Sum(k => Ui.WidthOf(k.Name) + gap) + gap + buttons;
        Ui.Search("##content", ref _contentFilter, Math.Clamp(ImGui.GetContentRegionAvail().X - others, Theme.Grid(20), Theme.Grid(45)));
        for (var i = 0; i < ContentKinds.Length; i++)
        {
            ImGui.SameLine();
            if (Ui.Chip(ContentKinds[i].Name, i == _contentKind)) _contentKind = i;
        }
        Ui.AtRight(buttons);
        if (Ui.Square(Icon.Help, "Drag things into the scene. Double-click a sound to hear it, and a scene, prefab or script to open it.")) ShowHelp();
        ImGui.SameLine();
        if (Ui.Square(Icon.Plugin, "Plugins: scripts, tools, content and prefabs that somebody made for more than one game")) _showPlugins = true;
        ImGui.SameLine();
        if (Ui.Square(Icon.OpenFolder, "Open the folder. Put pictures (.png, .aseprite), models (.glb, .gltf), sounds (.wav, .ogg, .mp3, .flac) and fonts (.ttf, .otf) there, or drop them on this window.")) SDL.OpenURL(new Uri(_project!.Content).AbsoluteUri);
    }

    /// <summary>Begin to drag the tile that was just drawn, if it can stand in a scene.</summary>
    private void DragTile(string label, string kind, Formats.ManifestEntry? asset)
    {
        var prefab = asset is null && kind == "Prefab";
        var usable = asset is { Kind: AssetKind.Sprite or AssetKind.Texture or AssetKind.Model or AssetKind.Sound or AssetKind.Font } || (asset is not null && IsMaterial(asset));
        if ((!prefab && !usable) || _playing is not null || !ImGui.BeginDragDropSource()) return;
        byte any = 0;
        ImGui.SetDragDropPayload(prefab ? "prefab" : "asset", &any, 1);
        ImGui.TextUnformatted(label);
        if (prefab) _draggedPrefab = label;
        else _draggedAsset = asset!.Id;
        ImGui.EndDragDropSource();
    }

    private bool IsMaterial(Formats.ManifestEntry e) => e.Kind == AssetKind.Data && _host.Data.Contains(e.Id) && ShortName(_host.Data.TypeNameOf(e.Id)) == nameof(Material);

    private Playing _tryingOut;

    /// <summary>Play a sound, or stop it if it is playing.</summary>
    private void TryOut(AssetId sound)
    {
        var audio = _context.Audio;
        var again = audio.IsPlaying(_tryingOut) && _triedOut == sound;
        audio.Stop(_tryingOut);
        if (!again) (_tryingOut, _triedOut) = (audio.Play(sound, SoundBus.Interface), sound);
    }

    private AssetId _triedOut;

    private bool Thumbnail(ImDrawListPtr draw, Formats.ManifestEntry e, Vector2 at, float side)
    {
        Gpu.Texture texture;
        var (uv0, uv1, size) = (Vector2.Zero, Vector2.One, Vector2.One);
        if (IsMaterial(e))
        {
            var id = e.Id;
            return Show(e.Id.ToString(), renderer => _previews.Material(_host.Data.Load<Material>(id))(renderer));
        }
        if (e.Kind == AssetKind.Model) return Show(e.Id.ToString(), _previews.Model(e.Id));
        if (e.Kind == AssetKind.Font) return Show(e.Id.ToString(), Previews.Font(e.Id, "Aa", 0.5f));
        if (e.Kind == AssetKind.Texture)
        {
            texture = _host.Assets.Get(_host.Assets.LoadTexture(e.Id));
            size = new Vector2(texture.Width, texture.Height);
        }
        else if (e.Kind == AssetKind.Sprite && _host.Assets.LoadSprite(e.Id) is var sheet && sheet.Frame(0) is { IsEmpty: false } frame)
        {
            texture = _host.Assets.Get(frame.Texture);
            (uv0, size) = (new Vector2(frame.Uv.X, frame.Uv.Y), frame.Size);
            uv1 = uv0 + new Vector2(frame.Uv.Z, frame.Uv.W);
        }
        else return false;
        size *= side / Math.Max(size.X, size.Y);
        at += (new Vector2(side) - size) * 0.5f;
        draw.AddImage(ImGuiBackend.TextureRef(texture), at, at + size, uv0, uv1);
        return true;

        bool Show(string key, Action<Render.Renderer> make)
        {
            if (_previews.Of(key, make) is not { } picture) return false;
            draw.AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
            return true;
        }
    }

    /// <summary>A scene or prefab, as it was last saved.</summary>
    private bool Thumbnail(ImDrawListPtr draw, string kind, string name, Vector2 at, float side)
    {
        if (kind is not ("Scene" or "Prefab")) return false;
        var path = kind == "Prefab" ? _project!.PrefabFile(name) : Path.Combine(_project!.Scenes, name + SceneFile.Extension);
        if (_previews.Of(path, _previews.Scene(path, kind == "Prefab")) is not { } picture) return false;
        draw.AddImageRounded(ImGuiBackend.TextureRef(picture), at, at + new Vector2(side), default, Vector2.One, uint.MaxValue, 4);
        return true;
    }

    /// <summary>A tile let go over the scene view becomes an object there.</summary>
    private void DropAsset()
    {
        if ((_draggedAsset is null && _draggedPrefab is null) || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        var (asset, prefab) = (_draggedAsset, _draggedPrefab);
        (_draggedAsset, _draggedPrefab) = (null, null);
        var mouse = ImGui.GetIO().MousePos;
        if (_playing is null && mouse.X >= _viewMin.X && mouse.Y >= _viewMin.Y && mouse.X < _viewMin.X + _viewSize.X && mouse.Y < _viewMin.Y + _viewSize.Y)
        {
            if (prefab is not null) AddPrefab(prefab, MouseInWorld(mouse));
            else if (_host.Assets.Manifest.Find(asset!.Value) is { } entry && IsMaterial(entry)) PutOn(_host.Data.Load<Material>(entry.Id), mouse);
            else AddAsset(asset!.Value, MouseInWorld(mouse));
        }
    }

    /// <summary>Make the thing under the mouse of a material.</summary>
    private void PutOn(Material material, Vector2 mouse)
    {
        CommitInspector();
        if (Pick(mouse) is not { } o) return;
        if (o.Prefab is not null) { Log.Warn($"{o.Name} is a prefab: open that to change what every use of it is made of."); return; }
        if (o.Get<Shape3D>() is null && o.Get<Model3D>() is null) { Log.Warn($"{o.Name} has no shape or model to put a material on."); return; }
        _history.Do($"Put {ShortName(material.AssetName.Replace('/', '.'))} on {o.Name}", [o], () =>
        {
            foreach (var shape in o.Behaviours.OfType<Shape3D>()) shape.Material = material;
            foreach (var model in o.Behaviours.OfType<Model3D>()) model.Material = material;
        });
        Select(o);
    }
}
